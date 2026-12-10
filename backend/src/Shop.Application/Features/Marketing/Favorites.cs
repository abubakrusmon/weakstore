using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Domain.Catalog;
using Shop.Domain.Marketing;

namespace Shop.Application.Features.Marketing;

/// <summary>Короткая карточка товара: для избранного и подборок.</summary>
public sealed record ProductCardDto(
    Guid ProductId, string Slug, string Name, string? Image, decimal PriceFrom, decimal? OldPriceFrom, bool InStock, Guid? VariantId);

public static class ProductCards
{
    /// <summary>Карточки опубликованных товаров в том же порядке, что и productIds (недоступные пропускаются).</summary>
    public static async Task<List<ProductCardDto>> BuildAsync(IAppDbContext db, CartService carts, IReadOnlyList<Guid> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return [];
        var products = await db.Products.AsNoTracking().Include(p => p.Variants)
            .Where(p => productIds.Contains(p.Id) && p.Status == ProductStatus.Published).ToListAsync(ct);
        var availability = await carts.GetAvailabilityAsync(products.SelectMany(p => p.Variants).Select(v => v.Id).ToList(), ct);
        var book = await new PricingService(db).LoadAsync(ct);

        var byId = new Dictionary<Guid, ProductCardDto>();
        foreach (var p in products)
        {
            var priced = p.Variants.Where(v => v.IsActive).Select(v => (V: v, P: book.For(p, v)))
                .OrderBy(x => x.P.Price).ToList();
            if (priced.Count == 0) continue;
            var inStock = priced.Where(x => availability.GetValueOrDefault(x.V.Id) > 0).ToList();
            var pick = inStock.Count > 0 ? inStock[0] : priced[0];
            byId[p.Id] = new ProductCardDto(p.Id, p.Slug, p.Name, p.ImageUrls.FirstOrDefault(),
                priced[0].P.Price, priced[0].P.OldPrice, inStock.Count > 0, pick.V.Id);
        }
        return productIds.Where(byId.ContainsKey).Distinct().Select(id => byId[id]).ToList();
    }
}

public sealed record FavoriteDto(ProductCardDto Product, decimal PriceWhenAdded, bool PriceDropped, DateTime AddedAt);

public sealed record ListFavoritesQuery;

public sealed class ListFavoritesHandler(IAppDbContext db, ICurrentUser current, CartService carts)
    : IHandler<ListFavoritesQuery, IReadOnlyList<FavoriteDto>>
{
    public async Task<Result<IReadOnlyList<FavoriteDto>>> Handle(ListFavoritesQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();
        var favs = await db.Favorites.AsNoTracking().Where(f => f.UserId == uid).OrderByDescending(f => f.AddedAt).ToListAsync(ct);
        var cards = (await ProductCards.BuildAsync(db, carts, favs.Select(f => f.ProductId).ToList(), ct)).ToDictionary(c => c.ProductId);
        IReadOnlyList<FavoriteDto> list = favs.Where(f => cards.ContainsKey(f.ProductId))
            .Select(f => new FavoriteDto(cards[f.ProductId], f.PriceWhenAdded, cards[f.ProductId].PriceFrom < f.PriceWhenAdded, f.AddedAt))
            .ToList();
        return Result<IReadOnlyList<FavoriteDto>>.Success(list);
    }
}

public sealed record ListFavoriteIdsQuery;

public sealed class ListFavoriteIdsHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListFavoriteIdsQuery, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> Handle(ListFavoriteIdsQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();
        IReadOnlyList<Guid> ids = await db.Favorites.AsNoTracking().Where(f => f.UserId == uid).Select(f => f.ProductId).ToListAsync(ct);
        return Result<IReadOnlyList<Guid>>.Success(ids);
    }
}

internal static class FavoriteOps
{
    public const int MaxFavorites = 200;

    /// <summary>Добавляет в избранное недостающие товары; возвращает, сколько добавлено.</summary>
    public static async Task<Result<int>> EnsureAsync(IAppDbContext db, CartService carts, Guid userId, IReadOnlyList<Guid> productIds, CancellationToken ct)
    {
        var existing = await db.Favorites.Where(f => f.UserId == userId).Select(f => f.ProductId).ToListAsync(ct);
        var missing = productIds.Distinct().Where(id => !existing.Contains(id)).ToList();
        if (missing.Count == 0) return 0;
        if (existing.Count + missing.Count > MaxFavorites) return Errors.Conflict($"В избранном может быть не больше {MaxFavorites} товаров.", "favorites_limit");

        var cards = await ProductCards.BuildAsync(db, carts, missing, ct);
        foreach (var c in cards) db.Favorites.Add(new Favorite { UserId = userId, ProductId = c.ProductId, PriceWhenAdded = c.PriceFrom });
        return cards.Count;
    }
}

public sealed record AddFavoriteCommand(Guid ProductId);

public sealed class AddFavoriteHandler(IAppDbContext db, ICurrentUser current, CartService carts) : IHandler<AddFavoriteCommand, Unit>
{
    public async Task<Result<Unit>> Handle(AddFavoriteCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();
        var added = await FavoriteOps.EnsureAsync(db, carts, uid, [c.ProductId], ct);
        if (!added.IsSuccess) return added.Error!;
        if (added.Value == 0 && !await db.Favorites.AnyAsync(f => f.UserId == uid && f.ProductId == c.ProductId, ct))
            return Errors.NotFound("Товар не найден.");
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record RemoveFavoriteCommand(Guid ProductId);

public sealed class RemoveFavoriteHandler(IAppDbContext db, ICurrentUser current) : IHandler<RemoveFavoriteCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveFavoriteCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();
        var fav = await db.Favorites.FirstOrDefaultAsync(f => f.UserId == uid && f.ProductId == c.ProductId, ct);
        if (fav is not null) { db.Favorites.Remove(fav); await db.SaveChangesAsync(ct); }
        return Unit.Value;
    }
}

/// <summary>Гость хранит избранное у себя; после входа фронт отправляет список сюда.</summary>
public sealed record MergeFavoritesCommand(IReadOnlyList<Guid> ProductIds);

public sealed class MergeFavoritesHandler(IAppDbContext db, ICurrentUser current, CartService carts) : IHandler<MergeFavoritesCommand, Unit>
{
    public async Task<Result<Unit>> Handle(MergeFavoritesCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();
        if (c.ProductIds is null || c.ProductIds.Count == 0) return Unit.Value;
        var r = await FavoriteOps.EnsureAsync(db, carts, uid, c.ProductIds.Take(FavoriteOps.MaxFavorites).ToList(), ct);
        if (!r.IsSuccess) return r.Error!;
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

/// <summary>«Перенести в избранное» из корзины.</summary>
public sealed record MoveCartItemToFavoritesCommand(Guid VariantId);

public sealed class MoveCartItemToFavoritesHandler(IAppDbContext db, ICurrentUser current, CartService carts)
    : IHandler<MoveCartItemToFavoritesCommand, CartDto>
{
    public async Task<Result<CartDto>> Handle(MoveCartItemToFavoritesCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized("Войдите, чтобы пользоваться избранным.");
        var cart = await carts.FindAsync(null, createIfMissing: false, ct);
        if (cart is null || cart.Items.All(i => i.VariantId != c.VariantId)) return Errors.NotFound("Позиции нет в корзине.");

        var productId = await db.ProductVariants.AsNoTracking().Where(v => v.Id == c.VariantId).Select(v => v.ProductId).FirstOrDefaultAsync(ct);
        if (productId != Guid.Empty)
        {
            var r = await FavoriteOps.EnsureAsync(db, carts, uid, [productId], ct);
            if (!r.IsSuccess) return r.Error!;
        }
        cart.Remove(c.VariantId);
        await db.SaveChangesAsync(ct);
        return await carts.BuildDtoAsync(cart, ct);
    }
}

public sealed record SetCartBonusCommand(string? GuestToken, int Amount);

public sealed class SetCartBonusHandler(CartService carts, ICurrentUser current) : IHandler<SetCartBonusCommand, CartDto>
{
    public Task<Result<CartDto>> Handle(SetCartBonusCommand c, CancellationToken ct) =>
        carts.MutateAsync(c.GuestToken, cart =>
        {
            if (current.UserId is null) return Task.FromResult<Error?>(Errors.Unauthorized("Войдите, чтобы списать бонусные баллы."));
            cart.SetBonusToSpend(Math.Max(0, c.Amount));
            return Task.FromResult<Error?>(null);
        }, ct);
}
