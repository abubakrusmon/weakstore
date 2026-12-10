using Shop.Domain.Common;

namespace Shop.Domain.Marketing;

/// <summary>Избранный товар покупателя. Цена на момент добавления нужна, чтобы показать «цена снизилась».</summary>
public class Favorite
{
    public Guid UserId { get; set; }
    public Guid ProductId { get; set; }
    public decimal PriceWhenAdded { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>Акция: процентная скидка на цену товаров или целых категорий на период.</summary>
public class Promotion : Entity
{
    private Promotion() { }

    public string Name { get; private set; } = default!;
    public decimal Percent { get; private set; }
    public DateTime? StartsAt { get; private set; }
    public DateTime? EndsAt { get; private set; }
    public bool IsActive { get; private set; } = true;
    public Guid CreatedBy { get; private set; }
    public List<Guid> CategoryIds { get; private set; } = [];
    public List<Guid> ProductIds { get; private set; } = [];

    public static Promotion Create(string name, decimal percent, DateTime? startsAt, DateTime? endsAt,
        IEnumerable<Guid>? categoryIds, IEnumerable<Guid>? productIds, Guid createdBy)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название акции обязательно.");
        if (percent < 1 || percent > 90) throw new DomainException("Скидка по акции — от 1 до 90 %.");
        if (startsAt is not null && endsAt is not null && endsAt < startsAt) throw new DomainException("Дата окончания раньше даты начала.");
        var cats = categoryIds?.Distinct().ToList() ?? [];
        var prods = productIds?.Distinct().ToList() ?? [];
        if (cats.Count == 0 && prods.Count == 0) throw new DomainException("Выберите категории или товары для акции.");
        return new Promotion
        {
            Name = name.Trim(), Percent = percent, StartsAt = startsAt, EndsAt = endsAt,
            CategoryIds = cats, ProductIds = prods, CreatedBy = createdBy
        };
    }

    public bool IsRunning(DateTime utcNow) =>
        IsActive && (StartsAt is null || utcNow >= StartsAt) && (EndsAt is null || utcNow <= EndsAt);

    public bool Matches(Guid productId, IReadOnlyCollection<Guid> categoryChain) =>
        ProductIds.Contains(productId) || CategoryIds.Any(categoryChain.Contains);

    public decimal Apply(decimal price) => Math.Round(price * (100m - Percent) / 100m, 2);

    public void SetActive(bool active) => IsActive = active;

    public void Update(string name, decimal percent, DateTime? startsAt, DateTime? endsAt,
        IEnumerable<Guid>? categoryIds, IEnumerable<Guid>? productIds, bool isActive)
    {
        var checkedValues = Create(name, percent, startsAt, endsAt, categoryIds, productIds, CreatedBy);
        Name = checkedValues.Name;
        Percent = percent;
        StartsAt = startsAt;
        EndsAt = endsAt;
        CategoryIds = checkedValues.CategoryIds;
        ProductIds = checkedValues.ProductIds;
        IsActive = isActive;
    }
}

/// <summary>Настройки бонусной программы (одна запись на магазин).</summary>
public class BonusSettings : Entity
{
    public static readonly Guid SingletonId = new("00000000-0000-0000-0000-0000000000b0");

    private BonusSettings() { }

    public bool IsEnabled { get; private set; } = true;
    /// <summary>Сколько процентов от оплаченной суммы товаров начисляется баллами.</summary>
    public decimal AccrualPercent { get; private set; } = 5;
    /// <summary>Какую часть суммы заказа можно оплатить баллами (1 балл = 1 сомони).</summary>
    public decimal MaxSpendPercent { get; private set; } = 30;
    public int LifetimeDays { get; private set; } = 365;

    public static BonusSettings Default() => new() { Id = SingletonId };

    public void Update(bool enabled, decimal accrualPercent, decimal maxSpendPercent, int lifetimeDays)
    {
        if (accrualPercent < 0 || accrualPercent > 50) throw new DomainException("Начисление — от 0 до 50 %.");
        if (maxSpendPercent < 0 || maxSpendPercent > 100) throw new DomainException("Списание — от 0 до 100 %.");
        if (lifetimeDays < 1 || lifetimeDays > 3650) throw new DomainException("Срок жизни баллов — от 1 до 3650 дней.");
        IsEnabled = enabled; AccrualPercent = accrualPercent; MaxSpendPercent = maxSpendPercent; LifetimeDays = lifetimeDays;
    }
}

public enum BonusType
{
    Accrual = 0,
    Spend = 1,
    Refund = 2,
    Revoke = 3,
    Adjust = 4
}

/// <summary>Проводка по бонусному счёту. Начисления — «партии» со сроком жизни; списание идёт с ближайших к сгоранию.</summary>
public class BonusTransaction : Entity
{
    private BonusTransaction() { }

    public Guid UserId { get; private set; }
    public BonusType Type { get; private set; }
    /// <summary>Со знаком: начисление «+», списание «−».</summary>
    public int Amount { get; private set; }
    /// <summary>Сколько баллов из партии ещё не потрачено (только для положительных проводок).</summary>
    public int Remaining { get; set; }
    public DateTime? ExpiresAt { get; private set; }
    public Guid? OrderId { get; private set; }
    public string? Comment { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static BonusTransaction Credit(Guid userId, BonusType type, int amount, DateTime? expiresAt, Guid? orderId, string? comment)
    {
        if (amount <= 0) throw new DomainException("Сумма начисления должна быть больше нуля.");
        return new BonusTransaction { UserId = userId, Type = type, Amount = amount, Remaining = amount, ExpiresAt = expiresAt, OrderId = orderId, Comment = comment };
    }

    public static BonusTransaction Debit(Guid userId, BonusType type, int amount, Guid? orderId, string? comment)
    {
        if (amount <= 0) throw new DomainException("Сумма списания должна быть больше нуля.");
        return new BonusTransaction { UserId = userId, Type = type, Amount = -amount, Remaining = 0, OrderId = orderId, Comment = comment };
    }
}

public class Banner : Entity
{
    private Banner() { }

    public string Title { get; private set; } = default!;
    public string ImageUrl { get; private set; } = default!;
    public string? LinkUrl { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTime? StartsAt { get; private set; }
    public DateTime? EndsAt { get; private set; }

    public static Banner Create(string title, string imageUrl, string? linkUrl, int sortOrder, DateTime? startsAt, DateTime? endsAt)
    {
        var b = new Banner();
        b.Update(title, imageUrl, linkUrl, sortOrder, startsAt, endsAt, true);
        return b;
    }

    public void Update(string title, string imageUrl, string? linkUrl, int sortOrder, DateTime? startsAt, DateTime? endsAt, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new DomainException("Заголовок баннера обязателен.");
        if (string.IsNullOrWhiteSpace(imageUrl)) throw new DomainException("Картинка баннера обязательна.");
        if (startsAt is not null && endsAt is not null && endsAt < startsAt) throw new DomainException("Дата окончания раньше даты начала.");
        Title = title.Trim(); ImageUrl = imageUrl.Trim(); LinkUrl = string.IsNullOrWhiteSpace(linkUrl) ? null : linkUrl.Trim();
        SortOrder = sortOrder; StartsAt = startsAt; EndsAt = endsAt; IsActive = isActive;
    }

    public bool IsShown(DateTime utcNow) => IsActive && (StartsAt is null || utcNow >= StartsAt) && (EndsAt is null || utcNow <= EndsAt);
}

/// <summary>Подборка товаров на главной («Хиты», «Новинки», «Для геймеров»).</summary>
public class Collection : Entity
{
    private Collection() { }

    public string Title { get; private set; } = default!;
    public string Slug { get; private set; } = default!;
    public string? Description { get; private set; }
    public int SortOrder { get; private set; }
    public bool IsActive { get; private set; } = true;
    public List<Guid> ProductIds { get; private set; } = [];

    public static Collection Create(string title, string slug, string? description, int sortOrder, IEnumerable<Guid> productIds)
    {
        var c = new Collection();
        c.Update(title, slug, description, sortOrder, productIds, true);
        return c;
    }

    public void Update(string title, string slug, string? description, int sortOrder, IEnumerable<Guid> productIds, bool isActive)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new DomainException("Название подборки обязательно.");
        if (string.IsNullOrWhiteSpace(slug)) throw new DomainException("Slug подборки обязателен.");
        Title = title.Trim(); Slug = slug.Trim().ToLowerInvariant(); Description = description;
        SortOrder = sortOrder; ProductIds = productIds.Distinct().ToList(); IsActive = isActive;
    }
}
