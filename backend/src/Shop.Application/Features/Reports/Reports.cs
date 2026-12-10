using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Delivery;
using Shop.Domain.Notifications;
using Shop.Domain.Orders;
using static Shop.Application.Features.Reports.ReportBuilder;

namespace Shop.Application.Features.Reports;

// ================= Отчёты админа =================
// Область админа действует и здесь: зоны — для заказов и курьеров, категории — для продаж.

public static class ReportTypes
{
    public const string Sales = "sales";
    public const string Delivery = "delivery";
    public const string Couriers = "couriers";
    public const string Promo = "promo";
    public const string AbandonedCarts = "abandoned-carts";
    public const string Conversion = "conversion";
}

public sealed record ReportQuery(string Type, DateTime? From, DateTime? To);

public sealed class ReportHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current) : IHandler<ReportQuery, ReportDto>
{
    private const int DefaultDays = 30;
    private const int MaxDays = 400;

    public async Task<Result<ReportDto>> Handle(ReportQuery q, CancellationToken ct)
    {
        var snapshot = current.UserId is { } id ? await permissions.GetAsync(id, ct) : null;
        if (snapshot is null) return Errors.Unauthorized();
        var (from, to) = StoreTime.Range(q.From, q.To, DefaultDays);
        if (to <= from || (to - from).TotalDays > MaxDays)
            return Errors.Validation($"Период — от одного дня до {MaxDays}.", "bad_range");
        var (_, zones) = await OrderScope.GetAsync(permissions, current, ct);

        ReportDto? report = q.Type switch
        {
            ReportTypes.Sales => await SalesAsync(from, to, zones, await Scope.AllowedCategoriesAsync(permissions, current, ct), ct),
            ReportTypes.Delivery => await DeliveryAsync(from, to, zones, ct),
            ReportTypes.Couriers => await CouriersAsync(from, to, zones, ct),
            ReportTypes.Promo => await PromoAsync(from, to, zones, ct),
            ReportTypes.AbandonedCarts => await AbandonedAsync(from, to, ct),
            ReportTypes.Conversion => await ConversionAsync(from, to, ct),
            _ => null
        };
        if (report is null) return Errors.NotFound("Такого отчёта нет.");
        return snapshot.Has(Permissions.Reports.Finance) ? report : WithoutMoney(report);
    }

    private IQueryable<Order> ZoneOrders(IReadOnlyList<Guid> zones)
    {
        var query = db.Orders.AsNoTracking().AsQueryable();
        return zones.Count == 0 ? query : query.Where(o => o.DeliveryZoneId != null && zones.Contains(o.DeliveryZoneId.Value));
    }

    // ---------- Продажи: по вручённым заказам, по дате вручения ----------

    private async Task<ReportDto> SalesAsync(DateTime from, DateTime to, IReadOnlyList<Guid> zones, IReadOnlyList<Guid>? categories, CancellationToken ct)
    {
        var orders = await ZoneOrders(zones).Include(o => o.Items)
            .Where(o => (o.Status == OrderStatus.Delivered || o.Status == OrderStatus.PartiallyDelivered)
                        && o.DeliveredAt >= from && o.DeliveredAt < to).ToListAsync(ct);

        var variantIds = orders.SelectMany(o => o.Items).Select(i => i.VariantId).Distinct().ToList();
        var variants = await (from v in db.ProductVariants.AsNoTracking()
                              join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                              join c in db.Categories.AsNoTracking() on p.CategoryId equals c.Id
                              where variantIds.Contains(v.Id)
                              select new { v.Id, ProductId = p.Id, Product = p.Name, CategoryId = c.Id, Category = c.Name })
            .ToDictionaryAsync(x => x.Id, ct);

        var lines = orders.SelectMany(o => o.Items.Where(i => i.DeliveredQuantity > 0 && variants.ContainsKey(i.VariantId))
                .Select(i => new { OrderId = o.Id, Info = variants[i.VariantId], i.DeliveredQuantity, Sum = i.UnitPrice * i.DeliveredQuantity }))
            .Where(l => categories is null || categories.Contains(l.Info.CategoryId)).ToList();
        var orderCount = lines.Select(l => l.OrderId).Distinct().Count();
        var revenue = lines.Sum(l => l.Sum);

        var summary = new List<ReportMetric>
        {
            Count("orders", "Заказов с вручением", orderCount),
            Count("units", "Продано штук", lines.Sum(l => l.DeliveredQuantity)),
            Amount("itemsRevenue", "Выручка по товарам (до скидок на заказ)", revenue),
            Amount("avgOrder", "Средняя сумма товаров в заказе", orderCount == 0 ? 0 : revenue / orderCount),
        };
        // Скидки и доставка относятся к заказу целиком и не делятся по категориям.
        if (categories is null)
        {
            summary.Add(Amount("discounts", "Скидки на заказы (промокоды и баллы)", orders.Sum(o => o.Discount)));
            summary.Add(Amount("deliveryFees", "Плата за доставку", orders.Sum(o => o.DeliveryPrice)));
        }

        return Report(ReportTypes.Sales, from, to, summary,
            Table("products", "По товарам",
                [TextColumn("productId", "Id товара"), TextColumn("product", "Товар"), TextColumn("category", "Категория"),
                 NumberColumn("units", "Штук"), NumberColumn("orders", "Заказов"), MoneyColumn("revenue", "Выручка")],
                lines.GroupBy(l => (l.Info.ProductId, l.Info.Product, l.Info.Category)).OrderByDescending(g => g.Sum(l => l.Sum))
                    .Select(g => new object?[] { g.Key.ProductId, g.Key.Product, g.Key.Category, g.Sum(l => l.DeliveredQuantity),
                        g.Select(l => l.OrderId).Distinct().Count(), g.Sum(l => l.Sum) })),
            Table("categories", "По категориям",
                [TextColumn("category", "Категория"), NumberColumn("units", "Штук"), MoneyColumn("revenue", "Выручка")],
                lines.GroupBy(l => l.Info.Category).OrderByDescending(g => g.Sum(l => l.Sum))
                    .Select(g => new object?[] { g.Key, g.Sum(l => l.DeliveredQuantity), g.Sum(l => l.Sum) })));
    }

    // ---------- Доставка ----------

    private sealed record Attempt(DeliveryAttempt Data, Order Order);

    private async Task<List<Attempt>> AttemptsAsync(DateTime from, DateTime to, IReadOnlyList<Guid> zones, CancellationToken ct)
    {
        var attempts = await db.DeliveryAttempts.AsNoTracking().Where(a => a.CreatedAt >= from && a.CreatedAt < to).ToListAsync(ct);
        var ids = attempts.Select(a => a.OrderId).Distinct().ToList();
        var orders = await ZoneOrders(zones).Where(o => ids.Contains(o.Id)).ToDictionaryAsync(o => o.Id, ct);
        return attempts.Where(a => orders.ContainsKey(a.OrderId)).Select(a => new Attempt(a, orders[a.OrderId])).ToList();
    }

    private static bool IsDone(Attempt a) => a.Data.Result != DeliveryResult.Failed;

    /// <summary>Вовремя — вручён не позже конца слота плюс допустимое опоздание. Заказы без слота не учитываются.</summary>
    private static bool OnTime(Attempt a, double grace) => a.Order.DeliveredAt <= a.Order.DueAt!.Value.AddMinutes(grace);
    private static bool Timed(Attempt a) => IsDone(a) && a.Order.DueAt != null && a.Order.DeliveredAt != null;

    private static double? AverageMinutes(IEnumerable<double> values)
    {
        var list = values.ToList();
        return list.Count == 0 ? null : list.Average();
    }

    private async Task<ReportDto> DeliveryAsync(DateTime from, DateTime to, IReadOnlyList<Guid> zones, CancellationToken ct)
    {
        var grace = (double)await db.NumberAsync(SettingKeys.OnTimeGraceMinutes, ct);
        var attempts = await AttemptsAsync(from, to, zones, ct);
        var done = attempts.Where(IsDone).ToList();
        var timed = attempts.Where(Timed).ToList();
        var zoneNames = await db.DeliveryZones.AsNoTracking().ToDictionaryAsync(z => z.Id, z => z.Name, ct);

        double? FromOrder(IEnumerable<Attempt> list) =>
            AverageMinutes(list.Where(a => IsDone(a) && a.Order.DeliveredAt != null).Select(a => (a.Order.DeliveredAt!.Value - a.Order.CreatedAt).TotalMinutes));
        double? FromPickUp(IEnumerable<Attempt> list) =>
            AverageMinutes(list.Where(a => IsDone(a) && a.Order.DeliveredAt != null && a.Order.PickedUpAt != null)
                .Select(a => (a.Order.DeliveredAt!.Value - a.Order.PickedUpAt!.Value).TotalMinutes));

        return Report(ReportTypes.Delivery, from, to,
            [
                Count("attempts", "Выездов", attempts.Count),
                Count("delivered", "Доставлено", done.Count),
                Count("failed", "Не доставлено", attempts.Count - done.Count),
                Share("successRate", "Доля доставленных, %", done.Count, attempts.Count),
                Share("onTimeRate", "Доля доставленных вовремя, %", timed.Count(a => OnTime(a, grace)), timed.Count),
                Value("avgMinutesFromOrder", "Среднее время от заказа до вручения, минут", FromOrder(attempts)),
                Value("avgMinutesFromPickUp", "Среднее время в пути, минут", FromPickUp(attempts)),
            ],
            Table("failureReasons", "Причины недоставок",
                [TextColumn("reason", "Причина"), NumberColumn("count", "Случаев"), PercentColumn("share", "Доля, %")],
                attempts.Where(a => !IsDone(a)).GroupBy(a => a.Data.Reason ?? "Не указана").OrderByDescending(g => g.Count())
                    .Select(g => new object?[] { g.Key, g.Count(), Percent(g.Count(), attempts.Count - done.Count) })),
            Table("zones", "По зонам",
                [TextColumn("zone", "Зона"), NumberColumn("delivered", "Доставлено"), NumberColumn("failed", "Не доставлено"),
                 PercentColumn("onTimeRate", "Вовремя, %"), NumberColumn("avgMinutes", "Минут от заказа")],
                attempts.GroupBy(a => a.Order.DeliveryZoneId).Select(g => new object?[]
                {
                    g.Key is { } z ? zoneNames.GetValueOrDefault(z) ?? "Удалённая зона" : "Без зоны",
                    g.Count(IsDone), g.Count(a => !IsDone(a)),
                    Percent(g.Where(Timed).Count(a => OnTime(a, grace)), g.Count(Timed)),
                    FromOrder(g) is { } m ? Math.Round(m, 1) : null
                })));
    }

    private async Task<ReportDto> CouriersAsync(DateTime from, DateTime to, IReadOnlyList<Guid> zones, CancellationToken ct)
    {
        var grace = (double)await db.NumberAsync(SettingKeys.OnTimeGraceMinutes, ct);
        var attempts = await AttemptsAsync(from, to, zones, ct);
        var couriers = (await db.Couriers.AsNoTracking().ToListAsync(ct)).Where(c => CourierScope.CanManage(zones, c)).ToList();
        var ids = couriers.Select(c => c.Id).ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var shifts = await db.CourierShifts.AsNoTracking()
            .Where(s => ids.Contains(s.CourierId) && s.StartedAt < to && (s.EndedAt == null || s.EndedAt >= from)).ToListAsync(ct);
        var now = DateTime.UtcNow;

        var rows = couriers.Select(c =>
        {
            var mine = attempts.Where(a => a.Data.CourierId == c.Id).ToList();
            var own = shifts.Where(s => s.CourierId == c.Id).ToList();
            var hours = own.Sum(s => Math.Max(0, ((s.EndedAt ?? now) < to ? s.EndedAt ?? now : to)
                .Subtract(s.StartedAt > from ? s.StartedAt : from).TotalHours));
            var done = mine.Count(IsDone);
            var minutes = AverageMinutes(mine.Where(a => IsDone(a) && a.Order.DeliveredAt != null && a.Order.PickedUpAt != null)
                .Select(a => (a.Order.DeliveredAt!.Value - a.Order.PickedUpAt!.Value).TotalMinutes));
            return new
            {
                Active = mine.Count > 0 || own.Count > 0,
                Done = done,
                Values = new object?[]
                {
                    c.Id, names.GetValueOrDefault(c.Id), done, mine.Count - done, Percent(done, mine.Count),
                    Percent(mine.Where(Timed).Count(a => OnTime(a, grace)), mine.Count(Timed)),
                    minutes is { } m ? Math.Round(m, 1) : null, Math.Round(hours, 1),
                    hours >= 0.5 ? Math.Round(done / hours, 2) : null, c.Rating,
                    mine.Sum(a => a.Data.Earning), own.Sum(s => s.CashCollected)
                }
            };
        }).Where(r => r.Active).OrderByDescending(r => r.Done).ToList();

        return Report(ReportTypes.Couriers, from, to,
            [
                Count("couriers", "Работавших курьеров", rows.Count),
                Count("delivered", "Доставлено", rows.Sum(r => r.Done)),
                Amount("earnings", "Начислено курьерам", rows.Sum(r => (decimal)r.Values[10]!)),
            ],
            Table("couriers", "Эффективность курьеров",
                [TextColumn("courierId", "Id"), TextColumn("name", "Курьер"), NumberColumn("delivered", "Доставлено"),
                 NumberColumn("failed", "Не доставлено"), PercentColumn("successRate", "Успешных, %"), PercentColumn("onTimeRate", "Вовремя, %"),
                 NumberColumn("avgMinutes", "Минут в пути"), NumberColumn("hours", "Часов на смене"), NumberColumn("perHour", "Доставок в час"),
                 NumberColumn("rating", "Оценка"), MoneyColumn("earnings", "Начислено"), MoneyColumn("cash", "Принято наличными")],
                rows.Select(r => r.Values)));
    }

    // ---------- Промокоды: по заказам, оформленным в периоде ----------

    private async Task<ReportDto> PromoAsync(DateTime from, DateTime to, IReadOnlyList<Guid> zones, CancellationToken ct)
    {
        var orders = await ZoneOrders(zones)
            .Where(o => o.PromoCodeId != null && o.CreatedAt >= from && o.CreatedAt < to && o.Status != OrderStatus.Cancelled).ToListAsync(ct);
        var orderIds = orders.Select(o => o.Id).ToList();
        var usages = await db.PromoUsages.AsNoTracking().Where(u => orderIds.Contains(u.OrderId)).ToDictionaryAsync(u => u.OrderId, u => u.Discount, ct);
        var codes = await db.PromoCodes.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Code, ct);

        var groups = orders.GroupBy(o => o.PromoCodeId!.Value).Select(g =>
        {
            var delivered = g.Where(o => o.Status is OrderStatus.Delivered or OrderStatus.PartiallyDelivered).ToList();
            return new
            {
                Code = codes.GetValueOrDefault(g.Key) ?? "удалён",
                Orders = g.Count(), Delivered = delivered.Count, Customers = g.Select(o => o.UserId).Distinct().Count(),
                Discount = g.Sum(o => usages.GetValueOrDefault(o.Id)), Revenue = delivered.Sum(o => o.Total)
            };
        }).OrderByDescending(x => x.Orders).ToList();

        return Report(ReportTypes.Promo, from, to,
            [
                Count("orders", "Заказов с промокодом", orders.Count),
                Amount("discount", "Дано скидок", groups.Sum(g => g.Discount)),
                Amount("revenue", "Выручка по вручённым", groups.Sum(g => g.Revenue)),
            ],
            Table("codes", "По промокодам",
                [TextColumn("code", "Промокод"), NumberColumn("orders", "Заказов"), NumberColumn("delivered", "Вручено"),
                 NumberColumn("customers", "Покупателей"), MoneyColumn("discount", "Скидка"), MoneyColumn("revenue", "Выручка"),
                 MoneyColumn("avgOrder", "Средний чек")],
                groups.Select(g => new object?[] { g.Code, g.Orders, g.Delivered, g.Customers, g.Discount, g.Revenue,
                    g.Delivered == 0 ? null : g.Revenue / g.Delivered })));
    }

    // ---------- Брошенные корзины ----------

    private async Task<ReportDto> AbandonedAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var hours = (double)await db.NumberAsync(SettingKeys.AbandonedCartHours, ct);
        var border = DateTime.UtcNow.AddHours(-hours);
        var carts = await db.Carts.AsNoTracking().Include(c => c.Items)
            .Where(c => c.UpdatedAt >= from && c.UpdatedAt < to && c.UpdatedAt <= border && c.Items.Any()).ToListAsync(ct);

        var variantIds = carts.SelectMany(c => c.Items).Select(i => i.VariantId).Distinct().ToList();
        var variants = await (from v in db.ProductVariants.AsNoTracking()
                              join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                              where variantIds.Contains(v.Id)
                              select new { v.Id, v.Price, Product = p.Name, Variant = v.Name }).ToDictionaryAsync(x => x.Id, ct);

        // Возвращённым считается напоминание, после которого в течение недели был оформлен заказ.
        var reminders = await db.Outbox.AsNoTracking()
            .Where(m => m.Kind == "abandoned_cart" && m.Channel == NotificationChannel.Email && m.UserId != null && m.CreatedAt >= from && m.CreatedAt < to)
            .Select(m => new { UserId = m.UserId!.Value, m.CreatedAt }).ToListAsync(ct);
        var userIds = reminders.Select(r => r.UserId).Distinct().ToList();
        var orders = await db.Orders.AsNoTracking().Where(o => userIds.Contains(o.UserId) && o.CreatedAt >= from && o.Status != OrderStatus.Cancelled)
            .Select(o => new { o.UserId, o.CreatedAt, o.Total }).ToListAsync(ct);
        var recovered = reminders
            .Select(r => orders.FirstOrDefault(o => o.UserId == r.UserId && o.CreatedAt > r.CreatedAt && o.CreatedAt <= r.CreatedAt.AddDays(7)))
            .Where(o => o is not null).Distinct().ToList();

        var lines = carts.SelectMany(c => c.Items.Where(i => variants.ContainsKey(i.VariantId)).Select(i => new { Cart = c.Id, Info = variants[i.VariantId], i.Quantity }))
            .ToList();

        return Report(ReportTypes.AbandonedCarts, from, to,
            [
                Count("carts", "Брошенных корзин сейчас", carts.Count),
                Count("guestCarts", "Из них без входа", carts.Count(c => c.UserId == null)),
                Amount("value", "Сумма в брошенных корзинах", lines.Sum(l => l.Info.Price * l.Quantity)),
                Count("reminders", "Отправлено напоминаний", reminders.Count),
                Count("recovered", "Заказов после напоминания", recovered.Count),
                Share("recoveryRate", "Доля вернувшихся, %", recovered.Count, reminders.Count),
                Amount("recoveredRevenue", "Сумма таких заказов", recovered.Sum(o => o!.Total)),
            ],
            Table("products", "Что остаётся в корзинах",
                [TextColumn("product", "Товар"), TextColumn("variant", "Вариант"), NumberColumn("carts", "Корзин"),
                 NumberColumn("units", "Штук"), MoneyColumn("value", "Сумма")],
                lines.GroupBy(l => l.Info.Id).OrderByDescending(g => g.Select(l => l.Cart).Distinct().Count()).Take(100)
                    .Select(g => new object?[] { g.First().Info.Product, g.First().Info.Variant, g.Select(l => l.Cart).Distinct().Count(),
                        g.Sum(l => l.Quantity), g.Sum(l => l.Info.Price * l.Quantity) })));
    }

    // ---------- Конверсия: покупатели, зарегистрировавшиеся в периоде. Посещения сайта не отслеживаются. ----------

    private async Task<ReportDto> ConversionAsync(DateTime from, DateTime to, CancellationToken ct)
    {
        var users = (await db.Users.AsNoTracking()
            .Where(u => u.Type == UserType.Customer && u.CreatedAt >= from && u.CreatedAt < to)
            .Select(u => u.Id).ToListAsync(ct)).ToHashSet();
        var cartUsers = await db.Carts.AsNoTracking().Where(c => c.UserId != null && c.Items.Any()).Select(c => c.UserId!.Value).ToListAsync(ct);
        var orders = await db.Orders.AsNoTracking().Where(o => o.CreatedAt >= from)
            .Select(o => new { o.UserId, o.Status, o.CreatedAt }).ToListAsync(ct);

        var ordered = orders.Where(o => users.Contains(o.UserId)).Select(o => o.UserId).ToHashSet();
        var delivered = orders.Where(o => users.Contains(o.UserId) && o.Status is OrderStatus.Delivered or OrderStatus.PartiallyDelivered)
            .Select(o => o.UserId).ToHashSet();
        var withCart = cartUsers.Where(users.Contains).Concat(ordered).ToHashSet();
        var period = orders.Where(o => o.CreatedAt < to).ToList();

        var steps = new (string Key, string Title, int Count)[]
        {
            ("registered", "Зарегистрировались", users.Count),
            ("cart", "Положили товар в корзину", withCart.Count),
            ("ordered", "Оформили заказ", ordered.Count),
            ("delivered", "Получили заказ", delivered.Count),
        };

        return Report(ReportTypes.Conversion, from, to,
            [
                Share("conversion", "Конверсия из регистрации в полученный заказ, %", delivered.Count, users.Count),
                Count("ordersCreated", "Заказов оформлено за период (все покупатели)", period.Count),
                Count("ordersCancelled", "Из них отменено", period.Count(o => o.Status == OrderStatus.Cancelled)),
            ],
            Table("funnel", "Воронка",
                [TextColumn("step", "Шаг"), TextColumn("title", "Название"), NumberColumn("count", "Покупателей"),
                 PercentColumn("fromFirst", "От регистрации, %"), PercentColumn("fromPrevious", "От предыдущего шага, %")],
                steps.Select((s, i) => new object?[] { s.Key, s.Title, s.Count, Percent(s.Count, users.Count),
                    i == 0 ? Percent(s.Count, users.Count) : Percent(s.Count, steps[i - 1].Count) })));
    }
}

public sealed record ExportReportQuery(string Type, DateTime? From, DateTime? To);

public sealed class ExportReportHandler(IHandler<ReportQuery, ReportDto> reports, ISpreadsheet spreadsheet, IAppDbContext db, IAuditLogger audit)
    : IHandler<ExportReportQuery, FileResult>
{
    public async Task<Result<FileResult>> Handle(ExportReportQuery q, CancellationToken ct)
    {
        var report = await reports.Handle(new ReportQuery(q.Type, q.From, q.To), ct);
        if (!report.IsSuccess) return report.Error!;
        var file = ReportBuilder.ToExcel(spreadsheet, report.Value!);
        audit.Log("reports.export", "Report", q.Type, after: new { report.Value!.From, report.Value.To });
        await db.SaveChangesAsync(ct);
        return file;
    }
}
