using Shop.Domain.Common;

namespace Shop.Domain.Orders;

/// <summary>Запомненный ключ идемпотентности оформления заказа: повтор с тем же ключом возвращает тот же заказ.</summary>
public class IdempotencyRecord : Entity
{
    private IdempotencyRecord() { }

    public Guid UserId { get; private set; }
    public string Key { get; private set; } = default!;
    /// <summary>Хеш параметров запроса: тот же ключ с другими данными — ошибка.</summary>
    public string RequestHash { get; private set; } = default!;
    public Guid OrderId { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static IdempotencyRecord Create(Guid userId, string key, string requestHash, Guid orderId) =>
        new() { UserId = userId, Key = key, RequestHash = requestHash, OrderId = orderId };
}
