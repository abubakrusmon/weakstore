using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Delivery;

namespace Shop.Application.Features.Orders;

/// <summary>Валюта магазина — таджикский сомони.</summary>
public static class Money
{
    public const string Currency = "TJS";
}

/// <summary>Настройки оплаты (секция «Payments»).</summary>
public sealed class PaymentOptions
{
    public const string Section = "Payments";

    /// <summary>fake — заглушка для разработки; иное значение требует подключённого настоящего провайдера.</summary>
    public string Provider { get; set; } = "none";
    public string Currency { get; set; } = Money.Currency;
    /// <summary>true — холд при оплате и списание при вручении; false — списание сразу после оплаты.</summary>
    public bool TwoStage { get; set; } = true;
    /// <summary>Через сколько минут неоплаченный онлайн-заказ отменяется, а резерв снимается.</summary>
    public int UnpaidTimeoutMinutes { get; set; } = 30;
    /// <summary>Заказы дороже этой суммы (в сомони): онлайн-оплата или подтверждение телефона кодом.</summary>
    public decimal HighValueThreshold { get; set; } = 5000m;
}

public sealed record ProviderPaymentRequest(Guid PaymentId, Guid OrderId, long OrderNumber, decimal Amount, string Currency, bool Hold);
public sealed record ProviderPaymentResponse(bool Success, string? ProviderPaymentId, string? PaymentUrl, string? Error);
public sealed record ProviderResult(bool Success, string? ProviderId = null, string? Error = null);

public enum ProviderPaymentState { Pending, Authorized, Captured, Canceled, Unknown }

/// <summary>Состояние платежа по данным провайдера (для сверки). Success = false — узнать не удалось.</summary>
public sealed record ProviderStatusResult(bool Success, ProviderPaymentState State = ProviderPaymentState.Unknown,
    decimal CapturedAmount = 0, string? Error = null);

/// <summary>
/// Платёжный провайдер. Реализация-заглушка живёт в Infrastructure; настоящего провайдера
/// (Корти Милли, Alif, DC Next и т. п.) подключают отдельной реализацией этого интерфейса, не трогая остальной код.
/// </summary>
public interface IPaymentProvider
{
    string Name { get; }
    /// <summary>Создаёт платёж (с холдом, если hold = true) и возвращает ссылку для оплаты.</summary>
    Task<ProviderPaymentResponse> CreateAsync(ProviderPaymentRequest request, CancellationToken ct);
    /// <summary>Списывает удержанную сумму.</summary>
    Task<ProviderResult> CaptureAsync(string providerPaymentId, decimal amount, CancellationToken ct);
    /// <summary>Снимает холд.</summary>
    Task<ProviderResult> VoidAsync(string providerPaymentId, CancellationToken ct);
    Task<ProviderResult> RefundAsync(string providerPaymentId, decimal amount, string? reason, CancellationToken ct);
    /// <summary>Не все провайдеры умеют отдавать состояние платежа — тогда сверка по ним не выполняется.</summary>
    Task<ProviderStatusResult> GetStatusAsync(string providerPaymentId, CancellationToken ct) =>
        Task.FromResult(new ProviderStatusResult(false, Error: "Провайдер не поддерживает сверку."));
}

public sealed record ZoneCheckRequest(string? AddressText, double? Lat, double? Lng, Guid? ZoneId);

/// <summary>
/// Проверка, что адрес входит в зону доставки: по полигону зоны, если есть координаты, иначе по названиям районов.
/// </summary>
public interface IDeliveryZoneChecker
{
    Task<Result<DeliveryZone>> CheckAsync(ZoneCheckRequest request, CancellationToken ct);
}

public sealed class DistrictZoneChecker(IAppDbContext db) : IDeliveryZoneChecker
{
    public async Task<Result<DeliveryZone>> CheckAsync(ZoneCheckRequest r, CancellationToken ct)
    {
        var zones = await db.DeliveryZones.Where(z => z.IsActive).OrderBy(z => z.Name).ToListAsync(ct);
        if (zones.Count == 0) return Errors.Conflict("Доставка сейчас недоступна. Выберите самовывоз.", "zone_not_found");

        if (r.ZoneId is { } zoneId)
        {
            var zone = zones.FirstOrDefault(z => z.Id == zoneId);
            if (zone is null) return Errors.Conflict("Выбранная зона доставки недоступна.", "zone_not_found");
            if (!Matches(zone, r)) return NotMatched([zone], r);
            return zone;
        }

        // Сначала зоны с полигоном, затем с районами, последними — «открытые» (без полигона и районов).
        var match = zones.FirstOrDefault(z => z.HasPolygon && r.Lat is not null && r.Lng is not null && Matches(z, r))
                    ?? zones.FirstOrDefault(z => z.Districts.Count > 0 && Matches(z, r))
                    ?? zones.FirstOrDefault(z => !z.HasPolygon && z.Districts.Count == 0);
        if (match is null) return NotMatched(zones, r);
        return match;
    }

    private static bool Matches(DeliveryZone zone, ZoneCheckRequest r)
    {
        if (!zone.HasPolygon) return zone.ContainsAddress(r.AddressText);
        if (r.Lat is { } lat && r.Lng is { } lng) return zone.ContainsPoint(lat, lng);
        // Координат нет: полигон проверить нечем, остаются названия районов (если заданы).
        return zone.Districts.Count > 0 && zone.ContainsAddress(r.AddressText);
    }

    private static Error NotMatched(IReadOnlyList<DeliveryZone> candidates, ZoneCheckRequest r) =>
        (r.Lat is null || r.Lng is null) && candidates.Any(z => z.HasPolygon)
            ? Errors.Conflict("Отметьте адрес на карте: без координат проверить зону доставки нельзя.", "coordinates_required")
            : OutOfZone();

    private static Error OutOfZone() =>
        Errors.Conflict("Адрес вне зоны доставки. Укажите другой адрес или выберите самовывоз.", "out_of_zone");
}
