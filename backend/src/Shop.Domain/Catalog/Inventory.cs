using Shop.Domain.Common;

namespace Shop.Domain.Catalog;

public enum MovementType
{
    Receipt,
    WriteOff,
    Inventory,
    TransferOut,
    TransferIn,
    Sale,
    Adjustment
}

/// <summary>Запись журнала складских операций. Журнал только дополняется, записи не правятся.</summary>
public class StockMovement : Entity
{
    private StockMovement() { }

    public Guid VariantId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public MovementType Type { get; private set; }
    /// <summary>Изменение остатка: «+» приход, «−» расход.</summary>
    public int Delta { get; private set; }
    public int QuantityAfter { get; private set; }
    public string? Reason { get; private set; }
    public Guid? UserId { get; private set; }
    public Guid? OrderId { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static StockMovement Create(Guid variantId, Guid warehouseId, MovementType type, int delta, int quantityAfter,
        string? reason, Guid? userId, Guid? orderId = null) =>
        new()
        {
            VariantId = variantId, WarehouseId = warehouseId, Type = type, Delta = delta, QuantityAfter = quantityAfter,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(), UserId = userId, OrderId = orderId
        };
}

public enum SerialStatus
{
    InStock,
    Reserved,
    Sold,
    WrittenOff
}

/// <summary>Отдельная единица товара с уникальным номером (IMEI телефона или серийный номер).</summary>
public class SerialUnit : Entity
{
    private SerialUnit() { }

    public Guid VariantId { get; private set; }
    public Guid WarehouseId { get; private set; }
    public string Number { get; private set; } = default!;
    public SerialStatus Status { get; private set; } = SerialStatus.InStock;
    public Guid? OrderId { get; private set; }
    public Guid? OrderItemId { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    /// <summary>Приводит номер к единому виду: IMEI — только цифры, серийный номер — заглавные буквы, цифры и дефис.</summary>
    public static string Normalize(string? raw)
    {
        var s = (raw ?? "").Trim().ToUpperInvariant();
        var digits = new string(s.Where(char.IsDigit).ToArray());
        var looksLikeImei = s.All(ch => char.IsDigit(ch) || ch is ' ' or '-' or '/') && digits.Length == 15;
        return looksLikeImei ? digits : new string(s.Where(ch => char.IsLetterOrDigit(ch) || ch == '-').ToArray());
    }

    public static bool IsImei(string number) => number.Length == 15 && number.All(char.IsDigit);

    /// <summary>Контрольная сумма IMEI (алгоритм Луна).</summary>
    public static bool LuhnValid(string digits)
    {
        var sum = 0;
        for (var i = 0; i < digits.Length; i++)
        {
            var d = digits[digits.Length - 1 - i] - '0';
            if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
            sum += d;
        }
        return sum % 10 == 0;
    }

    public static string? Validate(string normalized)
    {
        if (IsImei(normalized)) return LuhnValid(normalized) ? null : $"IMEI {normalized} не прошёл проверку контрольной суммы.";
        if (normalized.Length is < 5 or > 32) return $"Серийный номер «{normalized}» должен быть от 5 до 32 символов (буквы, цифры, дефис).";
        return null;
    }

    public static SerialUnit Create(Guid variantId, Guid warehouseId, string number)
    {
        var n = Normalize(number);
        var error = Validate(n);
        if (error is not null) throw new DomainException(error);
        return new SerialUnit { VariantId = variantId, WarehouseId = warehouseId, Number = n };
    }

    public void Reserve(Guid orderId, Guid orderItemId)
    {
        if (Status != SerialStatus.InStock) throw new DomainException($"Номер {Number} уже занят или недоступен.");
        Status = SerialStatus.Reserved;
        OrderId = orderId;
        OrderItemId = orderItemId;
    }

    public void Release()
    {
        if (Status != SerialStatus.Reserved) return;
        Status = SerialStatus.InStock;
        OrderId = null;
        OrderItemId = null;
    }

    public void MarkSold()
    {
        if (Status != SerialStatus.Reserved) throw new DomainException($"Номер {Number} не закреплён за заказом.");
        Status = SerialStatus.Sold;
    }

    public void WriteOff()
    {
        if (Status != SerialStatus.InStock) throw new DomainException($"Номер {Number} нельзя списать: он не на складе свободным.");
        Status = SerialStatus.WrittenOff;
    }

    public void MoveTo(Guid warehouseId)
    {
        if (Status != SerialStatus.InStock) throw new DomainException($"Номер {Number} нельзя переместить: он не на складе свободным.");
        WarehouseId = warehouseId;
    }
}

/// <summary>Подписка «Сообщить о поступлении».</summary>
public class StockSubscription : Entity
{
    private StockSubscription() { }

    public Guid VariantId { get; private set; }
    public Guid? UserId { get; private set; }
    public string Email { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? NotifiedAt { get; private set; }

    public static StockSubscription Create(Guid variantId, string email, Guid? userId)
    {
        var e = (email ?? "").Trim().ToLowerInvariant();
        if (e.Length is < 5 or > 200 || !e.Contains('@') || e.StartsWith('@') || e.EndsWith('@'))
            throw new DomainException("Укажите корректный email.");
        return new StockSubscription { VariantId = variantId, Email = e, UserId = userId };
    }

    public void MarkNotified() => NotifiedAt = DateTime.UtcNow;
}
