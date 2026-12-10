using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Catalog;

namespace Shop.Application.Features.Basket;

public sealed record GetCartQuery(string? GuestToken);

public sealed class GetCartHandler(CartService carts) : IHandler<GetCartQuery, CartDto>
{
    public async Task<Result<CartDto>> Handle(GetCartQuery q, CancellationToken ct)
    {
        var cart = await carts.FindAsync(q.GuestToken, createIfMissing: false, ct);
        if (cart is null) return new CartDto(Guid.Empty, null, [], 0, null, 0, null, 0);
        return await carts.BuildDtoAsync(cart, ct);
    }
}

public sealed record AddToCartCommand(string? GuestToken, Guid VariantId, int Quantity);

public sealed class AddToCartHandler(CartService carts, IAppDbContext db) : IHandler<AddToCartCommand, CartDto>
{
    public Task<Result<CartDto>> Handle(AddToCartCommand c, CancellationToken ct) =>
        carts.MutateAsync(c.GuestToken, async cart =>
        {
            if (c.Quantity <= 0) return Errors.Validation("Количество должно быть больше нуля.");

            var variant = await db.ProductVariants.AsNoTracking().FirstOrDefaultAsync(v => v.Id == c.VariantId && v.IsActive, ct);
            if (variant is null) return Errors.NotFound("Товар не найден.");

            var published = await db.Products.AnyAsync(p => p.Id == variant.ProductId && p.Status == ProductStatus.Published, ct);
            if (!published) return Errors.NotFound("Товар не найден.");

            var availability = await carts.GetAvailabilityAsync([c.VariantId], ct);
            availability.TryGetValue(c.VariantId, out var available);
            var already = cart.Items.FirstOrDefault(i => i.VariantId == c.VariantId)?.Quantity ?? 0;
            if (already + c.Quantity > available)
                return Errors.Conflict(available <= 0 ? "Товара нет в наличии." : $"Доступно только {available} шт.", "not_enough_stock");

            cart.AddItem(c.VariantId, c.Quantity);
            return null;
        }, ct);
}

public sealed record SetCartItemQuantityCommand(string? GuestToken, Guid VariantId, int Quantity);

public sealed class SetCartItemQuantityHandler(CartService carts) : IHandler<SetCartItemQuantityCommand, CartDto>
{
    public Task<Result<CartDto>> Handle(SetCartItemQuantityCommand c, CancellationToken ct) =>
        carts.MutateAsync(c.GuestToken, async cart =>
        {
            if (cart.Items.All(i => i.VariantId != c.VariantId)) return Errors.NotFound("Позиции нет в корзине.");

            if (c.Quantity > 0)
            {
                var availability = await carts.GetAvailabilityAsync([c.VariantId], ct);
                availability.TryGetValue(c.VariantId, out var available);
                if (c.Quantity > available) return Errors.Conflict($"Доступно только {available} шт.", "not_enough_stock");
            }

            cart.SetQuantity(c.VariantId, c.Quantity);
            return null;
        }, ct);
}

public sealed record RemoveCartItemCommand(string? GuestToken, Guid VariantId);

public sealed class RemoveCartItemHandler(CartService carts) : IHandler<RemoveCartItemCommand, CartDto>
{
    public Task<Result<CartDto>> Handle(RemoveCartItemCommand c, CancellationToken ct) =>
        carts.MutateAsync(c.GuestToken, cart =>
        {
            cart.Remove(c.VariantId);
            return Task.FromResult<Error?>(null);
        }, ct);
}

public sealed record SelectCartItemCommand(string? GuestToken, Guid VariantId, bool Selected);

public sealed class SelectCartItemHandler(CartService carts) : IHandler<SelectCartItemCommand, CartDto>
{
    public Task<Result<CartDto>> Handle(SelectCartItemCommand c, CancellationToken ct) =>
        carts.MutateAsync(c.GuestToken, cart =>
        {
            if (cart.Items.All(i => i.VariantId != c.VariantId)) return Task.FromResult<Error?>(Errors.NotFound("Позиции нет в корзине."));
            cart.SetSelected(c.VariantId, c.Selected);
            return Task.FromResult<Error?>(null);
        }, ct);
}

/// <summary>Code = null или пусто — убрать промокод.</summary>
public sealed record ApplyPromoCommand(string? GuestToken, string? Code);

public sealed class ApplyPromoHandler(CartService carts) : IHandler<ApplyPromoCommand, CartDto>
{
    public Task<Result<CartDto>> Handle(ApplyPromoCommand c, CancellationToken ct) =>
        carts.MutateAsync(c.GuestToken, cart =>
        {
            cart.ApplyPromo(c.Code);
            return Task.FromResult<Error?>(null);
        }, ct);
}
