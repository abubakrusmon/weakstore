using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;
using Shop.Domain.Delivery;

namespace Shop.Infrastructure.Services;

/// <summary>Настройки «Routing». Ключ задаётся только переменной окружения или appsettings.Local.json.</summary>
public sealed class RoutingOptions
{
    public const string Section = "Routing";
    /// <summary>straight — по прямой (по умолчанию), osrm — сервис с API, совместимым с OSRM.</summary>
    public string Provider { get; set; } = "straight";
    public string BaseUrl { get; set; } = "";
    /// <summary>{profile} и {coordinates} подставляются. Для Mapbox: directions/v5/mapbox/{profile}/{coordinates}.</summary>
    public string PathTemplate { get; set; } = "route/v1/{profile}/{coordinates}";
    public string ApiKey { get; set; } = "";
    public string ApiKeyParameter { get; set; } = "access_token";
    public string CarProfile { get; set; } = "driving";
    public string BicycleProfile { get; set; } = "cycling";
    public string FootProfile { get; set; } = "walking";
    public int TimeoutSeconds { get; set; } = 3;
    public int CacheSeconds { get; set; } = 60;
    /// <summary>Сколько не обращаться к провайдеру после сбоя, чтобы каждый запрос не ждал таймаута.</summary>
    public int CooldownSeconds { get; set; } = 30;
}

/// <summary>Живёт всё время работы приложения: в нём пауза после сбоя.</summary>
public sealed class RoutingCircuit
{
    private long _openUntilTicks;
    public bool IsOpen => DateTime.UtcNow.Ticks < Interlocked.Read(ref _openUntilTicks);
    public void Trip(TimeSpan pause) => Interlocked.Exchange(ref _openUntilTicks, DateTime.UtcNow.Add(pause).Ticks);
}

public sealed class OsrmRouteProvider(HttpClient http, RoutingOptions options, IMemoryCache cache, RoutingCircuit circuit,
    ILogger<OsrmRouteProvider> logger) : IRouteProvider
{
    // Публичные сервисы ограничивают число точек в запросе; длинный маршрут курьера считается по прямой.
    private const int MaxPoints = 25;

    public async Task<RouteLegs> GetLegsAsync(IReadOnlyList<RoutePoint> points, TransportType transport, CancellationToken ct)
    {
        var straight = StraightLineRouteProvider.Calculate(points);
        if (points.Count < 2 || points.Count > MaxPoints || circuit.IsOpen) return straight;

        var profile = transport switch
        {
            TransportType.OnFoot => options.FootProfile,
            TransportType.Bicycle => options.BicycleProfile,
            _ => options.CarProfile
        };
        // Четыре знака после запятой — это около 10 м: пока курьер стоит, повторно не спрашиваем.
        var coordinates = string.Join(';', points.Select(p => string.Create(CultureInfo.InvariantCulture, $"{p.Lng:0.####},{p.Lat:0.####}")));
        var key = $"route:{profile}:{coordinates}";
        if (cache.TryGetValue(key, out RouteLegs? cached) && cached is not null) return cached;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 1, 30)));
            var path = options.PathTemplate.Replace("{profile}", profile).Replace("{coordinates}", coordinates);
            var url = $"{options.BaseUrl.TrimEnd('/')}/{path.TrimStart('/')}?overview=false";
            if (options.ApiKey.Length > 0)
                url += $"&{Uri.EscapeDataString(options.ApiKeyParameter)}={Uri.EscapeDataString(options.ApiKey)}";

            using var response = await http.GetAsync(url, timeout.Token);
            if (!response.IsSuccessStatusCode) return Fail($"HTTP {(int)response.StatusCode}", straight);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(timeout.Token);
            var legs = body.GetProperty("routes")[0].GetProperty("legs").EnumerateArray()
                .Select(l => new RouteLeg(l.GetProperty("distance").GetDouble(), l.GetProperty("duration").GetDouble())).ToList();
            if (legs.Count != points.Count - 1 || legs.Any(l => !(l.DistanceMeters is >= 0 and < 1e7) || !(l.DurationSeconds is >= 0 and < 1e6)))
                return Fail("неожиданный ответ", straight);

            var result = new RouteLegs(RouteLegs.Road, legs);
            cache.Set(key, result, TimeSpan.FromSeconds(Math.Max(1, options.CacheSeconds)));
            return result;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested
            && ex is HttpRequestException or OperationCanceledException or JsonException or KeyNotFoundException
                or InvalidOperationException or IndexOutOfRangeException)
        {
            // Адрес запроса в журнал не пишется: в нём может быть ключ.
            return Fail(ex.GetType().Name, straight);
        }
    }

    private RouteLegs Fail(string reason, RouteLegs fallback)
    {
        circuit.Trip(TimeSpan.FromSeconds(Math.Max(0, options.CooldownSeconds)));
        logger.LogWarning("Провайдер маршрутов недоступен ({Reason}), расстояния считаются по прямой", reason);
        return fallback;
    }
}
