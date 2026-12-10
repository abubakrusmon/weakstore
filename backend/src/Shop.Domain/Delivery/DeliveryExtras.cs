using Shop.Domain.Common;

namespace Shop.Domain.Delivery;

public enum AssignmentOutcome
{
    Assigned = 0,
    NoCourier = 1,
    Conflict = 2
}

/// <summary>Запись журнала автоназначения: почему заказ достался этому курьеру (или никому).</summary>
public class AssignmentDecision : Entity
{
    private AssignmentDecision() { }

    public Guid OrderId { get; private set; }
    public Guid? CourierId { get; private set; }
    public AssignmentOutcome Outcome { get; private set; }
    public string Summary { get; private set; } = default!;
    /// <summary>JSON: кандидаты, их оценки и причины отказа.</summary>
    public string? Details { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static AssignmentDecision Create(Guid orderId, Guid? courierId, AssignmentOutcome outcome, string summary, string? details, DateTime utcNow) =>
        new() { OrderId = orderId, CourierId = courierId, Outcome = outcome, Summary = summary.Length > 500 ? summary[..500] : summary, Details = details, CreatedAt = utcNow };
}

/// <summary>Фото, сделанное курьером при вручении. Файл лежит в закрытом хранилище.</summary>
public class DeliveryPhoto : Entity
{
    private DeliveryPhoto() { }

    public Guid OrderId { get; private set; }
    public Guid CourierId { get; private set; }
    public string FileKey { get; private set; } = default!;
    public string ContentType { get; private set; } = default!;
    public int Size { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static DeliveryPhoto Create(Guid orderId, Guid courierId, string fileKey, string contentType, int size) =>
        new() { OrderId = orderId, CourierId = courierId, FileKey = fileKey, ContentType = contentType, Size = size };
}

/// <summary>Запланированная смена курьера. Дата и время — местные (Душанбе).</summary>
public class CourierScheduleEntry : Entity
{
    private CourierScheduleEntry() { }

    public Guid CourierId { get; private set; }
    public DateOnly Date { get; private set; }
    public TimeOnly From { get; private set; }
    public TimeOnly To { get; private set; }
    public Guid? ZoneId { get; private set; }
    public string? Note { get; private set; }
    public Guid CreatedBy { get; private set; }

    public static CourierScheduleEntry Create(Guid courierId, DateOnly date, TimeOnly from, TimeOnly to, Guid? zoneId, string? note, Guid createdBy)
    {
        var entry = new CourierScheduleEntry { CourierId = courierId, CreatedBy = createdBy };
        entry.Update(date, from, to, zoneId, note);
        return entry;
    }

    public void Update(DateOnly date, TimeOnly from, TimeOnly to, Guid? zoneId, string? note)
    {
        if (to <= from) throw new DomainException("Конец смены должен быть позже начала.");
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > 300 }) throw new DomainException("Комментарий к смене — не длиннее 300 символов.");
        Date = date;
        From = from;
        To = to;
        ZoneId = zoneId;
        Note = note;
    }

    public bool Overlaps(DateOnly date, TimeOnly from, TimeOnly to) => Date == date && from < To && From < to;
}

/// <summary>Сообщение чата «диспетчер ↔ курьер». Разговор один на курьера.</summary>
public class ChatMessage : Entity
{
    private ChatMessage() { }

    public const int MaxLength = 2000;

    public Guid CourierId { get; private set; }
    public Guid SenderId { get; private set; }
    public bool FromStaff { get; private set; }
    public string Text { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; private set; }

    public static ChatMessage Create(Guid courierId, Guid senderId, bool fromStaff, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new DomainException("Пустое сообщение.");
        text = text.Trim();
        if (text.Length > MaxLength) throw new DomainException($"Сообщение длиннее {MaxLength} символов.");
        return new ChatMessage { CourierId = courierId, SenderId = senderId, FromStaff = fromStaff, Text = text };
    }

    public void MarkRead(DateTime utcNow) => ReadAt ??= utcNow;
}

/// <summary>Точка геопозиции курьера. Подозрительные точки не отбрасываются, а помечаются.</summary>
public class CourierLocationPoint : Entity
{
    private CourierLocationPoint() { }

    public Guid CourierId { get; private set; }
    public double Lat { get; private set; }
    public double Lng { get; private set; }
    public double? AccuracyMeters { get; private set; }
    public DateTime At { get; private set; }
    public bool IsSuspicious { get; private set; }
    /// <summary>speed_jump или low_accuracy.</summary>
    public string? Reason { get; private set; }

    public static CourierLocationPoint Create(Guid courierId, double lat, double lng, double? accuracy, DateTime at, string? reason) =>
        new() { CourierId = courierId, Lat = lat, Lng = lng, AccuracyMeters = accuracy, At = at, Reason = reason, IsSuspicious = reason is not null };
}

public static class Geo
{
    public static double DistanceMeters(double lat1, double lng1, double lat2, double lng2)
    {
        static double Rad(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(Rad(lat2 - lat1) / 2), 2)
                + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(Rad(lng2 - lng1) / 2), 2);
        return 2 * 6_371_000 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

/// <summary>Правила правдоподобия геопозиции.</summary>
public static class LocationRules
{
    public const double MaxAccuracyMeters = 100;
    /// <summary>Перемещения меньше этого расстояния не считаются скачком (дрожание GPS).</summary>
    public const double MinJumpMeters = 200;

    public static double MaxSpeedKmh(TransportType transport) => transport switch
    {
        TransportType.OnFoot => 20,
        TransportType.Bicycle => 45,
        _ => 150
    };

    public static string? Check(TransportType transport, double lat, double lng, double? accuracy, DateTime now,
        double? previousLat, double? previousLng, DateTime? previousAt)
    {
        if (previousLat is { } plat && previousLng is { } plng && previousAt is { } at)
        {
            var distance = Geo.DistanceMeters(plat, plng, lat, lng) - (accuracy ?? 0);
            if (distance > MinJumpMeters)
            {
                var seconds = Math.Max(1, (now - at).TotalSeconds);
                if (distance / seconds * 3.6 > MaxSpeedKmh(transport)) return "speed_jump";
            }
        }
        return accuracy > MaxAccuracyMeters ? "low_accuracy" : null;
    }
}
