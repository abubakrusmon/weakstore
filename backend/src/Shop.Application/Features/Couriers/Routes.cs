using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Couriers;

// ================= Маршрут курьера =================

public sealed record RouteStopDto(int Position, Guid OrderId, long Number, OrderStatus Status, string? AddressText,
    double? Lat, double? Lng, DateOnly? SlotDate, TimeOnly? SlotFrom, TimeOnly? SlotTo, DateTime? DueAt,
    int? DistanceFromPreviousMeters, DateTime EtaAt, bool IsLate);

/// <param name="DistanceSource">«road» — расстояния по дорогам, «straight» — по прямой.</param>
public sealed record RouteDto(bool IsManual, IReadOnlyList<RouteStopDto> Stops, string DistanceSource);

internal sealed record PlannedStop(Order Order, int? DistanceMeters, DateTime EtaAt);

/// <summary>
/// Порядок объезда: сначала то, что уже в пути, затем по времени окончания слота, внутри одного слота — ближайший следующим.
/// Порядок выбирается по расстоянию по прямой; расстояния и время участков даёт IRouteProvider.
/// </summary>
internal static class RoutePlanner
{
    private const double RoadFactor = 1.3;
    private const double HandoverMinutes = 5;
    private const double PickUpMinutes = 10;
    private const double UnknownLegMinutes = 15;

    public static double SpeedKmh(TransportType transport) => transport switch
    {
        TransportType.OnFoot => 5,
        TransportType.Bicycle => 14,
        _ => 25
    };

    public static async Task<(bool IsManual, List<PlannedStop> Stops, string Source)> PlanAsync(IRouteProvider routes, Courier courier,
        IReadOnlyList<Order> orders, DateTime now, CancellationToken ct)
    {
        var manual = orders.Any(o => o.RoutePosition != null);
        var ordered = manual
            ? orders.OrderBy(o => o.RoutePosition ?? int.MaxValue).ThenBy(o => o.DueAt ?? DateTime.MaxValue).ThenBy(o => o.Number).ToList()
            : Auto(courier, orders);

        // Провайдеру отдаются все известные точки сразу: положение курьера и адреса с координатами по порядку объезда.
        var points = new List<RoutePoint>();
        var hasStart = courier is { CurrentLat: not null, CurrentLng: not null };
        if (hasStart) points.Add(new RoutePoint(courier.CurrentLat!.Value, courier.CurrentLng!.Value));
        points.AddRange(ordered.Where(o => o is { Lat: not null, Lng: not null }).Select(o => new RoutePoint(o.Lat!.Value, o.Lng!.Value)));
        var route = await routes.GetLegsAsync(points, courier.Transport, ct);

        var stops = new List<PlannedStop>();
        var minutes = 0d;
        var pickedUp = false;
        var visited = hasStart ? 1 : 0;   // сколько точек уже пройдено, считая начальную
        foreach (var order in ordered)
        {
            RouteLeg? leg = null;
            if (order is { Lat: not null, Lng: not null })
            {
                if (visited > 0) leg = route.Legs[visited - 1];
                visited++;
            }
            if (!pickedUp && order.Status == OrderStatus.AssignedToCourier)
            {
                minutes += PickUpMinutes;
                pickedUp = true;
            }
            minutes += leg switch
            {
                null => UnknownLegMinutes,
                { DurationSeconds: { } seconds } => seconds / 60,
                _ => leg.DistanceMeters * RoadFactor / 1000 / SpeedKmh(courier.Transport) * 60
            };
            stops.Add(new PlannedStop(order, leg is null ? null : (int)Math.Round(leg.DistanceMeters), now.AddMinutes(Math.Max(1, minutes))));
            minutes += HandoverMinutes;
        }
        return (manual, stops, route.Source);
    }

    private static List<Order> Auto(Courier courier, IReadOnlyList<Order> orders)
    {
        var result = new List<Order>();
        double? lat = courier.CurrentLat, lng = courier.CurrentLng;

        var groups = orders
            .GroupBy(o => (NotOnTheWay: o.Status != OrderStatus.OnTheWay, Due: o.DueAt ?? DateTime.MaxValue))
            .OrderBy(g => g.Key.NotOnTheWay).ThenBy(g => g.Key.Due);
        foreach (var group in groups)
        {
            var left = group.OrderBy(o => o.Number).ToList();
            while (left.Count > 0)
            {
                var next = lat is { } a && lng is { } b
                    ? left.OrderBy(o => o.Lat is { } c && o.Lng is { } d ? Geo.DistanceMeters(a, b, c, d) : double.MaxValue).First()
                    : left[0];
                left.Remove(next);
                result.Add(next);
                if (next.Lat != null && next.Lng != null) (lat, lng) = (next.Lat, next.Lng);
            }
        }
        return result;
    }

    public static async Task<RouteDto> BuildAsync(IAppDbContext db, IRouteProvider routes, Courier courier, IReadOnlyList<Order> orders, CancellationToken ct)
    {
        var (manual, stops, source) = await PlanAsync(routes, courier, orders, DateTime.UtcNow, ct);
        var slotIds = orders.Where(o => o.SlotId != null).Select(o => o.SlotId!.Value).ToList();
        var slots = await db.DeliverySlots.AsNoTracking().Where(s => slotIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        return new RouteDto(manual, stops.Select((s, i) =>
        {
            var slot = s.Order.SlotId is { } id ? slots.GetValueOrDefault(id) : null;
            return new RouteStopDto(i + 1, s.Order.Id, s.Order.Number, s.Order.Status, s.Order.AddressText, s.Order.Lat, s.Order.Lng,
                slot?.Date, slot?.From, slot?.To, s.Order.DueAt, s.DistanceMeters, s.EtaAt, s.Order.DueAt < s.EtaAt);
        }).ToList(), source);
    }
}

public sealed record GetRouteQuery;

public sealed class GetRouteHandler(IAppDbContext db, ICurrentUser current, IRouteProvider routes) : IHandler<GetRouteQuery, RouteDto>
{
    public async Task<Result<RouteDto>> Handle(GetRouteQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.CourierId == courier.Id && CourierRules.InProgress.Contains(o.Status)).ToListAsync(ct);
        return await RoutePlanner.BuildAsync(db, routes, courier, orders, ct);
    }
}

/// <param name="OrderIds">Все активные заказы курьера в нужном порядке. Пусто — вернуть автоматический порядок.</param>
public sealed record SetRouteOrderCommand(IReadOnlyList<Guid>? OrderIds);

public sealed class SetRouteOrderHandler(IAppDbContext db, ICurrentUser current, IRouteProvider routes) : IHandler<SetRouteOrderCommand, RouteDto>
{
    public async Task<Result<RouteDto>> Handle(SetRouteOrderCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        var orders = await db.Orders.Where(o => o.CourierId == courier.Id && CourierRules.InProgress.Contains(o.Status)).ToListAsync(ct);

        var ids = c.OrderIds ?? [];
        if (ids.Count == 0)
            foreach (var order in orders) order.SetRoutePosition(null);
        else
        {
            if (ids.Count != orders.Count || ids.Distinct().Count() != ids.Count || orders.Any(o => !ids.Contains(o.Id)))
                return Errors.Conflict("Передайте все активные заказы по одному разу. Обновите маршрут.", "route_mismatch");
            var position = ids.Select((id, i) => (id, i)).ToDictionary(x => x.id, x => x.i + 1);
            foreach (var order in orders) order.SetRoutePosition(position[order.Id]);
        }
        await db.SaveChangesAsync(ct);
        return await RoutePlanner.BuildAsync(db, routes, courier, orders, ct);
    }
}
