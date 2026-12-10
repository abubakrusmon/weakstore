using Shop.Domain.Common;

namespace Shop.Domain.Marketing;

public enum PromoType
{
    Percent = 0,
    FixedAmount = 1,
    FreeDelivery = 2
}

public class PromoCode : Entity
{
    private PromoCode() { }

    public string Code { get; private set; } = default!;
    public PromoType Type { get; private set; }
    public decimal Value { get; private set; }
    public decimal MinOrderAmount { get; private set; }
    public DateTime? ValidFrom { get; private set; }
    public DateTime? ValidTo { get; private set; }
    public int? UsageLimit { get; private set; }
    public int UsedCount { get; private set; }
    public bool IsActive { get; private set; } = true;
    public Guid CreatedBy { get; private set; }

    /// <summary>Потолок скидки в рублях (для процентных кодов); null — без потолка.</summary>
    public decimal? MaxDiscountAmount { get; private set; }
    /// <summary>Сколько раз один покупатель может использовать код; null — без ограничения.</summary>
    public int? PerUserLimit { get; private set; }
    public bool FirstOrderOnly { get; private set; }
    /// <summary>Если заданы категории или товары — скидка считается только по подходящим позициям (категории включают вложенные).</summary>
    public List<Guid> CategoryIds { get; private set; } = [];
    public List<Guid> ProductIds { get; private set; } = [];

    public bool HasProductScope => CategoryIds.Count > 0 || ProductIds.Count > 0;

    public static PromoCode Create(string code, PromoType type, decimal value, decimal minOrderAmount,
        DateTime? validFrom, DateTime? validTo, int? usageLimit, Guid createdBy,
        int? perUserLimit = null, decimal? maxDiscountAmount = null, bool firstOrderOnly = false,
        IEnumerable<Guid>? categoryIds = null, IEnumerable<Guid>? productIds = null)
    {
        if (string.IsNullOrWhiteSpace(code)) throw new DomainException("Код промокода обязателен.");
        if (type == PromoType.Percent && (value <= 0 || value > 100)) throw new DomainException("Процент скидки должен быть от 1 до 100.");
        if (type == PromoType.FixedAmount && value <= 0) throw new DomainException("Сумма скидки должна быть больше нуля.");
        if (minOrderAmount < 0) throw new DomainException("Минимальная сумма не может быть отрицательной.");
        if (validFrom is not null && validTo is not null && validTo < validFrom) throw new DomainException("Дата окончания раньше даты начала.");
        if (usageLimit is <= 0) throw new DomainException("Лимит использований должен быть больше нуля.");
        if (perUserLimit is <= 0) throw new DomainException("Лимит на пользователя должен быть больше нуля.");
        if (maxDiscountAmount is <= 0) throw new DomainException("Потолок скидки должен быть больше нуля.");
        return new PromoCode
        {
            Code = code.Trim().ToUpperInvariant(),
            Type = type,
            Value = type == PromoType.FreeDelivery ? 0 : value,
            MinOrderAmount = minOrderAmount,
            ValidFrom = validFrom,
            ValidTo = validTo,
            UsageLimit = usageLimit,
            CreatedBy = createdBy,
            PerUserLimit = perUserLimit,
            MaxDiscountAmount = maxDiscountAmount,
            FirstOrderOnly = firstOrderOnly,
            CategoryIds = categoryIds?.Distinct().ToList() ?? [],
            ProductIds = productIds?.Distinct().ToList() ?? []
        };
    }

    /// <summary>Возвращает null, если промокод применим; иначе причину отказа. subtotal — сумма подходящих позиций.</summary>
    public string? CheckApplicable(decimal subtotal, DateTime utcNow)
    {
        if (!IsActive) return "Промокод отключён.";
        if (ValidFrom is not null && utcNow < ValidFrom) return "Промокод ещё не действует.";
        if (ValidTo is not null && utcNow > ValidTo) return "Срок действия промокода истёк.";
        if (UsageLimit is not null && UsedCount >= UsageLimit) return "Лимит использований промокода исчерпан.";
        if (HasProductScope && subtotal <= 0) return "Промокод не подходит к товарам в корзине.";
        if (subtotal < MinOrderAmount) return $"Минимальная сумма заказа для промокода — {MinOrderAmount:0.##} сомони.";
        return null;
    }

    public decimal CalculateDiscount(decimal subtotal)
    {
        var raw = Type switch
        {
            PromoType.Percent => Math.Round(subtotal * Value / 100m, 2),
            PromoType.FixedAmount => Math.Min(Value, subtotal),
            _ => 0m
        };
        return MaxDiscountAmount is { } cap ? Math.Min(raw, cap) : raw;
    }

    public bool Matches(Guid productId, IReadOnlyCollection<Guid> categoryChain) =>
        !HasProductScope || ProductIds.Contains(productId) || CategoryIds.Any(categoryChain.Contains);

    public void RegisterUse() => UsedCount++;
    public void ReleaseUse() { if (UsedCount > 0) UsedCount--; }
    public void Deactivate() => IsActive = false;
}

/// <summary>Одно использование промокода в заказе (для лимита на пользователя и отчётов).</summary>
public class PromoUsage
{
    public Guid PromoCodeId { get; set; }
    public Guid OrderId { get; set; }
    public Guid UserId { get; set; }
    public decimal Discount { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
