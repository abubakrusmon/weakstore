using Shop.Domain.Common;

namespace Shop.Domain.Carts;

public class Cart : Entity
{
    private Cart() { }

    public Guid? UserId { get; private set; }
    public string? GuestToken { get; private set; }
    public string? PromoCode { get; private set; }
    /// <summary>Сколько бонусных баллов покупатель хочет списать (фактическая сумма ограничивается при расчёте).</summary>
    public int BonusToSpend { get; private set; }
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;
    /// <summary>Когда отправлено напоминание о брошенной корзине.</summary>
    public DateTime? ReminderSentAt { get; private set; }
    public List<CartItem> Items { get; private set; } = [];

    public static Cart ForUser(Guid userId) => new() { UserId = userId };
    public static Cart ForGuest(string token) => new() { GuestToken = token };

    public CartItem AddItem(Guid variantId, int quantity)
    {
        if (quantity <= 0) throw new DomainException("Количество должно быть больше нуля.");
        var item = Items.FirstOrDefault(i => i.VariantId == variantId);
        if (item is null)
        {
            item = new CartItem { CartId = Id, VariantId = variantId, Quantity = quantity };
            Items.Add(item);
        }
        else item.Quantity += quantity;
        Touch();
        return item;
    }

    public void SetQuantity(Guid variantId, int quantity)
    {
        var item = Items.FirstOrDefault(i => i.VariantId == variantId)
                   ?? throw new DomainException("Позиции нет в корзине.");
        if (quantity <= 0) Items.Remove(item);
        else item.Quantity = quantity;
        Touch();
    }

    public void SetSelected(Guid variantId, bool selected)
    {
        var item = Items.FirstOrDefault(i => i.VariantId == variantId)
                   ?? throw new DomainException("Позиции нет в корзине.");
        item.IsSelected = selected;
        Touch();
    }

    public void Remove(Guid variantId)
    {
        Items.RemoveAll(i => i.VariantId == variantId);
        Touch();
    }

    public void Clear() { Items.Clear(); PromoCode = null; BonusToSpend = 0; Touch(); }
    public void SetBonusToSpend(int amount) { if (amount < 0) throw new DomainException("Количество баллов не может быть отрицательным."); BonusToSpend = amount; Touch(); }
    public void ApplyPromo(string? code) { PromoCode = string.IsNullOrWhiteSpace(code) ? null : code.Trim().ToUpperInvariant(); Touch(); }

    public void MarkReminded(DateTime utcNow) => ReminderSentAt = utcNow;

    private void Touch() => UpdatedAt = DateTime.UtcNow;
}

public class CartItem
{
    public Guid CartId { get; set; }
    public Guid VariantId { get; set; }
    public int Quantity { get; set; }
    public bool IsSelected { get; set; } = true;
}
