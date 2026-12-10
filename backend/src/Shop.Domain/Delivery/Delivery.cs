using Shop.Domain.Common;

namespace Shop.Domain.Delivery;

public class DeliveryZone : Entity
{
    private DeliveryZone() { }

    public string Name { get; private set; } = default!;
    /// <summary>Полигон зоны в формате GeoJSON (на этапе 2 заменить на PostGIS geometry).</summary>
    public string? PolygonGeoJson { get; private set; }
    public decimal Price { get; private set; }
    public decimal? FreeFrom { get; private set; }
    public decimal MinOrderAmount { get; private set; }
    public bool ExpressEnabled { get; private set; }
    public bool IsActive { get; private set; } = true;
    /// <summary>Районы и улицы зоны. Адрес попадает в зону, если содержит любое из названий. Пусто — зона принимает любой адрес.</summary>
    public List<string> Districts { get; private set; } = [];

    public static DeliveryZone Create(string name, decimal price, decimal? freeFrom, decimal minOrderAmount, string? polygonGeoJson = null,
        IEnumerable<string>? districts = null)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название зоны обязательно.");
        if (price < 0 || minOrderAmount < 0) throw new DomainException("Суммы зоны не могут быть отрицательными.");
        if (!string.IsNullOrWhiteSpace(polygonGeoJson) && !GeoPolygon.TryParse(polygonGeoJson, out _))
            throw new DomainException("Полигон зоны должен быть GeoJSON Polygon или MultiPolygon с координатами [долгота, широта].");
        if (string.IsNullOrWhiteSpace(polygonGeoJson)) polygonGeoJson = null;
        return new DeliveryZone
        {
            Name = name.Trim(), Price = price, FreeFrom = freeFrom, MinOrderAmount = minOrderAmount, PolygonGeoJson = polygonGeoJson,
            Districts = (districts ?? []).Select(d => d.Trim()).Where(d => d.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        };
    }

    public void Update(string name, decimal price, decimal? freeFrom, decimal minOrderAmount, string? polygonGeoJson,
        IEnumerable<string>? districts, bool expressEnabled, bool isActive)
    {
        var checkedValues = Create(name, price, freeFrom, minOrderAmount, polygonGeoJson, districts);
        Name = checkedValues.Name;
        Price = price;
        FreeFrom = freeFrom;
        MinOrderAmount = minOrderAmount;
        PolygonGeoJson = checkedValues.PolygonGeoJson;
        Districts = checkedValues.Districts;
        ExpressEnabled = expressEnabled;
        IsActive = isActive;
    }

    public bool HasPolygon => !string.IsNullOrWhiteSpace(PolygonGeoJson);

    /// <summary>Попадает ли точка в полигон зоны. false, если полигона нет.</summary>
    public bool ContainsPoint(double lat, double lng) => GeoPolygon.TryParse(PolygonGeoJson, out var polygon) && polygon!.Contains(lat, lng);

    /// <summary>Проверка по названиям районов (когда нет полигона или координат).</summary>
    public bool ContainsAddress(string? addressText)
    {
        if (Districts.Count == 0) return true;
        if (string.IsNullOrWhiteSpace(addressText)) return false;
        return Districts.Any(d => addressText.Contains(d, StringComparison.OrdinalIgnoreCase));
    }

    public decimal CalculatePrice(decimal subtotal) => FreeFrom is not null && subtotal >= FreeFrom ? 0m : Price;
}

public class DeliverySlot : Entity
{
    private DeliverySlot() { }

    public Guid ZoneId { get; private set; }
    public DateOnly Date { get; private set; }
    public TimeOnly From { get; private set; }
    public TimeOnly To { get; private set; }
    public int Capacity { get; private set; }
    public int Booked { get; private set; }

    public bool HasFreePlaces => Booked < Capacity;

    public void Update(TimeOnly from, TimeOnly to, int capacity)
    {
        if (to <= from) throw new DomainException("Конец слота должен быть позже начала.");
        if (capacity <= 0) throw new DomainException("Вместимость слота должна быть больше нуля.");
        if (capacity < Booked) throw new DomainException($"В слоте уже {Booked} заказов: вместимость не может быть меньше.");
        From = from;
        To = to;
        Capacity = capacity;
    }

    public static DeliverySlot Create(Guid zoneId, DateOnly date, TimeOnly from, TimeOnly to, int capacity)
    {
        if (to <= from) throw new DomainException("Конец слота должен быть позже начала.");
        if (capacity <= 0) throw new DomainException("Вместимость слота должна быть больше нуля.");
        return new DeliverySlot { ZoneId = zoneId, Date = date, From = from, To = to, Capacity = capacity };
    }

    public void Book()
    {
        if (!HasFreePlaces) throw new DomainException("В выбранном слоте нет мест.");
        Booked++;
    }

    public void Release() => Booked = Math.Max(0, Booked - 1);
}

public enum TransportType
{
    OnFoot = 0,
    Bicycle = 1,
    Car = 2
}

public enum CourierStatus
{
    OffShift = 0,
    Free = 1,
    Busy = 2,
    Break = 3
}

/// <summary>Профиль курьера. Id совпадает с Id пользователя.</summary>
public class Courier
{
    public Guid Id { get; set; }
    public TransportType Transport { get; set; }
    public CourierStatus Status { get; set; } = CourierStatus.OffShift;
    public List<Guid> ZoneIds { get; set; } = [];
    public double? CurrentLat { get; set; }
    public double? CurrentLng { get; set; }
    public DateTime? LocationUpdatedAt { get; set; }
    public decimal Rating { get; set; } = 5m;
    /// <summary>Точность последней точки в метрах, если приложение её передало.</summary>
    public double? LocationAccuracy { get; set; }
    /// <summary>Последняя точка выглядит неправдоподобно (скачок скорости или низкая точность).</summary>
    public bool LocationSuspicious { get; set; }

    public void UpdateLocation(double lat, double lng, double? accuracy = null, bool suspicious = false)
    {
        if (double.IsNaN(lat) || double.IsNaN(lng) || lat is < -90 or > 90 || lng is < -180 or > 180)
            throw new DomainException("Некорректные координаты.");
        CurrentLat = lat;
        CurrentLng = lng;
        LocationAccuracy = accuracy;
        LocationSuspicious = suspicious;
        LocationUpdatedAt = DateTime.UtcNow;
    }
}

public class CourierShift : Entity
{
    private CourierShift() { }

    public Guid CourierId { get; private set; }
    public DateTime StartedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? EndedAt { get; private set; }
    public decimal CashCollected { get; private set; }
    public decimal CashHandedOver { get; private set; }
    /// <summary>Принято картой через терминал курьера (в наличные к сдаче не входит).</summary>
    public decimal CardCollected { get; private set; }
    public TransportType Transport { get; private set; }

    public static CourierShift Start(Guid courierId, TransportType transport = TransportType.OnFoot) =>
        new() { CourierId = courierId, Transport = transport };
    public void AddCash(decimal amount) => CashCollected += amount;
    public void AddCard(decimal amount) => CardCollected += amount;
    public void End() => EndedAt ??= DateTime.UtcNow;
    public void HandOver(decimal amount) => CashHandedOver += amount;
}

public enum DeliveryResult
{
    Delivered = 0,
    Partial = 1,
    Failed = 2
}

public class DeliveryAttempt : Entity
{
    private DeliveryAttempt() { }

    public Guid OrderId { get; private set; }
    public Guid CourierId { get; private set; }
    public DeliveryResult Result { get; private set; }
    public string? Reason { get; private set; }
    public string? PhotoUrl { get; private set; }
    public string? Comment { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    /// <summary>Заработок курьера по тарифу на момент доставки: изменение тарифа не переписывает прошлое.</summary>
    public decimal Earning { get; private set; }

    public static DeliveryAttempt Create(Guid orderId, Guid courierId, DeliveryResult result, string? reason, string? comment, string? photoUrl, decimal earning = 0) =>
        new() { OrderId = orderId, CourierId = courierId, Result = result, Reason = reason, Comment = comment, PhotoUrl = photoUrl, Earning = earning };
}
