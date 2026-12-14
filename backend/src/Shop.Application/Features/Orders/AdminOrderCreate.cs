using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Notifications;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using Shop.Domain.Users;

namespace Shop.Application.Features.Orders;

// ================= Заказ по телефону =================

public sealed record OrderVariantDto(Guid VariantId, string Sku, string Name, decimal Price, int Available);
public sealed record OrderZoneDto(Guid Id, string Name, decimal Price, decimal? FreeFrom, decimal MinOrderAmount);

public sealed record AdminFindOrderVariantsQuery(string? Search);

/// <summary>Товары для заказа по телефону: цена с учётом акций и остаток на доступных админу складах.</summary>
public sealed class AdminFindOrderVariantsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminFindOrderVariantsQuery, List<OrderVariantDto>>
{
    public async Task<Result<List<OrderVariantDto>>> Handle(AdminFindOrderVariantsQuery q, CancellationToken ct)
    {
        var term = q.Search?.Trim().ToLower();
        if (term is not { Length: >= 2 }) return new List<OrderVariantDto>();
        var scope = await AdminScope.GetAsync(permissions, current, ct);

        var query = from v in db.ProductVariants.AsNoTracking()
                    join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                    where v.IsActive && p.Status == ProductStatus.Published
                        && (p.Name.ToLower().Contains(term) || v.Sku.ToLower().Contains(term))
                    orderby p.Name, v.Name
                    select new { v, p };
        if (scope.Categories.Count > 0) query = query.Where(x => scope.Categories.Contains(x.p.CategoryId));
        var found = await query.Take(20).ToListAsync(ct);

        var ids = found.Select(x => x.v.Id).ToList();
        var stocks = await db.Stocks.AsNoTracking().Where(s => ids.Contains(s.VariantId)).ToListAsync(ct);
        var book = await new PricingService(db).LoadAsync(ct);

        return found.Select(x => new OrderVariantDto(x.v.Id, x.v.Sku, $"{x.p.Name} — {x.v.Name}", book.For(x.p, x.v).Price,
            Math.Max(0, stocks.Where(s => s.VariantId == x.v.Id && scope.AllowsWarehouse(s.WarehouseId)).Sum(s => s.Available)))).ToList();
    }
}

public sealed record AdminOrderZonesQuery;

public sealed class AdminOrderZonesHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminOrderZonesQuery, List<OrderZoneDto>>
{
    public async Task<Result<List<OrderZoneDto>>> Handle(AdminOrderZonesQuery q, CancellationToken ct)
    {
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        var zones = await db.DeliveryZones.AsNoTracking().Where(z => z.IsActive).OrderBy(z => z.Name).ToListAsync(ct);
        return zones.Where(z => scope.AllowsZone(z.Id))
            .Select(z => new OrderZoneDto(z.Id, z.Name, z.Price, z.FreeFrom, z.MinOrderAmount)).ToList();
    }
}

public sealed record AdminOrderLine(Guid VariantId, int Quantity);

public sealed record AdminCreateOrderCommand(
    string ContactName, string ContactPhone, DeliveryType DeliveryType, PaymentMethod PaymentMethod,
    string? AddressText, Guid? ZoneId, string? Comment, IReadOnlyList<AdminOrderLine> Items);

/// <summary>
/// Оператор оформляет заказ за клиента. Клиент ищется по телефону; если его нет, заводится учётная запись без пароля:
/// потом клиент войдёт по SMS и увидит свой заказ. Оплата только при получении.
/// </summary>
public sealed class AdminCreateOrderHandler(
    IAppDbContext db, ICurrentUser current, IPermissionService permissions, PaymentService payments,
    OrderStatusService statuses, IDeliveryZoneChecker zoneChecker, IAuditLogger audit)
    : IHandler<AdminCreateOrderCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AdminCreateOrderCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        if (string.IsNullOrWhiteSpace(c.ContactName)) return Errors.Validation("Укажите имя получателя.", "contact_name_required");
        var phone = PhoneNormalizer.Normalize(c.ContactPhone);
        if (!OrderPhoneCode.IsTajik(phone)) return Errors.Validation("Укажите телефон получателя в формате +992XXXXXXXXX.", "bad_phone");
        if (c.PaymentMethod is not (PaymentMethod.CashOnDelivery or PaymentMethod.CardOnDelivery))
            return Errors.Validation("Заказ по телефону оплачивается при получении.", "bad_payment_method");
        if (!Enum.IsDefined(c.DeliveryType)) return Errors.Validation("Неизвестный способ доставки.");
        if (c.Items is not { Count: > 0 }) return Errors.Validation("Добавьте хотя бы один товар.", "cart_empty");
        if (c.Items.Any(i => i.Quantity is < 1 or > 100)) return Errors.Validation("Количество — от 1 до 100.");

        var scope = await AdminScope.GetAsync(permissions, current, ct);
        var lines = c.Items.GroupBy(i => i.VariantId).Select(g => new AdminOrderLine(g.Key, g.Sum(x => x.Quantity))).ToList();
        var ids = lines.Select(i => i.VariantId).ToList();
        var variants = await db.ProductVariants.Where(v => ids.Contains(v.Id) && v.IsActive).ToListAsync(ct);
        var productIds = variants.Select(v => v.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking()
            .Where(p => productIds.Contains(p.Id) && p.Status == ProductStatus.Published).ToDictionaryAsync(p => p.Id, ct);
        var stocks = (await db.Stocks.Where(s => ids.Contains(s.VariantId)).ToListAsync(ct))
            .Where(s => scope.AllowsWarehouse(s.WarehouseId)).ToList();

        foreach (var line in lines)
        {
            var variant = variants.FirstOrDefault(v => v.Id == line.VariantId);
            if (variant is null || !products.TryGetValue(variant.ProductId, out var product))
                return Errors.Conflict("Один из товаров больше недоступен.", "item_unavailable");
            if (scope.Categories.Count > 0 && !scope.Categories.Contains(product.CategoryId))
                return Errors.Forbidden("Товар вне вашей области доступа.", "out_of_scope");
            var available = stocks.Where(s => s.VariantId == line.VariantId).Sum(s => s.Available);
            if (line.Quantity > available)
                return Errors.Conflict($"Товара «{product.Name}» осталось {Math.Max(0, available)} шт.", "not_enough_stock");
        }

        var book = await new PricingService(db).LoadAsync(ct);
        var priceOf = variants.ToDictionary(v => v.Id, v => book.For(products[v.ProductId], v).Price);
        var subtotal = lines.Sum(l => priceOf[l.VariantId] * l.Quantity);

        DeliveryZone? zone = null;
        decimal deliveryPrice = 0;
        var address = c.DeliveryType == DeliveryType.Courier ? c.AddressText?.Trim() : null;
        if (c.DeliveryType == DeliveryType.Courier)
        {
            if (string.IsNullOrWhiteSpace(address)) return Errors.Validation("Укажите адрес доставки.", "address_required");
            var checkedZone = await zoneChecker.CheckAsync(new ZoneCheckRequest(address, null, null, c.ZoneId), ct);
            if (!checkedZone.IsSuccess) return checkedZone.Error!;
            zone = checkedZone.Value!;
            if (subtotal < zone.MinOrderAmount) return Errors.Validation($"Минимальная сумма заказа для доставки — {zone.MinOrderAmount:0.##} сомони.", "min_order");
            deliveryPrice = zone.CalculatePrice(subtotal);
        }
        if (!scope.AllowsZone(zone?.Id)) return AdminScope.ForeignZone;

        var user = await db.Users.FirstOrDefaultAsync(u => u.DeletedAt == null && u.Phone == phone, ct);
        if (user is null)
        {
            user = User.Create(UserType.Customer, c.ContactName, null, phone, "!", actorId);
            db.Users.Add(user);
        }
        else if (user.Type != UserType.Customer)
            return Errors.Conflict("Этот номер принадлежит сотруднику. Укажите номер клиента.", "staff_phone");
        else if (user.IsBlocked)
            return Errors.Conflict("Клиент с этим номером заблокирован.", "customer_blocked");

        Order order;
        try
        {
            order = Order.Create(user.Id, c.DeliveryType, c.PaymentMethod, c.ContactName, phone!, address, null, null,
                c.Comment, zone?.Id, null, subtotal, 0, deliveryPrice, null, RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString());

            foreach (var line in lines)
            {
                var variant = variants.First(v => v.Id == line.VariantId);
                var left = line.Quantity;
                foreach (var stock in stocks.Where(s => s.VariantId == line.VariantId && s.Available > 0).OrderByDescending(s => s.Available))
                {
                    if (left == 0) break;
                    var take = Math.Min(left, stock.Available);
                    stock.Reserve(take);
                    order.AddItem(variant.Id, stock.WarehouseId, variant.Sku, $"{products[variant.ProductId].Name} — {variant.Name}", priceOf[variant.Id], take);
                    left -= take;
                }
            }
        }
        catch (DomainException ex) { return Errors.Conflict(ex.Message); }

        db.Orders.Add(order);
        var moved = await statuses.ApplyAsync(order, OrderStatus.Confirmed, actorId, "Оформлен по телефону", false, ct);
        if (!moved.IsSuccess) return moved.Error!;
        db.Payments.Add(payments.NewFor(order));
        audit.Log("orders.create_by_phone", "Order", order.Id.ToString(), after: new { order.Total, Items = lines.Count });
        await db.SaveChangesAsync(ct);

        // Номер заказа выдаёт база, поэтому уведомления — после сохранения.
        await new Notifier(db).OrderPlacedAsync(order, ct);
        await db.SaveChangesAsync(ct);

        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        return OrderMapper.ToDto(order, false, mask);
    }
}

// ================= Правка контактов заказа =================

public sealed record AdminEditOrderCommand(Guid OrderId, string ContactName, string ContactPhone, string? AddressText, string? Comment);

/// <summary>Исправить получателя, адрес и комментарий, пока курьер не забрал заказ. Состав и сумма не меняются.</summary>
public sealed class AdminEditOrderHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<AdminEditOrderCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AdminEditOrderCommand c, CancellationToken ct)
    {
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, c.OrderId, ct);
        if (order is null) return error!;
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        // Без права на личные данные админ видит маску и сохранил бы её вместо настоящих данных.
        if (mask) return Errors.Forbidden("Нет права на личные данные клиентов.");

        var phone = PhoneNormalizer.Normalize(c.ContactPhone);
        if (!OrderPhoneCode.IsTajik(phone)) return Errors.Validation("Укажите телефон получателя в формате +992XXXXXXXXX.", "bad_phone");

        var before = new { order.ContactName, order.ContactPhone, order.AddressText, order.Comment };
        try { order.EditContact(c.ContactName, phone!, c.AddressText, c.Comment); }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "cannot_edit"); }

        audit.Log("orders.edit", "Order", order.Id.ToString(), before,
            new { order.ContactName, order.ContactPhone, order.AddressText, order.Comment });
        await db.SaveChangesAsync(ct);
        return OrderMapper.ToDto(order, false, false);
    }
}
