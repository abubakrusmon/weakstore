using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Carts;
using Shop.Application.Features.Marketing;
using Shop.Domain.Catalog;

namespace Shop.Application.Features.Basket;

public sealed record CartItemDto(
    Guid VariantId, Guid ProductId, string ProductName, string VariantName, string Sku, string? Image,
    decimal Price, decimal? OldPrice, int Quantity, bool IsSelected, int Available, decimal LineTotal, string? Warning,
    string? PromotionName = null, string? Slug = null);

public sealed record CartDto(
    Guid CartId, string? GuestToken, IReadOnlyList<CartItemDto> Items,
    decimal Subtotal, string? PromoCode, decimal Discount, string? PromoError, decimal Total,
    bool FreeDelivery = false, int BonusBalance = 0, int BonusApplied = 0, int BonusMax = 0, int BonusWillEarn = 0);

public sealed class CartService(IAppDbContext db, ICurrentUser current)
{
    private PricingService Pricing => new(db);
    private PromoService Promos => new(db);
    private BonusService Bonuses => new(db);

    /// <summary>Находит корзину текущего пользователя или гостя; при необходимости создаёт.</summary>
    public async Task<Cart?> FindAsync(string? guestToken, bool createIfMissing, CancellationToken ct)
    {
        if (current.UserId is { } userId)
        {
            var cart = await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.UserId == userId, ct);
            if (cart is null && createIfMissing)
            {
                cart = Cart.ForUser(userId);
                db.Carts.Add(cart);
            }
            return cart;
        }

        if (!string.IsNullOrWhiteSpace(guestToken))
        {
            var cart = await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.GuestToken == guestToken, ct);
            if (cart is not null) return cart;
        }

        if (!createIfMissing) return null;
        var created = Cart.ForGuest(Guid.NewGuid().ToString("N"));
        db.Carts.Add(created);
        return created;
    }

    /// <summary>При входе переносит позиции гостевой корзины в корзину пользователя.</summary>
    public async Task MergeGuestCartAsync(Guid userId, string? guestToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(guestToken)) return;

        var guest = await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.GuestToken == guestToken, ct);
        if (guest is null) return;

        var userCart = await db.Carts.Include(c => c.Items).FirstOrDefaultAsync(c => c.UserId == userId, ct);
        if (userCart is null)
        {
            userCart = Cart.ForUser(userId);
            db.Carts.Add(userCart);
        }

        foreach (var item in guest.Items) userCart.AddItem(item.VariantId, item.Quantity);
        db.Carts.Remove(guest);
        await db.SaveChangesAsync(ct);
    }

    public async Task<Dictionary<Guid, int>> GetAvailabilityAsync(IReadOnlyCollection<Guid> variantIds, CancellationToken ct)
    {
        var rows = await db.Stocks
            .Where(s => variantIds.Contains(s.VariantId))
            .GroupBy(s => s.VariantId)
            .Select(g => new { VariantId = g.Key, Available = g.Sum(s => s.Quantity - s.Reserved) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.VariantId, r => r.Available);
    }

    public async Task<CartDto> BuildDtoAsync(Cart cart, CancellationToken ct)
    {
        var ids = cart.Items.Select(i => i.VariantId).ToList();

        var variants = await db.ProductVariants.AsNoTracking().Where(v => ids.Contains(v.Id)).ToListAsync(ct);
        var productIds = variants.Select(v => v.ProductId).Distinct().ToList();
        var products = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).ToListAsync(ct);
        var availability = await GetAvailabilityAsync(ids, ct);
        var book = await Pricing.LoadAsync(ct);

        var items = new List<CartItemDto>();
        var lines = new List<PromoLine>();
        foreach (var item in cart.Items)
        {
            var variant = variants.FirstOrDefault(v => v.Id == item.VariantId);
            var product = variant is null ? null : products.FirstOrDefault(p => p.Id == variant.ProductId);
            if (variant is null || product is null) continue;

            availability.TryGetValue(item.VariantId, out var available);
            string? warning = null;
            if (product.Status != ProductStatus.Published || !variant.IsActive) warning = "Товар больше недоступен.";
            else if (available <= 0) warning = "Нет в наличии.";
            else if (item.Quantity > available) warning = $"Доступно только {available} шт.";

            var price = book.For(product, variant);
            var lineTotal = price.Price * item.Quantity;
            items.Add(new CartItemDto(
                variant.Id, product.Id, product.Name, variant.Name, variant.Sku, product.ImageUrls.FirstOrDefault(),
                price.Price, price.OldPrice, item.Quantity, item.IsSelected, available, lineTotal, warning, price.PromotionName, product.Slug));
            if (item.IsSelected && warning is null) lines.Add(new PromoLine(product.Id, product.CategoryId, lineTotal));
        }

        var subtotal = lines.Sum(l => l.LineTotal);
        decimal discount = 0;
        string? promoError = null;
        var freeDelivery = false;

        if (cart.PromoCode is not null)
        {
            var eval = await Promos.EvaluateAsync(cart.PromoCode, current.UserId, lines, await CategoryTree.LoadAsync(db, ct), ct);
            promoError = eval.Error;
            if (eval.Error is null) { discount = eval.Discount; freeDelivery = eval.FreeDelivery; }
        }

        // Бонусные баллы: только для вошедших покупателей.
        var settings = await Bonuses.GetSettingsAsync(ct);
        var balance = current.UserId is { } uid ? await Bonuses.GetBalanceAsync(uid, ct) : 0;
        var payable = subtotal - discount;
        var bonusMax = BonusService.MaxSpendable(settings, balance, int.MaxValue, payable);
        var bonusApplied = BonusService.MaxSpendable(settings, balance, cart.BonusToSpend, payable);
        var willEarn = BonusService.WillEarn(settings, payable - bonusApplied);

        var total = Math.Max(0, subtotal - discount - bonusApplied);
        return new CartDto(cart.Id, cart.GuestToken, items, subtotal, cart.PromoCode, discount, promoError, total,
            freeDelivery, balance, bonusApplied, bonusMax, willEarn);
    }

    /// <summary>Общий шаблон: найти/создать корзину → изменить → сохранить → вернуть актуальный DTO.</summary>
    public async Task<Result<CartDto>> MutateAsync(string? guestToken, Func<Cart, Task<Error?>> mutate, CancellationToken ct)
    {
        var cart = await FindAsync(guestToken, createIfMissing: true, ct);
        var error = await mutate(cart!);
        if (error is not null) return error;
        await db.SaveChangesAsync(ct);
        return await BuildDtoAsync(cart!, ct);
    }
}
