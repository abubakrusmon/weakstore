namespace Shop.Domain.Access;

/// <summary>Ограничения админа, которые задаёт супер-админ.</summary>
public class AdminRestriction
{
    public Guid UserId { get; set; }

    /// <summary>Пусто = без ограничения по складам.</summary>
    public List<Guid> WarehouseIds { get; set; } = [];
    /// <summary>Пусто = без ограничения по зонам доставки.</summary>
    public List<Guid> ZoneIds { get; set; } = [];
    /// <summary>Пусто = без ограничения по категориям.</summary>
    public List<Guid> CategoryIds { get; set; } = [];

    public decimal? MaxRefundAmount { get; set; }
    public int? MaxDiscountPercent { get; set; }

    /// <summary>Срок действия аккаунта (для временных сотрудников).</summary>
    public DateTime? AccessExpiresAt { get; set; }

    /// <summary>Допустимые часы входа (UTC), например с 6 до 18. Оба null = без ограничения.</summary>
    public int? AllowedHourFromUtc { get; set; }
    public int? AllowedHourToUtc { get; set; }

    /// <summary>Пусто = любые IP.</summary>
    public List<string> AllowedIps { get; set; } = [];

    public bool IsHourAllowed(DateTime utcNow)
    {
        if (AllowedHourFromUtc is null || AllowedHourToUtc is null) return true;
        var h = utcNow.Hour;
        var from = AllowedHourFromUtc.Value;
        var to = AllowedHourToUtc.Value;
        return from <= to ? h >= from && h < to : h >= from || h < to;
    }

    public bool IsIpAllowed(string? ip) => AllowedIps.Count == 0 || (ip is not null && AllowedIps.Contains(ip));

    public bool IsExpired(DateTime utcNow) => AccessExpiresAt is not null && AccessExpiresAt <= utcNow;
}
