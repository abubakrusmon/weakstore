using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Couriers;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Orders;

/// <summary>Имя курьера и координаты отдаются, только пока заказ «В пути» (IsTracking = true).</summary>
/// <param name="EtaSource">«route» — расчёт по положению курьера, «slot» — конец выбранного интервала.</param>
/// <param name="StopsBefore">Сколько заказов курьер завезёт раньше (только вместе с EtaSource = route).</param>
public sealed record TrackingDto(Guid OrderId, OrderStatus Status, bool IsTracking, string? CourierName,
    double? Lat, double? Lng, DateTime? LocationUpdatedAt, DateTime? ArrivedAt, DateTime? DueAt,
    DateTime? EtaAt = null, int? EtaMinutes = null, string? EtaSource = null, int? StopsBefore = null);

public sealed record GetTrackingQuery(Guid OrderId);

public sealed class GetTrackingHandler(IAppDbContext db, ICurrentUser current, IRouteProvider routes) : IHandler<GetTrackingQuery, TrackingDto>
{
    public async Task<Result<TrackingDto>> Handle(GetTrackingQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == q.OrderId && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");

        var now = DateTime.UtcNow;
        int Minutes(DateTime at) => Math.Max(0, (int)Math.Ceiling((at - now).TotalMinutes));

        var due = order.IsFinal || order.Status == OrderStatus.NotDelivered ? null : order.DueAt;
        var bySlot = new TrackingDto(order.Id, order.Status, false, null, null, null, null, null, order.DueAt,
            due, due is { } at ? Minutes(at) : null, due is null ? null : "slot");

        if (order.Status != OrderStatus.OnTheWay || order.CourierId is not { } courierId) return bySlot;

        var courier = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courierId, ct);
        var name = await db.Users.AsNoTracking().Where(u => u.Id == courierId).Select(u => u.Name).FirstOrDefaultAsync(ct);
        // Точка, переданная до выезда с этим заказом, может быть старой, но она всё равно лучшая из известных.
        var tracking = bySlot with
        {
            IsTracking = true, CourierName = name, Lat = courier?.CurrentLat, Lng = courier?.CurrentLng,
            LocationUpdatedAt = courier?.LocationUpdatedAt, ArrivedAt = order.ArrivedAt
        };
        if (courier?.CurrentLat is null || courier.CurrentLng is null || order.Lat is null || order.Lng is null) return tracking;

        var active = await db.Orders.AsNoTracking()
            .Where(o => o.CourierId == courierId && CourierRules.InProgress.Contains(o.Status)).ToListAsync(ct);
        var stops = (await RoutePlanner.PlanAsync(routes, courier, active, now, ct)).Stops;
        var index = stops.FindIndex(s => s.Order.Id == order.Id);
        if (index < 0) return tracking;
        return tracking with { EtaAt = stops[index].EtaAt, EtaMinutes = Minutes(stops[index].EtaAt), EtaSource = "route", StopsBefore = index };
    }
}
