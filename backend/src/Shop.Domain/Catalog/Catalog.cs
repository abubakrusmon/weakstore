using Shop.Domain.Common;

namespace Shop.Domain.Catalog;

public class Category : Entity
{
    private Category() { }

    public Guid? ParentId { get; private set; }
    public string Name { get; private set; } = default!;
    public string Slug { get; private set; } = default!;
    public int SortOrder { get; private set; }

    public static Category Create(string name, string slug, Guid? parentId = null, int sortOrder = 0)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название категории обязательно.");
        if (string.IsNullOrWhiteSpace(slug)) throw new DomainException("Slug категории обязателен.");
        return new Category { Name = name.Trim(), Slug = slug.Trim().ToLowerInvariant(), ParentId = parentId, SortOrder = sortOrder };
    }

    public void Update(string name, string slug, int sortOrder)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название категории обязательно.");
        if (string.IsNullOrWhiteSpace(slug)) throw new DomainException("Slug категории обязателен.");
        Name = name.Trim();
        Slug = slug.Trim().ToLowerInvariant();
        SortOrder = sortOrder;
    }

    /// <summary>Перенос под другого родителя. Проверку циклов делает вызывающий код (нужна вся иерархия).</summary>
    public void MoveTo(Guid? parentId)
    {
        if (parentId == Id) throw new DomainException("Категорию нельзя сделать родителем самой себя.");
        ParentId = parentId;
    }
}

public class Brand : Entity
{
    private Brand() { }
    public string Name { get; private set; } = default!;
    public static Brand Create(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название бренда обязательно.");
        return new() { Name = name.Trim() };
    }

    public void Rename(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название бренда обязательно.");
        Name = name.Trim();
    }
}

public enum ProductStatus
{
    Draft = 0,
    Published = 1,
    Hidden = 2
}

public class Product : Entity
{
    private Product() { }

    public Guid CategoryId { get; private set; }
    public Guid? BrandId { get; private set; }
    public string Name { get; private set; } = default!;
    public string Slug { get; private set; } = default!;
    public string? Description { get; private set; }
    public ProductStatus Status { get; private set; } = ProductStatus.Draft;
    public List<string> ImageUrls { get; private set; } = [];
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    /// <summary>Гарантия производителя/магазина, месяцев (0 — без гарантии).</summary>
    public int WarrantyMonths { get; private set; }
    /// <summary>Комплектация: «Смартфон», «Кабель USB-C», «Документация»…</summary>
    public List<string> PackageContents { get; private set; } = [];
    public List<ProductVariant> Variants { get; private set; } = [];

    public static Product Create(Guid categoryId, Guid? brandId, string name, string slug, string? description)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название товара обязательно.");
        if (string.IsNullOrWhiteSpace(slug)) throw new DomainException("Slug товара обязателен.");
        return new Product
        {
            CategoryId = categoryId,
            BrandId = brandId,
            Name = name.Trim(),
            Slug = slug.Trim().ToLowerInvariant(),
            Description = description
        };
    }

    public void Update(Guid categoryId, Guid? brandId, string name, string? description, IEnumerable<string> imageUrls)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название товара обязательно.");
        CategoryId = categoryId;
        BrandId = brandId;
        Name = name.Trim();
        Description = description;
        ImageUrls = imageUrls.ToList();
    }

    public void SetDetails(int warrantyMonths, IEnumerable<string> packageContents)
    {
        if (warrantyMonths is < 0 or > 120) throw new DomainException("Гарантия — от 0 до 120 месяцев.");
        WarrantyMonths = warrantyMonths;
        PackageContents = packageContents.Select(x => x.Trim()).Where(x => x.Length > 0).Distinct().ToList();
    }

    public ProductVariant AddVariant(string sku, string name, decimal price, decimal? oldPrice, int weightGrams = 0,
        IReadOnlyDictionary<string, string>? options = null)
    {
        if (Variants.Any(v => v.Sku == sku)) throw new DomainException($"Вариант с артикулом {sku} уже есть.");
        var v = ProductVariant.Create(Id, sku, name, price, oldPrice, weightGrams);
        if (options is not null) v.SetOptions(options);
        Variants.Add(v);
        return v;
    }

    public void ChangeSlug(string slug)
    {
        if (string.IsNullOrWhiteSpace(slug)) throw new DomainException("Slug товара обязателен.");
        Slug = slug.Trim().ToLowerInvariant();
    }

    public void SetStatus(ProductStatus status)
    {
        if (status == ProductStatus.Published && Variants.Count == 0)
            throw new DomainException("Нельзя опубликовать товар без вариантов.");
        Status = status;
    }
}

public class ProductVariant : Entity
{
    private ProductVariant() { }

    public Guid ProductId { get; private set; }
    public string Sku { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public decimal Price { get; private set; }
    public decimal? OldPrice { get; private set; }
    public int WeightGrams { get; private set; }
    public bool IsActive { get; private set; } = true;

    /// <summary>Опции варианта в виде JSON-словаря: {"Память":"128 ГБ","Цвет":"Чёрный"}. Каждый вариант — отдельный SKU со своим остатком.</summary>
    public string OptionsJson { get; private set; } = "{}";

    public IReadOnlyDictionary<string, string> Options =>
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(OptionsJson) ?? [];

    public void Update(string sku, string name, int weightGrams)
    {
        if (string.IsNullOrWhiteSpace(sku)) throw new DomainException("Артикул обязателен.");
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название варианта обязательно.");
        if (weightGrams < 0) throw new DomainException("Вес не может быть отрицательным.");
        Sku = sku.Trim();
        Name = name.Trim();
        WeightGrams = weightGrams;
    }

    public void SetOptions(IReadOnlyDictionary<string, string> options)
    {
        var clean = options
            .Where(o => !string.IsNullOrWhiteSpace(o.Key) && !string.IsNullOrWhiteSpace(o.Value))
            .ToDictionary(o => o.Key.Trim(), o => o.Value.Trim());
        OptionsJson = System.Text.Json.JsonSerializer.Serialize(clean);
    }

    internal static ProductVariant Create(Guid productId, string sku, string name, decimal price, decimal? oldPrice, int weightGrams)
    {
        if (string.IsNullOrWhiteSpace(sku)) throw new DomainException("Артикул обязателен.");
        if (price < 0) throw new DomainException("Цена не может быть отрицательной.");
        return new ProductVariant
        {
            ProductId = productId,
            Sku = sku.Trim(),
            Name = name.Trim(),
            Price = price,
            OldPrice = oldPrice,
            WeightGrams = weightGrams
        };
    }

    public void ChangePrice(decimal price, decimal? oldPrice)
    {
        if (price < 0) throw new DomainException("Цена не может быть отрицательной.");
        Price = price;
        OldPrice = oldPrice;
    }

    public void SetActive(bool active) => IsActive = active;
}

public class Warehouse : Entity
{
    private Warehouse() { }
    public string Name { get; private set; } = default!;
    public string? Address { get; private set; }
    public bool IsActive { get; private set; } = true;
    public static Warehouse Create(string name, string? address)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название склада обязательно.");
        return new Warehouse { Name = name.Trim(), Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim() };
    }

    public void Update(string name, string? address)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название склада обязательно.");
        Name = name.Trim();
        Address = string.IsNullOrWhiteSpace(address) ? null : address.Trim();
    }

    public void SetActive(bool active) => IsActive = active;
}

/// <summary>Остаток варианта товара на складе. Доступно = Quantity − Reserved.</summary>
public class Stock : Entity
{
    private Stock() { }

    public Guid VariantId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public int Quantity { get; private set; }
    public int Reserved { get; private set; }
    public int LowStockThreshold { get; private set; }

    public int Available => Quantity - Reserved;

    public static Stock Create(Guid variantId, Guid warehouseId, int quantity, int lowStockThreshold = 0)
    {
        if (quantity < 0) throw new DomainException("Количество не может быть отрицательным.");
        return new Stock { VariantId = variantId, WarehouseId = warehouseId, Quantity = quantity, LowStockThreshold = lowStockThreshold };
    }

    public void SetThreshold(int threshold)
    {
        if (threshold < 0) throw new DomainException("Порог не может быть отрицательным.");
        LowStockThreshold = threshold;
    }

    public bool IsLow => LowStockThreshold > 0 && Available <= LowStockThreshold;

    /// <summary>Инвентаризация: фактическое количество не может быть меньше резерва под заказы.</summary>
    public int SetActual(int actual)
    {
        if (actual < 0) throw new DomainException("Фактическое количество не может быть отрицательным.");
        if (actual < Reserved) throw new DomainException($"Фактическое количество меньше резерва под заказы ({Reserved}).");
        var delta = actual - Quantity;
        Quantity = actual;
        return delta;
    }

    public void Receive(int qty)
    {
        if (qty <= 0) throw new DomainException("Количество прихода должно быть больше нуля.");
        Quantity += qty;
    }

    public void Reserve(int qty)
    {
        if (qty <= 0) throw new DomainException("Количество должно быть больше нуля.");
        if (qty > Available) throw new DomainException("Недостаточно товара на складе.");
        Reserved += qty;
    }

    public void ReleaseReserve(int qty)
    {
        Reserved = Math.Max(0, Reserved - qty);
    }

    /// <summary>Ручное списание (брак, потеря): уменьшает остаток.</summary>
    public void WriteOff(int qty)
    {
        if (qty <= 0) throw new DomainException("Количество списания должно быть больше нуля.");
        if (qty > Available) throw new DomainException("Нельзя списать больше свободного остатка.");
        Quantity -= qty;
    }

    /// <summary>Товар физически покинул склад: списываем остаток и снимаем резерв.</summary>
    public void CommitReserved(int qty)
    {
        Reserved = Math.Max(0, Reserved - qty);
        Quantity = Math.Max(0, Quantity - qty);
    }

    /// <summary>Возврат товара на склад после недоставки.</summary>
    public void ReturnToStock(int qty) => Quantity += qty;
}
