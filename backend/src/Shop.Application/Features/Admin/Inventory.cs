using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Admin;

public sealed record StockOpDto(Guid VariantId, Guid WarehouseId, int Quantity, int Reserved, int Available, bool IsLow);

internal sealed class StockOps(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IEmailSender? email = null)
{
    public async Task<Error?> CheckWarehouseAsync(Guid warehouseId, CancellationToken ct)
    {
        var warehouse = await db.Warehouses.AsNoTracking().FirstOrDefaultAsync(w => w.Id == warehouseId, ct);
        if (warehouse is null) return Errors.NotFound("Склад не найден.");
        if (!warehouse.IsActive) return Errors.Conflict("Склад отключён.", "warehouse_inactive");
        if (current.UserId is { } uid)
        {
            var snapshot = await permissions.GetAsync(uid, ct);
            if (snapshot is { IsSuperAdmin: false, Restriction: { WarehouseIds.Count: > 0 } r } && !r.WarehouseIds.Contains(warehouseId))
                return Errors.Forbidden("Этот склад вне вашей области доступа.");
        }
        return null;
    }

    public async Task<Stock> GetOrCreateAsync(Guid variantId, Guid warehouseId, CancellationToken ct)
    {
        var stock = await db.Stocks.FirstOrDefaultAsync(s => s.VariantId == variantId && s.WarehouseId == warehouseId, ct);
        if (stock is not null) return stock;
        stock = Stock.Create(variantId, warehouseId, 0);
        db.Stocks.Add(stock);
        return stock;
    }

    public void Log(Stock stock, MovementType type, int delta, string? reason, Guid? orderId = null) =>
        db.StockMovements.Add(StockMovement.Create(stock.VariantId, stock.WarehouseId, type, delta, stock.Quantity, reason, current.UserId, orderId));

    public static StockOpDto ToDto(Stock s) => new(s.VariantId, s.WarehouseId, s.Quantity, s.Reserved, s.Available, s.IsLow);

    /// <summary>Нормализует и проверяет список номеров: формат, дубли внутри списка.</summary>
    public static (List<string>? Numbers, Error? Error) ParseSerials(IReadOnlyList<string>? raw)
    {
        var list = new List<string>();
        foreach (var r in raw ?? [])
        {
            if (string.IsNullOrWhiteSpace(r)) continue;
            var n = SerialUnit.Normalize(r);
            var err = SerialUnit.Validate(n);
            if (err is not null) return (null, Errors.Validation(err, "serial_invalid"));
            list.Add(n);
        }
        var dup = list.GroupBy(x => x).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) return (null, Errors.Validation($"Номер {dup.Key} указан дважды.", "serial_duplicate"));
        return (list, null);
    }

    /// <summary>Если количество вышло с нуля — рассылает письма подписчикам «Сообщить о поступлении».</summary>
    public async Task NotifyBackInStockAsync(Guid variantId, CancellationToken ct)
    {
        if (email is null) return;
        var subs = await db.StockSubscriptions.Where(s => s.VariantId == variantId && s.NotifiedAt == null).ToListAsync(ct);
        if (subs.Count == 0) return;
        var info = await (from v in db.ProductVariants.AsNoTracking()
                          join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                          where v.Id == variantId
                          select new { p.Name, p.Slug, Variant = v.Name }).FirstOrDefaultAsync(ct);
        if (info is null) return;
        foreach (var s in subs)
        {
            try
            {
                await email.SendAsync(s.Email, $"{info.Name} снова в наличии",
                    $"Товар «{info.Name}» ({info.Variant}) появился в наличии: /product/{info.Slug}", ct);
                s.MarkNotified();
            }
            catch { /* письмо не ушло — подписка останется, попробуем при следующем поступлении */ }
        }
    }
}

// ---------- Склады ----------

public sealed record SaveWarehouseCommand(Guid? Id, string Name, string? Address);

public sealed class SaveWarehouseHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions)
    : IHandler<SaveWarehouseCommand, WarehouseDto>
{
    public async Task<Result<WarehouseDto>> Handle(SaveWarehouseCommand c, CancellationToken ct)
    {
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        // Новый склад не входит ни в чью область, поэтому ограниченный админ создавать склады не может.
        if (scope.Warehouses.Count > 0 && (c.Id is not { } target || !scope.AllowsWarehouse(target))) return AdminScope.ForeignWarehouse;
        try
        {
            var name = (c.Name ?? "").Trim();
            if (await db.Warehouses.AnyAsync(w => w.Name.ToLower() == name.ToLower() && w.Id != c.Id, ct)) return Errors.Conflict("Склад с таким названием уже есть.");
            Warehouse w;
            if (c.Id is { } id)
            {
                w = await db.Warehouses.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException();
                w.Update(name, c.Address);
                audit.Log("warehouse.update", "Warehouse", w.Id.ToString(), after: new { w.Name, w.Address });
            }
            else
            {
                w = Warehouse.Create(name, c.Address);
                db.Warehouses.Add(w);
                audit.Log("warehouse.create", "Warehouse", w.Id.ToString(), after: new { w.Name, w.Address });
            }
            await db.SaveChangesAsync(ct);
            return new WarehouseDto(w.Id, w.Name, w.Address);
        }
        catch (KeyNotFoundException) { return Errors.NotFound("Склад не найден."); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeactivateWarehouseCommand(Guid Id);

/// <summary>Склад отключается, только когда на нём ничего не осталось: иначе товар «пропадёт» из учёта.</summary>
public sealed class DeactivateWarehouseHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions)
    : IHandler<DeactivateWarehouseCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeactivateWarehouseCommand c, CancellationToken ct)
    {
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsWarehouse(c.Id)) return AdminScope.ForeignWarehouse;
        var w = await db.Warehouses.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (w is null) return Errors.NotFound("Склад не найден.");
        if (await db.Stocks.AnyAsync(s => s.WarehouseId == c.Id && (s.Quantity > 0 || s.Reserved > 0), ct))
            return Errors.Conflict("На складе есть остатки: сначала перемести их на другой склад.", "warehouse_not_empty");
        if (await db.Warehouses.CountAsync(x => x.IsActive && x.Id != c.Id, ct) == 0)
            return Errors.Conflict("Нельзя отключить последний склад.", "last_warehouse");
        w.SetActive(false);
        audit.Log("warehouse.deactivate", "Warehouse", w.Id.ToString());
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Приход ----------

/// <param name="Serials">Если указаны номера (IMEI), количество равно их числу: каждая единица учитывается отдельно.</param>
public sealed record ReceiveStockCommand(Guid VariantId, Guid WarehouseId, int Quantity, IReadOnlyList<string>? Serials, string? Reason);

public sealed class ReceiveStockHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit, IEmailSender? email = null)
    : IHandler<ReceiveStockCommand, StockOpDto>
{
    public async Task<Result<StockOpDto>> Handle(ReceiveStockCommand c, CancellationToken ct)
    {
        if (!await db.ProductVariants.AnyAsync(v => v.Id == c.VariantId, ct)) return Errors.NotFound("Вариант не найден.");
        var ops = new StockOps(db, current, permissions, email);
        if (await ops.CheckWarehouseAsync(c.WarehouseId, ct) is { } err) return err;

        var (serials, serialError) = StockOps.ParseSerials(c.Serials);
        if (serialError is not null) return serialError;
        var qty = serials!.Count > 0 ? serials.Count : c.Quantity;
        if (qty <= 0) return Errors.Validation("Количество прихода должно быть больше нуля.");
        if (serials.Count > 0 && c.Quantity != 0 && c.Quantity != serials.Count)
            return Errors.Validation($"Количество ({c.Quantity}) не совпадает с числом номеров ({serials.Count}).", "serial_count_mismatch");

        if (serials.Count > 0)
        {
            var taken = await db.SerialUnits.AsNoTracking().Where(s => serials.Contains(s.Number)).Select(s => s.Number).FirstOrDefaultAsync(ct);
            if (taken is not null) return Errors.Conflict($"Номер {taken} уже есть в учёте.", "serial_exists");
        }

        var stock = await ops.GetOrCreateAsync(c.VariantId, c.WarehouseId, ct);
        var wasEmpty = await db.Stocks.Where(s => s.VariantId == c.VariantId).SumAsync(s => s.Quantity - s.Reserved, ct) <= 0;
        stock.Receive(qty);
        foreach (var n in serials) db.SerialUnits.Add(SerialUnit.Create(c.VariantId, c.WarehouseId, n));
        ops.Log(stock, MovementType.Receipt, qty, c.Reason);
        audit.Log("stock.receive", "Stock", stock.Id.ToString(), after: new { qty, c.Reason, Serials = serials.Count });
        await db.SaveChangesAsync(ct);

        if (wasEmpty)
        {
            await ops.NotifyBackInStockAsync(c.VariantId, ct);
            await db.SaveChangesAsync(ct);
        }
        return StockOps.ToDto(stock);
    }
}

// ---------- Списание ----------

public sealed record WriteOffStockCommand(Guid VariantId, Guid WarehouseId, int Quantity, IReadOnlyList<string>? Serials, string Reason);

public sealed class WriteOffStockHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<WriteOffStockCommand, StockOpDto>
{
    public async Task<Result<StockOpDto>> Handle(WriteOffStockCommand c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.Reason)) return Errors.Validation("Укажите причину списания.");
        var ops = new StockOps(db, current, permissions);
        if (await ops.CheckWarehouseAsync(c.WarehouseId, ct) is { } err) return err;
        var (serials, serialError) = StockOps.ParseSerials(c.Serials);
        if (serialError is not null) return serialError;
        var qty = serials!.Count > 0 ? serials.Count : c.Quantity;
        if (qty <= 0) return Errors.Validation("Количество списания должно быть больше нуля.");

        var stock = await db.Stocks.FirstOrDefaultAsync(s => s.VariantId == c.VariantId && s.WarehouseId == c.WarehouseId, ct);
        if (stock is null) return Errors.NotFound("На этом складе нет такого товара.");
        if (qty > stock.Available) return Errors.Conflict("Нельзя списать больше свободного остатка (часть товара в резерве).", "not_enough_stock");

        if (serials.Count > 0)
        {
            var units = await db.SerialUnits.Where(u => u.VariantId == c.VariantId && u.WarehouseId == c.WarehouseId && serials.Contains(u.Number)).ToListAsync(ct);
            if (units.Count != serials.Count) return Errors.NotFound("Часть номеров не найдена на этом складе.");
            try { foreach (var u in units) u.WriteOff(); }
            catch (DomainException ex) { return Errors.Conflict(ex.Message, "serial_unavailable"); }
        }

        stock.WriteOff(qty);
        ops.Log(stock, MovementType.WriteOff, -qty, c.Reason);
        audit.Log("stock.writeoff", "Stock", stock.Id.ToString(), after: new { qty, c.Reason });
        await db.SaveChangesAsync(ct);
        return StockOps.ToDto(stock);
    }
}

// ---------- Инвентаризация ----------

public sealed record InventoryLine(Guid VariantId, int ActualQuantity);
public sealed record InventoryCommand(Guid WarehouseId, IReadOnlyList<InventoryLine> Lines, string? Comment);
public sealed record InventoryDiffDto(Guid VariantId, int Expected, int Actual, int Delta);
public sealed record InventoryResultDto(IReadOnlyList<InventoryDiffDto> Differences, int Checked);

/// <summary>Сверка по факту: остаток приводится к пересчитанному, каждое расхождение попадает в журнал.</summary>
public sealed class InventoryHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<InventoryCommand, InventoryResultDto>
{
    public async Task<Result<InventoryResultDto>> Handle(InventoryCommand c, CancellationToken ct)
    {
        if (c.Lines is null || c.Lines.Count == 0) return Errors.Validation("Нет позиций для инвентаризации.");
        if (c.Lines.GroupBy(l => l.VariantId).Any(g => g.Count() > 1)) return Errors.Validation("Позиции не должны повторяться.");
        var ops = new StockOps(db, current, permissions);
        if (await ops.CheckWarehouseAsync(c.WarehouseId, ct) is { } err) return err;

        var ids = c.Lines.Select(l => l.VariantId).ToList();
        var known = await db.ProductVariants.AsNoTracking().Where(v => ids.Contains(v.Id)).Select(v => v.Id).ToListAsync(ct);
        if (known.Count != ids.Count) return Errors.NotFound("Один из вариантов товара не найден.");

        var diffs = new List<InventoryDiffDto>();
        try
        {
            foreach (var line in c.Lines)
            {
                var stock = await ops.GetOrCreateAsync(line.VariantId, c.WarehouseId, ct);
                var expected = stock.Quantity;
                var delta = stock.SetActual(line.ActualQuantity);
                if (delta == 0) continue;
                ops.Log(stock, MovementType.Inventory, delta, string.IsNullOrWhiteSpace(c.Comment) ? "Инвентаризация" : c.Comment);
                diffs.Add(new InventoryDiffDto(line.VariantId, expected, line.ActualQuantity, delta));
            }
        }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "inventory_below_reserved"); }

        audit.Log("stock.inventory", "Warehouse", c.WarehouseId.ToString(), after: new { Checked = c.Lines.Count, Differences = diffs.Count, c.Comment });
        await db.SaveChangesAsync(ct);
        return new InventoryResultDto(diffs, c.Lines.Count);
    }
}

// ---------- Перемещение между складами ----------

public sealed record TransferStockCommand(Guid VariantId, Guid FromWarehouseId, Guid ToWarehouseId, int Quantity, IReadOnlyList<string>? Serials);
public sealed record TransferResultDto(StockOpDto From, StockOpDto To);

public sealed class TransferStockHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<TransferStockCommand, TransferResultDto>
{
    public async Task<Result<TransferResultDto>> Handle(TransferStockCommand c, CancellationToken ct)
    {
        if (c.FromWarehouseId == c.ToWarehouseId) return Errors.Validation("Склады должны отличаться.");
        var ops = new StockOps(db, current, permissions);
        if (await ops.CheckWarehouseAsync(c.FromWarehouseId, ct) is { } e1) return e1;
        if (await ops.CheckWarehouseAsync(c.ToWarehouseId, ct) is { } e2) return e2;
        var (serials, serialError) = StockOps.ParseSerials(c.Serials);
        if (serialError is not null) return serialError;
        var qty = serials!.Count > 0 ? serials.Count : c.Quantity;
        if (qty <= 0) return Errors.Validation("Количество должно быть больше нуля.");

        var from = await db.Stocks.FirstOrDefaultAsync(s => s.VariantId == c.VariantId && s.WarehouseId == c.FromWarehouseId, ct);
        if (from is null || from.Available < qty) return Errors.Conflict("На складе-источнике недостаточно свободного товара.", "not_enough_stock");

        if (serials.Count > 0)
        {
            var units = await db.SerialUnits.Where(u => u.VariantId == c.VariantId && u.WarehouseId == c.FromWarehouseId && serials.Contains(u.Number)).ToListAsync(ct);
            if (units.Count != serials.Count) return Errors.NotFound("Часть номеров не найдена на складе-источнике.");
            try { foreach (var u in units) u.MoveTo(c.ToWarehouseId); }
            catch (DomainException ex) { return Errors.Conflict(ex.Message, "serial_unavailable"); }
        }

        var to = await ops.GetOrCreateAsync(c.VariantId, c.ToWarehouseId, ct);
        from.WriteOff(qty);
        to.Receive(qty);
        ops.Log(from, MovementType.TransferOut, -qty, "Перемещение");
        ops.Log(to, MovementType.TransferIn, qty, "Перемещение");
        audit.Log("stock.transfer", "Stock", from.Id.ToString(), after: new { qty, c.FromWarehouseId, c.ToWarehouseId });
        await db.SaveChangesAsync(ct);
        return new TransferResultDto(StockOps.ToDto(from), StockOps.ToDto(to));
    }
}

// ---------- Остатки, порог, журнал ----------

public sealed record StockRowDto(Guid VariantId, string Sku, string ProductName, string VariantName, Guid WarehouseId, string WarehouseName,
    int Quantity, int Reserved, int Available, int LowStockThreshold, bool IsLow);

public sealed record ListStocksQuery(Guid? WarehouseId, bool OnlyLow = false, string? Search = null, int Page = 1, int PageSize = 50);

public sealed class ListStocksHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<ListStocksQuery, PagedResult<StockRowDto>>
{
    public async Task<Result<PagedResult<StockRowDto>>> Handle(ListStocksQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var query = from s in db.Stocks.AsNoTracking()
                    join v in db.ProductVariants.AsNoTracking() on s.VariantId equals v.Id
                    join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                    join w in db.Warehouses.AsNoTracking() on s.WarehouseId equals w.Id
                    select new { s, v, p, w };
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (scope.Warehouses.Count > 0) query = query.Where(x => scope.Warehouses.Contains(x.s.WarehouseId));
        if (scope.Categories.Count > 0) query = query.Where(x => scope.Categories.Contains(x.p.CategoryId));
        if (q.WarehouseId is { } wid) query = query.Where(x => x.s.WarehouseId == wid);
        if (q.OnlyLow) query = query.Where(x => x.s.LowStockThreshold > 0 && x.s.Quantity - x.s.Reserved <= x.s.LowStockThreshold);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim().ToLower();
            query = query.Where(x => x.p.Name.ToLower().Contains(t) || x.v.Sku.ToLower().Contains(t));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(x => x.p.Name).ThenBy(x => x.v.Sku).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var items = rows.Select(x => new StockRowDto(x.v.Id, x.v.Sku, x.p.Name, x.v.Name, x.w.Id, x.w.Name,
            x.s.Quantity, x.s.Reserved, x.s.Available, x.s.LowStockThreshold, x.s.IsLow)).ToList();
        return new PagedResult<StockRowDto>(items, total, page, size);
    }
}

public sealed record SetLowStockThresholdCommand(Guid VariantId, Guid WarehouseId, int Threshold);

public sealed class SetLowStockThresholdHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<SetLowStockThresholdCommand, StockOpDto>
{
    public async Task<Result<StockOpDto>> Handle(SetLowStockThresholdCommand c, CancellationToken ct)
    {
        var ops = new StockOps(db, current, permissions);
        if (await ops.CheckWarehouseAsync(c.WarehouseId, ct) is { } err) return err;
        var stock = await db.Stocks.FirstOrDefaultAsync(s => s.VariantId == c.VariantId && s.WarehouseId == c.WarehouseId, ct);
        if (stock is null) return Errors.NotFound("На этом складе нет такого товара.");
        try { stock.SetThreshold(c.Threshold); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        audit.Log("stock.threshold", "Stock", stock.Id.ToString(), after: new { c.Threshold });
        await db.SaveChangesAsync(ct);
        return StockOps.ToDto(stock);
    }
}

public sealed record MovementDto(Guid Id, Guid VariantId, string Sku, Guid WarehouseId, MovementType Type, int Delta, int QuantityAfter,
    string? Reason, Guid? UserId, Guid? OrderId, DateTime CreatedAt);

public sealed record ListMovementsQuery(Guid? VariantId, Guid? WarehouseId, MovementType? Type, DateTime? From, DateTime? To, int Page = 1, int PageSize = 50);

public sealed class ListMovementsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<ListMovementsQuery, PagedResult<MovementDto>>
{
    public async Task<Result<PagedResult<MovementDto>>> Handle(ListMovementsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var query = db.StockMovements.AsNoTracking().AsQueryable();
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (scope.Warehouses.Count > 0) query = query.Where(m => scope.Warehouses.Contains(m.WarehouseId));
        if (q.VariantId is { } v) query = query.Where(m => m.VariantId == v);
        if (q.WarehouseId is { } w) query = query.Where(m => m.WarehouseId == w);
        if (q.Type is { } t) query = query.Where(m => m.Type == t);
        if (q.From is { } from) query = query.Where(m => m.CreatedAt >= from);
        if (q.To is { } to) query = query.Where(m => m.CreatedAt <= to);
        var total = await query.CountAsync(ct);
        var rows = await (from m in query.OrderByDescending(m => m.CreatedAt).Skip((page - 1) * size).Take(size)
                          join variant in db.ProductVariants.AsNoTracking() on m.VariantId equals variant.Id
                          orderby m.CreatedAt descending
                          select new MovementDto(m.Id, m.VariantId, variant.Sku, m.WarehouseId, m.Type, m.Delta, m.QuantityAfter, m.Reason, m.UserId, m.OrderId, m.CreatedAt))
            .ToListAsync(ct);
        return new PagedResult<MovementDto>(rows, total, page, size);
    }
}

// ---------- Номера (IMEI) ----------

public sealed record SerialDto(Guid Id, Guid VariantId, Guid WarehouseId, string Number, SerialStatus Status, Guid? OrderId, DateTime CreatedAt);

public sealed record ListSerialsQuery(Guid? VariantId, Guid? WarehouseId, SerialStatus? Status, string? Search, int Page = 1, int PageSize = 50);

public sealed class ListSerialsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<ListSerialsQuery, PagedResult<SerialDto>>
{
    public async Task<Result<PagedResult<SerialDto>>> Handle(ListSerialsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var query = db.SerialUnits.AsNoTracking().AsQueryable();
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (scope.Warehouses.Count > 0) query = query.Where(s => scope.Warehouses.Contains(s.WarehouseId));
        if (q.VariantId is { } v) query = query.Where(s => s.VariantId == v);
        if (q.WarehouseId is { } w) query = query.Where(s => s.WarehouseId == w);
        if (q.Status is { } st) query = query.Where(s => s.Status == st);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var n = SerialUnit.Normalize(q.Search);
            if (n.Length > 0) query = query.Where(s => s.Number.Contains(n));
        }
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(s => s.CreatedAt).Skip((page - 1) * size).Take(size)
            .Select(s => new SerialDto(s.Id, s.VariantId, s.WarehouseId, s.Number, s.Status, s.OrderId, s.CreatedAt)).ToListAsync(ct);
        return new PagedResult<SerialDto>(rows, total, page, size);
    }
}

public sealed record FindSerialQuery(string Number);

public sealed class FindSerialHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<FindSerialQuery, SerialDto>
{
    public async Task<Result<SerialDto>> Handle(FindSerialQuery q, CancellationToken ct)
    {
        var n = SerialUnit.Normalize(q.Number);
        var s = await db.SerialUnits.AsNoTracking().FirstOrDefaultAsync(x => x.Number == n, ct);
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        return s is null || !scope.AllowsWarehouse(s.WarehouseId) ? Errors.NotFound("Номер не найден в учёте.")
            : new SerialDto(s.Id, s.VariantId, s.WarehouseId, s.Number, s.Status, s.OrderId, s.CreatedAt);
    }
}

public sealed record AssignSerialsCommand(Guid OrderId, Guid OrderItemId, IReadOnlyList<string> Serials);

/// <summary>Закрепляет за позицией заказа конкретные номера (кладовщик собирает заказ): номера уходят в резерв.</summary>
public sealed class AssignSerialsHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<AssignSerialsCommand, IReadOnlyList<SerialDto>>
{
    public async Task<Result<IReadOnlyList<SerialDto>>> Handle(AssignSerialsCommand c, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == c.OrderId, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        var item = order.Items.FirstOrDefault(i => i.Id == c.OrderItemId);
        if (item is null) return Errors.NotFound("Позиция заказа не найдена.");
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (!scope.AllowsZone(order.DeliveryZoneId) && order.DeliveryZoneId is not null) return AdminScope.ForeignZone;
        if (!scope.AllowsWarehouse(item.WarehouseId)) return AdminScope.ForeignWarehouse;
        if (!(await OrderVisibility.ItemFilterAsync(db, scope, [item], ct))(item)) return OrderVisibility.ForeignItems;
        if (order.Status is OrderStatus.Cancelled or OrderStatus.Returned or OrderStatus.Delivered or OrderStatus.PartiallyDelivered)
            return Errors.Conflict("Заказ уже закрыт: номера закрепить нельзя.", "order_closed");

        var (serials, error) = StockOps.ParseSerials(c.Serials);
        if (error is not null) return error;
        if (serials!.Count == 0) return Errors.Validation("Укажите хотя бы один номер.");

        var already = await db.SerialUnits.CountAsync(u => u.OrderItemId == item.Id, ct);
        if (already + serials.Count > item.Quantity) return Errors.Conflict($"В позиции {item.Quantity} шт.: уже закреплено {already}.", "too_many_serials");

        var units = await db.SerialUnits.Where(u => serials.Contains(u.Number)).ToListAsync(ct);
        if (units.Count != serials.Count) return Errors.NotFound("Часть номеров не найдена в учёте.");
        if (units.Any(u => u.VariantId != item.VariantId)) return Errors.Conflict("Номер относится к другому товару.", "serial_wrong_variant");
        if (units.Any(u => u.WarehouseId != item.WarehouseId)) return Errors.Conflict("Номер лежит на другом складе, чем резерв заказа.", "serial_wrong_warehouse");

        try { foreach (var u in units) u.Reserve(order.Id, item.Id); }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "serial_unavailable"); }

        audit.Log("serial.assign", "Order", order.Id.ToString(), after: new { item = item.Id, Serials = serials });
        await db.SaveChangesAsync(ct);
        return Result<IReadOnlyList<SerialDto>>.Success(units.Select(s => new SerialDto(s.Id, s.VariantId, s.WarehouseId, s.Number, s.Status, s.OrderId, s.CreatedAt)).ToList());
    }
}

public sealed record UnassignSerialsCommand(Guid OrderId, IReadOnlyList<string> Serials);

public sealed class UnassignSerialsHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<UnassignSerialsCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UnassignSerialsCommand c, CancellationToken ct)
    {
        var (serials, error) = StockOps.ParseSerials(c.Serials);
        if (error is not null) return error;
        var units = await db.SerialUnits.Where(u => u.OrderId == c.OrderId && serials!.Contains(u.Number)).ToListAsync(ct);
        if (units.Count != serials!.Count) return Errors.NotFound("Часть номеров не закреплена за этим заказом.");
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (units.Any(u => !scope.AllowsWarehouse(u.WarehouseId))) return AdminScope.ForeignWarehouse;
        if (units.Any(u => u.Status == SerialStatus.Sold)) return Errors.Conflict("Номер уже продан, снять закрепление нельзя.", "serial_sold");
        foreach (var u in units) u.Release();
        audit.Log("serial.unassign", "Order", c.OrderId.ToString(), after: new { Serials = serials });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- «Сообщить о поступлении» (витрина) ----------

public sealed record SubscribeBackInStockCommand(Guid VariantId, string Email);

public sealed class SubscribeBackInStockHandler(IAppDbContext db, ICurrentUser current) : IHandler<SubscribeBackInStockCommand, Unit>
{
    public async Task<Result<Unit>> Handle(SubscribeBackInStockCommand c, CancellationToken ct)
    {
        if (!await db.ProductVariants.AnyAsync(v => v.Id == c.VariantId && v.IsActive, ct)) return Errors.NotFound("Товар не найден.");
        var available = await db.Stocks.Where(s => s.VariantId == c.VariantId).SumAsync(s => s.Quantity - s.Reserved, ct);
        if (available > 0) return Errors.Conflict("Товар уже в наличии.", "already_in_stock");

        StockSubscription sub;
        try { sub = StockSubscription.Create(c.VariantId, c.Email, current.UserId); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        // Повторная подписка того же адреса — не ошибка: сообщаем успех, не создавая дубль.
        var existing = await db.StockSubscriptions.AnyAsync(s => s.VariantId == c.VariantId && s.Email == sub.Email && s.NotifiedAt == null, ct);
        if (!existing)
        {
            var old = await db.StockSubscriptions.FirstOrDefaultAsync(s => s.VariantId == c.VariantId && s.Email == sub.Email, ct);
            if (old is not null) db.StockSubscriptions.Remove(old);
            db.StockSubscriptions.Add(sub);
            await db.SaveChangesAsync(ct);
        }
        return Unit.Value;
    }
}
