using Shop.Domain.Delivery;

namespace Shop.Application.Common;

public sealed record RoutePoint(double Lat, double Lng);

/// <param name="DurationSeconds">null — провайдер не знает время, его считают по скорости транспорта.</param>
public sealed record RouteLeg(double DistanceMeters, double? DurationSeconds);

/// <param name="Source">«road» — по дорогам от внешнего провайдера, «straight» — по прямой.</param>
public sealed record RouteLegs(string Source, IReadOnlyList<RouteLeg> Legs)
{
    public const string Road = "road";
    public const string Straight = "straight";
}

/// <summary>Расстояния между соседними точками маршрута. Реализация не бросает исключения при сбое, а считает по прямой.</summary>
public interface IRouteProvider
{
    Task<RouteLegs> GetLegsAsync(IReadOnlyList<RoutePoint> points, TransportType transport, CancellationToken ct);
}

/// <summary>Запасной расчёт: расстояние по прямой, без ключей и сети.</summary>
public sealed class StraightLineRouteProvider : IRouteProvider
{
    public Task<RouteLegs> GetLegsAsync(IReadOnlyList<RoutePoint> points, TransportType transport, CancellationToken ct) =>
        Task.FromResult(Calculate(points));

    public static RouteLegs Calculate(IReadOnlyList<RoutePoint> points) => new(RouteLegs.Straight,
        points.Zip(points.Skip(1), (a, b) => new RouteLeg(Geo.DistanceMeters(a.Lat, a.Lng, b.Lat, b.Lng), null)).ToList());
}
