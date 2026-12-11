using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using Shop.Domain.Reviews;

namespace Shop.Application.Features.Admin;

public sealed record StatusCountDto(OrderStatus Status, int Count);
public sealed record DayStatDto(DateOnly Date, int Orders, int Delivered, decimal? Revenue);
public sealed record TopProductDto(Guid ProductId, string Name, int Quantity, decimal? Revenue);
public sealed record DashboardCourierDto(Guid Id, string Name, CourierStatus Status, int ActiveOrders);
/// <param name="Reason">not_delivered, overdue, not_accepted или unpaid.</param>
public sealed record ProblemOrderDto(Guid Id, long Number, OrderStatus Status, string Reason, DateTime CreatedAt, DateTime? DueAt);
public sealed record LowStockDto(Guid VariantId, Guid ProductId, string Product, string Variant, string Sku, Guid WarehouseId, string Warehouse, int Available, int Threshold);

/// <summary>Поля, на которые у админа нет права, приходят как null (а не как ноль).</summary>
public sealed record DashboardDto(
    DateTime From, DateTime To, string Currency,
    int Orders, int Delivered, int Cancelled, int NotDelivered, IReadOnlyList<StatusCountDto> ByStatus,
    decimal? Revenue, decimal? AverageCheck, decimal? OnTimeShare,
    IReadOnlyList<DayStatDto> Days, IReadOnlyList<TopProductDto> TopProducts,
    IReadOnlyList<ProblemOrderDto> ProblemOrders,
    IReadOnlyList<DashboardCourierDto>? CouriersOnShift, IReadOnlyList<LowStockDto>? LowStock, int? PendingReviews);

/// <summary>
/// Заказы считаются по дате оформления, выручка и «вовремя» — по дате вручения. Выручка — вручённое минус возвраты.
/// По умолчанию период — последние 30 дней. Админу с ограничением по складам или категориям выручка считается
/// только по своим позициям, без доставки, скидок на заказ и возвратов.
/// </summary>
public sealed record DashboardQuery(DateTime? From, DateTime? To);

public sealed class DashboardHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<DashboardQuery, DashboardDto>
{
    public async Task<Result<DashboardDto>> Handle(DashboardQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return Errors.Unauthorized();
        var rights = await permissions.GetAsync(userId, ct);
        if (rights is null) return Errors.Forbidden();

        var (from, to) = StoreTime.Range(q.From, q.To, 30);
        if (to <= from) return Errors.Validation("Конец периода раньше начала.", "bad_period");
        if ((to - from).TotalDays > 367) return Errors.Validation("Период — не больше года.", "bad_period");

        var finance = rights.Has(Permissions.Reports.Finance);
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        var zones = scope.Zones;
        var orders = db.Orders.AsNoTracking().VisibleTo(db, scope);

        var created = await orders.Where(o => o.CreatedAt >= from && o.CreatedAt < to)
            .Select(o => new { o.Status, o.CreatedAt }).ToListAsync(ct);
        var delivered = await orders.Include(o => o.Items)
            .Where(o => o.DeliveredAt != null && o.DeliveredAt >= from && o.DeliveredAt < to).ToListAsync(ct);

        var mine = await OrderVisibility.ItemFilterAsync(db, scope, delivered.SelectMany(o => o.Items), ct);
        decimal Earned(Order o) => scope.LimitsItems()
            ? o.Items.Where(mine).Sum(i => i.UnitPrice * i.DeliveredQuantity)
            : (o.Status == OrderStatus.PartiallyDelivered
                ? Math.Min(o.Total, o.Items.Sum(i => i.UnitPrice * i.DeliveredQuantity) + o.DeliveryPrice)
                : o.Total) - o.RefundedAmount;

        var revenue = delivered.Sum(Earned);
        var grace = TimeSpan.FromMinutes((double)await db.NumberAsync(SettingKeys.OnTimeGraceMinutes, ct));
        var timed = delivered.Where(o => o.DueAt != null).ToList();

        var days = new List<DayStatDto>();
        var createdByDay = created.GroupBy(o => StoreTime.DateOf(o.CreatedAt)).ToDictionary(g => g.Key, g => g.Count());
        var deliveredByDay = delivered.GroupBy(o => StoreTime.DateOf(o.DeliveredAt!.Value)).ToDictionary(g => g.Key, g => g.ToList());
        for (var d = StoreTime.DateOf(from); d <= StoreTime.DateOf(to.AddTicks(-1)); d = d.AddDays(1))
        {
            var list = deliveredByDay.GetValueOrDefault(d) ?? [];
            days.Add(new DayStatDto(d, createdByDay.GetValueOrDefault(d), list.Count, finance ? list.Sum(Earned) : null));
        }

        // Топ товаров по числу вручённых штук.
        var lines = delivered.SelectMany(o => o.Items).Where(i => i.DeliveredQuantity > 0 && mine(i)).ToList();
        var variantIds = lines.Select(i => i.VariantId).Distinct().ToList();
        var variantProducts = await (from v in db.ProductVariants.AsNoTracking()
                                     join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                                     where variantIds.Contains(v.Id)
                                     select new { v.Id, ProductId = p.Id, p.Name }).ToDictionaryAsync(x => x.Id, ct);
        var top = lines.Where(i => variantProducts.ContainsKey(i.VariantId))
            .GroupBy(i => (variantProducts[i.VariantId].ProductId, variantProducts[i.VariantId].Name))
            .Select(g => new TopProductDto(g.Key.ProductId, g.Key.Name, g.Sum(i => i.DeliveredQuantity),
                finance ? g.Sum(i => i.UnitPrice * i.DeliveredQuantity) : null))
            .OrderByDescending(t => t.Quantity).ThenBy(t => t.Name).Take(10).ToList();

        var problems = await ProblemsAsync(orders, ct);

        List<DashboardCourierDto>? couriers = null;
        if (rights.Has(Permissions.Couriers.View))
        {
            var onShift = await (from c in db.Couriers.AsNoTracking()
                                 join u in db.Users.AsNoTracking() on c.Id equals u.Id
                                 where u.DeletedAt == null && c.Status != CourierStatus.OffShift
                                 orderby u.Name
                                 select new { c.Id, u.Name, c.Status, c.ZoneIds }).ToListAsync(ct);
            if (zones.Count > 0) onShift = onShift.Where(c => c.ZoneIds.Count == 0 || c.ZoneIds.Any(zones.Contains)).ToList();
            var active = await db.Orders.AsNoTracking()
                .Where(o => o.CourierId != null && (o.Status == OrderStatus.AssignedToCourier || o.Status == OrderStatus.PickedUp || o.Status == OrderStatus.OnTheWay))
                .Select(o => o.CourierId!.Value).ToListAsync(ct);
            couriers = onShift.Select(c => new DashboardCourierDto(c.Id, c.Name, c.Status, active.Count(a => a == c.Id))).ToList();
        }

        List<LowStockDto>? low = null;
        if (rights.Has(Permissions.Stock.View))
        {
            var query = from s in db.Stocks.AsNoTracking()
                        join v in db.ProductVariants.AsNoTracking() on s.VariantId equals v.Id
                        join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                        join w in db.Warehouses.AsNoTracking() on s.WarehouseId equals w.Id
                        where s.LowStockThreshold > 0 && s.Quantity - s.Reserved <= s.LowStockThreshold && w.IsActive
                        select new { s, v, p, w };
            if (rights is { IsSuperAdmin: false, Restriction: { WarehouseIds.Count: > 0 } wr })
                query = query.Where(x => wr.WarehouseIds.Contains(x.w.Id));
            if (rights is { IsSuperAdmin: false, Restriction: { CategoryIds.Count: > 0 } cr })
                query = query.Where(x => cr.CategoryIds.Contains(x.p.CategoryId));
            low = (await query.OrderBy(x => x.s.Quantity - x.s.Reserved).Take(50).ToListAsync(ct))
                .Select(x => new LowStockDto(x.v.Id, x.p.Id, x.p.Name, x.v.Name, x.v.Sku, x.w.Id, x.w.Name, x.s.Available, x.s.LowStockThreshold))
                .ToList();
        }

        int? pending = rights.Has(Permissions.Content.ModerateReviews)
            ? await db.Reviews.CountAsync(r => r.Status == ReviewStatus.Pending, ct) : null;

        return new DashboardDto(from, to, Money.Currency,
            created.Count,
            created.Count(o => o.Status is OrderStatus.Delivered or OrderStatus.PartiallyDelivered),
            created.Count(o => o.Status == OrderStatus.Cancelled),
            created.Count(o => o.Status == OrderStatus.NotDelivered),
            created.GroupBy(o => o.Status).OrderBy(g => g.Key).Select(g => new StatusCountDto(g.Key, g.Count())).ToList(),
            finance ? revenue : null,
            finance && delivered.Count > 0 ? Math.Round(revenue / delivered.Count, 2) : null,
            timed.Count == 0 ? null : Math.Round((decimal)timed.Count(o => o.DeliveredAt <= o.DueAt!.Value + grace) / timed.Count, 4),
            days, top, problems, couriers, low, pending);
    }

    /// <summary>Проблемные заказы не зависят от выбранного периода: это то, что требует действий сейчас.</summary>
    private async Task<List<ProblemOrderDto>> ProblemsAsync(IQueryable<Order> orders, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var acceptBorder = now.AddMinutes(-(double)await db.NumberAsync(SettingKeys.CourierAcceptTimeoutMinutes, ct));
        var unpaidBorder = now.AddMinutes(-15);

        var candidates = await orders.Include(o => o.History)
            .Where(o => o.Status == OrderStatus.NotDelivered
                        || (o.Status == OrderStatus.AwaitingPayment && o.CreatedAt < unpaidBorder)
                        || (o.Status == OrderStatus.AssignedToCourier && o.CourierAcceptedAt == null)
                        || (o.DueAt != null && o.DueAt < now && o.Status != OrderStatus.Delivered && o.Status != OrderStatus.PartiallyDelivered
                            && o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Returned))
            .OrderBy(o => o.CreatedAt).Take(200).ToListAsync(ct);

        var result = new List<ProblemOrderDto>();
        foreach (var o in candidates)
        {
            string? reason = null;
            if (o.Status == OrderStatus.NotDelivered) reason = "not_delivered";
            else if (o.DueAt < now) reason = "overdue";
            else if (o.Status == OrderStatus.AwaitingPayment) reason = "unpaid";
            else if (o.Status == OrderStatus.AssignedToCourier
                     && o.History.Where(h => h.Status == OrderStatus.AssignedToCourier).Max(h => (DateTime?)h.CreatedAt) < acceptBorder)
                reason = "not_accepted";
            if (reason is not null) result.Add(new ProblemOrderDto(o.Id, o.Number, o.Status, reason, o.CreatedAt, o.DueAt));
        }
        return result.Take(50).ToList();
    }
}
