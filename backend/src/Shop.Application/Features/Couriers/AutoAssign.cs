using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Notifications;
using Shop.Application.Features.Orders;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Couriers;

// ================= Автоназначение =================
// Берутся готовые к выдаче заказы без курьера. Заказ, который админ вручную вернул в «готов к выдаче»,
// сохраняет прежнего курьера и поэтому не трогается: решение человека важнее автоматики.

public sealed record AutoAssignRunDto(int Assigned, int NoCourier, bool Conflict);

internal sealed record AssignmentCandidate(Guid CourierId, string Name, bool Fits, string? Rejected, double? DistanceKm, int ActiveOrders, double Score);

public sealed class AutoAssigner(IAppDbContext db)
{
    private const int Batch = 100;
    /// <summary>Расстояние, подставляемое в оценку, если геопозиция курьера или адрес неизвестны.</summary>
    private const double UnknownDistanceKm = 10;
    private static readonly TimeSpan RepeatNoCourier = TimeSpan.FromMinutes(15);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed class Worker
    {
        public required Courier Courier { get; init; }
        public required string Name { get; init; }
        public int Active { get; set; }
        public double? Lat { get; init; }
        public double? Lng { get; init; }
    }

    public async Task<bool> EnabledAsync(CancellationToken ct) => await db.NumberAsync(SettingKeys.AutoAssignEnabled, ct) >= 1;

    public async Task<AutoAssignRunDto> RunAsync(CancellationToken ct)
    {
        var orders = await db.Orders.Include(o => o.Items).Include(o => o.History)
            .Where(o => o.Status == OrderStatus.ReadyForDelivery && o.DeliveryType == DeliveryType.Courier && o.CourierId == null)
            .OrderBy(o => o.DueAt ?? o.CreatedAt).Take(Batch).ToListAsync(ct);
        if (orders.Count == 0) return new AutoAssignRunDto(0, 0, false);

        var maxOrders = (int)await db.NumberAsync(SettingKeys.AutoAssignMaxOrders, ct);
        var freshAfter = DateTime.UtcNow.AddMinutes(-(double)await db.NumberAsync(SettingKeys.LocationTtlMinutes, ct));
        var footKm = (double)await db.NumberAsync(SettingKeys.OnFootMaxKm, ct);
        var bikeKm = (double)await db.NumberAsync(SettingKeys.BicycleMaxKm, ct);
        var footKg = (double)await db.NumberAsync(SettingKeys.OnFootMaxKg, ct);
        var bikeKg = (double)await db.NumberAsync(SettingKeys.BicycleMaxKg, ct);

        var rows = await (from c in db.Couriers
                          join u in db.Users on c.Id equals u.Id
                          where !u.IsBlocked && u.DeletedAt == null && (c.Status == CourierStatus.Free || c.Status == CourierStatus.Busy)
                          select new { Courier = c, u.Name }).ToListAsync(ct);
        var ids = rows.Select(r => r.Courier.Id).ToList();
        var load = (await db.Orders.AsNoTracking()
                .Where(o => o.CourierId != null && ids.Contains(o.CourierId.Value) && CourierRules.InProgress.Contains(o.Status))
                .Select(o => o.CourierId!.Value).ToListAsync(ct))
            .CountBy(id => id).ToDictionary();
        var workers = rows.Select(r =>
        {
            var fresh = r.Courier.LocationUpdatedAt >= freshAfter && !r.Courier.LocationSuspicious;
            return new Worker
            {
                Courier = r.Courier, Name = r.Name, Active = load.GetValueOrDefault(r.Courier.Id),
                Lat = fresh ? r.Courier.CurrentLat : null, Lng = fresh ? r.Courier.CurrentLng : null
            };
        }).ToList();

        var variantIds = orders.SelectMany(o => o.Items).Select(i => i.VariantId).Distinct().ToList();
        var weights = await db.ProductVariants.AsNoTracking().Where(v => variantIds.Contains(v.Id))
            .ToDictionaryAsync(v => v.Id, v => v.WeightGrams, ct);

        var orderIds = orders.Select(o => o.Id).ToList();
        var since = DateTime.UtcNow - RepeatNoCourier;
        var recentlyFailed = (await db.AssignmentDecisions.AsNoTracking()
                .Where(d => orderIds.Contains(d.OrderId) && d.Outcome == AssignmentOutcome.NoCourier && d.CreatedAt >= since)
                .Select(d => d.OrderId).ToListAsync(ct)).ToHashSet();

        int assigned = 0, failed = 0;
        foreach (var order in orders)
        {
            var weightKg = order.Items.Sum(i => (double)weights.GetValueOrDefault(i.VariantId) * i.Quantity) / 1000;
            var candidates = workers.Select(w =>
            {
                double? km = w.Lat is { } la && w.Lng is { } ln && order.Lat is { } ola && order.Lng is { } oln
                    ? Math.Round(Geo.DistanceMeters(la, ln, ola, oln) / 1000, 2)
                    : null;
                var (maxKm, maxKg) = w.Courier.Transport switch
                {
                    TransportType.OnFoot => (footKm, footKg),
                    TransportType.Bicycle => (bikeKm, bikeKg),
                    _ => (double.MaxValue, double.MaxValue)
                };
                var rejected =
                    order.DeliveryZoneId is { } zone && w.Courier.ZoneIds.Count > 0 && !w.Courier.ZoneIds.Contains(zone) ? "zone"
                    : w.Active >= maxOrders ? "load"
                    : km > maxKm ? "distance"
                    : weightKg > maxKg ? "weight"
                    : null;
                return new AssignmentCandidate(w.Courier.Id, w.Name, rejected is null, rejected, km, w.Active,
                    Math.Round((km ?? UnknownDistanceKm) + w.Active * 2, 2));
            }).ToList();

            var best = candidates.Where(c => c.Fits)
                .OrderBy(c => c.Score).ThenBy(c => c.ActiveOrders)
                .ThenByDescending(c => workers.First(w => w.Courier.Id == c.CourierId).Courier.Rating)
                .FirstOrDefault();
            var details = JsonSerializer.Serialize(candidates.OrderBy(c => c.Score).Take(20), Json);

            if (best is null)
            {
                failed++;
                if (!recentlyFailed.Contains(order.Id))
                    db.AssignmentDecisions.Add(AssignmentDecision.Create(order.Id, null, AssignmentOutcome.NoCourier,
                        candidates.Count == 0 ? "Нет курьеров на смене." : "Ни один курьер на смене не подходит по правилам.", details, DateTime.UtcNow));
                continue;
            }

            var worker = workers.First(w => w.Courier.Id == best.CourierId);
            order.AssignCourier(best.CourierId, Guid.Empty, comment: "Автоназначение");
            worker.Courier.Status = CourierStatus.Busy;
            worker.Active++;
            new Notifier(db).CourierAssigned(order, best.CourierId);
            var where = best.DistanceKm is { } d ? $"{d:0.##} км" : "расстояние неизвестно";
            db.AssignmentDecisions.Add(AssignmentDecision.Create(order.Id, best.CourierId, AssignmentOutcome.Assigned,
                $"{best.Name}: {where}, активных заказов было {best.ActiveOrders}.", details, DateTime.UtcNow));

            // Каждый заказ сохраняется отдельно: конфликт по одному не отменяет уже назначенные.
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { return new AutoAssignRunDto(assigned, failed, true); }
            assigned++;
        }
        await db.SaveChangesAsync(ct);
        return new AutoAssignRunDto(assigned, failed, false);
    }
}

public sealed record AutoAssignStatusDto(bool Enabled, int MaxOrders, int Waiting);

public sealed record AutoAssignStatusQuery;

public sealed class AutoAssignStatusHandler(IAppDbContext db, AutoAssigner assigner, IPermissionService permissions, ICurrentUser current)
    : IHandler<AutoAssignStatusQuery, AutoAssignStatusDto>
{
    public async Task<Result<AutoAssignStatusDto>> Handle(AutoAssignStatusQuery q, CancellationToken ct)
    {
        var (_, zones) = await OrderScope.GetAsync(permissions, current, ct);
        var waiting = db.Orders.AsNoTracking()
            .Where(o => o.Status == OrderStatus.ReadyForDelivery && o.DeliveryType == DeliveryType.Courier && o.CourierId == null);
        if (zones.Count > 0) waiting = waiting.Where(o => o.DeliveryZoneId != null && zones.Contains(o.DeliveryZoneId.Value));
        return new AutoAssignStatusDto(await assigner.EnabledAsync(ct),
            (int)await db.NumberAsync(SettingKeys.AutoAssignMaxOrders, ct), await waiting.CountAsync(ct));
    }
}

public sealed record AssignmentDecisionDto(Guid Id, Guid OrderId, long OrderNumber, Guid? CourierId, string? CourierName,
    AssignmentOutcome Outcome, string Summary, JsonElement? Candidates, DateTime CreatedAt);

public sealed record ListAssignmentDecisionsQuery(Guid? OrderId, int Page = 1, int PageSize = 50);

public sealed class ListAssignmentDecisionsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<ListAssignmentDecisionsQuery, PagedResult<AssignmentDecisionDto>>
{
    public async Task<Result<PagedResult<AssignmentDecisionDto>>> Handle(ListAssignmentDecisionsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var (_, zones) = await OrderScope.GetAsync(permissions, current, ct);

        var query = from d in db.AssignmentDecisions.AsNoTracking()
                    join o in db.Orders.AsNoTracking() on d.OrderId equals o.Id
                    where (q.OrderId == null || d.OrderId == q.OrderId)
                          && (zones.Count == 0 || (o.DeliveryZoneId != null && zones.Contains(o.DeliveryZoneId.Value)))
                    select new { d, o.Number };
        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.d.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        var courierIds = rows.Where(r => r.d.CourierId != null).Select(r => r.d.CourierId!.Value).ToList();
        var names = await db.Users.AsNoTracking().Where(u => courierIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return new PagedResult<AssignmentDecisionDto>(rows.Select(r => new AssignmentDecisionDto(
            r.d.Id, r.d.OrderId, r.Number, r.d.CourierId,
            r.d.CourierId is { } c ? names.GetValueOrDefault(c) : null,
            r.d.Outcome, r.d.Summary,
            r.d.Details is null ? null : JsonSerializer.Deserialize<JsonElement>(r.d.Details),
            r.d.CreatedAt)).ToList(), total, page, size);
    }
}

public sealed record RunAutoAssignCommand;

/// <summary>Разовый запуск по кнопке: работает и при выключенной фоновой задаче.</summary>
public sealed class RunAutoAssignHandler(IAppDbContext db, AutoAssigner assigner, IDistributedLock locks,
    IPermissionService permissions, ICurrentUser current, IAuditLogger audit) : IHandler<RunAutoAssignCommand, AutoAssignRunDto>
{
    public async Task<Result<AutoAssignRunDto>> Handle(RunAutoAssignCommand c, CancellationToken ct)
    {
        var (_, zones) = await OrderScope.GetAsync(permissions, current, ct);
        if (zones.Count > 0) return Errors.Forbidden("Запуск по всем зонам недоступен при ограничении по зонам.", "out_of_zone");

        await using var handle = await locks.TryAcquireAsync(LockNames.AutoAssign, ct);
        if (handle is null) return Errors.Conflict("Автоназначение уже выполняется.", "auto_assign_busy");

        var result = await assigner.RunAsync(ct);
        audit.Log("orders.auto_assign_run", "Order", null, after: result);
        await db.SaveChangesAsync(ct);
        return result;
    }
}
