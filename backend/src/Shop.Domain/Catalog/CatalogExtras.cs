using Shop.Domain.Common;

namespace Shop.Domain.Catalog;

public enum AttributeType
{
    Text = 0,
    Number = 1,
    Choice = 2,
    Bool = 3
}

/// <summary>Характеристика, которую задаёт категория (для смартфонов — «Экран», «Память», для чехлов — «Материал»).</summary>
public class AttributeDefinition : Entity
{
    private AttributeDefinition() { }

    public Guid CategoryId { get; private set; }
    /// <summary>Машинное имя, уникально в пределах категории: ram, screen_size.</summary>
    public string Code { get; private set; } = default!;
    public string Name { get; private set; } = default!;
    public AttributeType Type { get; private set; }
    public string? Unit { get; private set; }
    public bool IsFilterable { get; private set; }
    public bool IsComparable { get; private set; } = true;
    public int SortOrder { get; private set; }
    /// <summary>Допустимые значения для типа Choice.</summary>
    public List<string> Options { get; private set; } = [];

    public static AttributeDefinition Create(Guid categoryId, string code, string name, AttributeType type, string? unit,
        bool isFilterable, bool isComparable, int sortOrder, IEnumerable<string>? options)
    {
        var def = new AttributeDefinition { CategoryId = categoryId };
        def.Update(code, name, type, unit, isFilterable, isComparable, sortOrder, options);
        return def;
    }

    public void Update(string code, string name, AttributeType type, string? unit, bool isFilterable, bool isComparable, int sortOrder, IEnumerable<string>? options)
    {
        code = code?.Trim().ToLowerInvariant() ?? "";
        if (code.Length == 0 || !code.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new DomainException("Код характеристики — латинские буквы, цифры и «_».");
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название характеристики обязательно.");

        var list = (options ?? []).Select(o => o.Trim()).Where(o => o.Length > 0).Distinct().ToList();
        if (type == AttributeType.Choice && list.Count == 0) throw new DomainException("Для списка значений укажите варианты.");

        Code = code;
        Name = name.Trim();
        Type = type;
        Unit = string.IsNullOrWhiteSpace(unit) ? null : unit.Trim();
        IsFilterable = isFilterable;
        IsComparable = isComparable;
        SortOrder = sortOrder;
        Options = type == AttributeType.Choice ? list : [];
    }

    /// <summary>Проверяет и приводит значение к каноническому виду, иначе бросает DomainException.</summary>
    public string NormalizeValue(string raw)
    {
        var v = (raw ?? "").Trim();
        if (v.Length == 0) throw new DomainException($"Пустое значение характеристики «{Name}».");
        switch (Type)
        {
            case AttributeType.Number:
                if (!decimal.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var n))
                    throw new DomainException($"«{Name}» должно быть числом.");
                return n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            case AttributeType.Bool:
                var lower = v.ToLowerInvariant();
                if (lower is "true" or "да" or "1") return "true";
                if (lower is "false" or "нет" or "0") return "false";
                throw new DomainException($"«{Name}» — «да» или «нет».");
            case AttributeType.Choice:
                var match = Options.FirstOrDefault(o => string.Equals(o, v, StringComparison.OrdinalIgnoreCase));
                return match ?? throw new DomainException($"«{v}» нет в списке значений «{Name}».");
            default:
                return v;
        }
    }
}

/// <summary>Значение характеристики у конкретного товара.</summary>
public class ProductAttributeValue
{
    private ProductAttributeValue() { }

    public Guid ProductId { get; private set; }
    public Guid AttributeId { get; private set; }
    public string Value { get; private set; } = default!;

    public static ProductAttributeValue Create(Guid productId, Guid attributeId, string value) =>
        new() { ProductId = productId, AttributeId = attributeId, Value = value };

    public void Set(string value) => Value = value;
}

/// <summary>Совместимость: аксессуар подходит к модели (чехол к смартфону, стекло, кабель).</summary>
public class ProductCompatibility
{
    private ProductCompatibility() { }

    public Guid AccessoryId { get; private set; }
    public Guid ModelId { get; private set; }

    public static ProductCompatibility Create(Guid accessoryId, Guid modelId)
    {
        if (accessoryId == modelId) throw new DomainException("Товар не может быть совместим сам с собой.");
        return new() { AccessoryId = accessoryId, ModelId = modelId };
    }
}
