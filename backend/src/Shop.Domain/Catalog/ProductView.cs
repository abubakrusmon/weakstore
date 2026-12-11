using Shop.Domain.Common;

namespace Shop.Domain.Catalog;

/// <summary>
/// Счётчик просмотров товара в одной анонимной сессии за день. Ни пользователя, ни адреса, ни устройства здесь нет:
/// только хеш случайного идентификатора сессии.
/// </summary>
public class ProductView : Entity
{
    private ProductView() { }

    public Guid ProductId { get; private set; }
    public string SessionKey { get; private set; } = default!;
    public DateOnly Day { get; private set; }
    public int Views { get; private set; }

    public static ProductView Create(Guid productId, string sessionKey, DateOnly day) =>
        new() { ProductId = productId, SessionKey = sessionKey, Day = day, Views = 1 };

    public void Register() => Views++;
}
