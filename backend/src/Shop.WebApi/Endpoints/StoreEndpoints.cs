using Microsoft.AspNetCore.Mvc;
using Shop.Application.Common;
using Shop.Application.Features.Auth;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Catalog;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Orders;
using Shop.Domain.Orders;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Панель пользователя: витрина, корзина, заказы.</summary>
public static class StoreEndpoints
{
    public sealed record AddItemBody(Guid VariantId, int Quantity);
    public sealed record QuantityBody(int Quantity);
    public sealed record SelectedBody(bool Selected);
    public sealed record PromoBody(string? Code);
    public sealed record NotifyBody(string Email);
    public sealed record BonusBody(int Amount);
    public sealed record ProductIdBody(Guid ProductId);
    public sealed record MergeFavoritesBody(IReadOnlyList<Guid> ProductIds);
    public sealed record CheckoutBody(
        DeliveryType DeliveryType, PaymentMethod PaymentMethod, string ContactName, string ContactPhone,
        string? AddressText, double? Lat, double? Lng, string? Comment, Guid? SlotId, Guid? ZoneId, Guid? AddressId, string? PhoneCode);

    private const string GuestHeader = "X-Guest-Token";
    private const string IdempotencyHeader = "Idempotency-Key";
    public sealed record PhoneBody(string Phone);

    public static void MapStore(this IEndpointRouteBuilder app)
    {
        // Магазин закрыт для гостей: без входа любой запрос витрины получает 401 с кодом auth_required.
        var g = app.MapGroup("/api/store").WithTags("Store").RequireAuthorization(Policies.Authenticated);

        // ---- Каталог (только для вошедших) ----
        g.MapGet("/categories", (IHandler<ListCategoriesQuery, IReadOnlyList<CategoryDto>> h, CancellationToken ct) => h.Run(new ListCategoriesQuery(), ct));
        g.MapGet("/products", ([AsParameters] ListProductsQuery q, IHandler<ListProductsQuery, PagedResult<ProductListItemDto>> h, CancellationToken ct) => h.Run(q, ct));
        g.MapGet("/products/{slug}", async (string slug, HttpContext http, IHandler<GetProductQuery, ProductDto> h,
            IHandler<RecordProductViewCommand, Unit> views, ILoggerFactory logs, CancellationToken ct) =>
        {
            var result = await h.Handle(new GetProductQuery(slug), ct);
            if (!result.IsSuccess) return Http.ToProblem(result.Error!);
            await ViewTracking.RecordAsync(http, views, result.Value!.Id, logs.CreateLogger("ViewTracking"), ct);
            return Results.Ok(result.Value);
        });

        g.MapGet("/categories/{slug}/filters", (string slug, IHandler<GetCategoryFiltersQuery, CategoryFiltersDto> h, CancellationToken ct) => h.Run(new GetCategoryFiltersQuery(slug), ct));
        g.MapGet("/compare", (string slugs, IHandler<CompareProductsQuery, CompareDto> h, CancellationToken ct) =>
                h.Run(new CompareProductsQuery(slugs), ct));
        g.MapGet("/products/{slug}/compatibility", (string slug, IHandler<GetCompatibilityQuery, CompatibilityDto> h, CancellationToken ct) => h.Run(new GetCompatibilityQuery(slug), ct));
        g.MapPost("/variants/{id:guid}/notify", (Guid id, NotifyBody b, IHandler<SubscribeBackInStockCommand, Unit> h, CancellationToken ct) =>
                h.Run(new SubscribeBackInStockCommand(id, b.Email), ct));
        g.MapGet("/brands", (IHandler<ListBrandsQuery, IReadOnlyList<BrandDto>> h, CancellationToken ct) => h.Run(new ListBrandsQuery(), ct));

        g.MapGet("/delivery/check", ([AsParameters] CheckDeliveryQuery q, IHandler<CheckDeliveryQuery, DeliveryCheckDto> h, CancellationToken ct) => h.Run(q, ct));
        g.MapGet("/delivery/slots", (Guid? zoneId, DateOnly? date, IHandler<ListFreeSlotsQuery, IReadOnlyList<SlotDto>> h, CancellationToken ct) =>
                h.Run(new ListFreeSlotsQuery(zoneId, date), ct));

        // ---- Корзина (только для вошедших; заголовок X-Guest-Token больше не даёт доступа гостю) ----
        var cart = g.MapGroup("/cart");
        cart.MapGet("/", ([FromHeader(Name = GuestHeader)] string? guest, IHandler<GetCartQuery, CartDto> h, CancellationToken ct) =>
            h.Run(new GetCartQuery(guest), ct));
        cart.MapPost("/items", ([FromHeader(Name = GuestHeader)] string? guest, AddItemBody b, IHandler<AddToCartCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new AddToCartCommand(guest, b.VariantId, b.Quantity), ct));
        cart.MapPatch("/items/{variantId:guid}", ([FromHeader(Name = GuestHeader)] string? guest, Guid variantId, QuantityBody b, IHandler<SetCartItemQuantityCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new SetCartItemQuantityCommand(guest, variantId, b.Quantity), ct));
        cart.MapDelete("/items/{variantId:guid}", ([FromHeader(Name = GuestHeader)] string? guest, Guid variantId, IHandler<RemoveCartItemCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new RemoveCartItemCommand(guest, variantId), ct));
        cart.MapPut("/items/{variantId:guid}/selected", ([FromHeader(Name = GuestHeader)] string? guest, Guid variantId, SelectedBody b, IHandler<SelectCartItemCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new SelectCartItemCommand(guest, variantId, b.Selected), ct));
        cart.MapPut("/promo", ([FromHeader(Name = GuestHeader)] string? guest, PromoBody b, IHandler<ApplyPromoCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new ApplyPromoCommand(guest, b.Code), ct));
        cart.MapDelete("/promo", ([FromHeader(Name = GuestHeader)] string? guest, IHandler<ApplyPromoCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new ApplyPromoCommand(guest, null), ct));

        cart.MapPut("/bonus", ([FromHeader(Name = GuestHeader)] string? guest, BonusBody b, IHandler<SetCartBonusCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new SetCartBonusCommand(guest, b.Amount), ct));
        cart.MapPost("/items/{variantId:guid}/to-favorites", (Guid variantId, IHandler<MoveCartItemToFavoritesCommand, CartDto> h, CancellationToken ct) =>
            h.Run(new MoveCartItemToFavoritesCommand(variantId), ct));

        // ---- Витрина: баннеры и подборки ----
        g.MapGet("/banners", (IHandler<ListStoreBannersQuery, IReadOnlyList<BannerDto>> h, CancellationToken ct) => h.Run(new ListStoreBannersQuery(), ct));
        g.MapGet("/collections", (IHandler<ListStoreCollectionsQuery, IReadOnlyList<StoreCollectionDto>> h, CancellationToken ct) => h.Run(new ListStoreCollectionsQuery(), ct));
        g.MapGet("/collections/{slug}", (string slug, IHandler<GetStoreCollectionQuery, StoreCollectionDto> h, CancellationToken ct) => h.Run(new GetStoreCollectionQuery(slug), ct));

        // ---- Избранное и бонусы (покупатель) ----
        var fav = g.MapGroup("/favorites").RequireAuthorization(Policies.Customer);
        fav.MapGet("/", (IHandler<ListFavoritesQuery, IReadOnlyList<FavoriteDto>> h, CancellationToken ct) => h.Run(new ListFavoritesQuery(), ct));
        fav.MapGet("/ids", (IHandler<ListFavoriteIdsQuery, IReadOnlyList<Guid>> h, CancellationToken ct) => h.Run(new ListFavoriteIdsQuery(), ct));
        fav.MapPost("/", (ProductIdBody b, IHandler<AddFavoriteCommand, Unit> h, CancellationToken ct) => h.Run(new AddFavoriteCommand(b.ProductId), ct));
        fav.MapPost("/merge", (MergeFavoritesBody b, IHandler<MergeFavoritesCommand, Unit> h, CancellationToken ct) => h.Run(new MergeFavoritesCommand(b.ProductIds), ct));
        fav.MapDelete("/{productId:guid}", (Guid productId, IHandler<RemoveFavoriteCommand, Unit> h, CancellationToken ct) => h.Run(new RemoveFavoriteCommand(productId), ct));

        g.MapGet("/bonuses", (IHandler<GetMyBonusesQuery, BonusAccountDto> h, CancellationToken ct) => h.Run(new GetMyBonusesQuery(), ct))
            .RequireAuthorization(Policies.Customer);

        // ---- Заказы (только покупатель) ----
        var orders = g.MapGroup("/orders").RequireAuthorization(Policies.Customer);
        orders.MapPost("/", ([FromHeader(Name = IdempotencyHeader)] string? key, CheckoutBody b, IHandler<CheckoutCommand, CheckoutResult> h, CancellationToken ct) =>
            h.Run(new CheckoutCommand(b.DeliveryType, b.PaymentMethod, b.ContactName, b.ContactPhone, b.AddressText, b.Lat, b.Lng, b.Comment,
                b.SlotId, b.ZoneId, b.AddressId, b.PhoneCode, key), ct));
        orders.MapPost("/phone-code", (PhoneBody b, IHandler<SendOrderPhoneCodeCommand, Shop.Application.Features.Auth.OtpSentDto> h, CancellationToken ct) =>
            h.Run(new SendOrderPhoneCodeCommand(b.Phone), ct)).RequireRateLimiting(RateLimits.Otp);
        orders.MapGet("/{id:guid}/receipt", (Guid id, IHandler<GetMyReceiptQuery, ReceiptDto> h, CancellationToken ct) => h.Run(new GetMyReceiptQuery(id), ct));
        orders.MapGet("/", ([AsParameters] ListMyOrdersQuery q, IHandler<ListMyOrdersQuery, PagedResult<OrderDto>> h, CancellationToken ct) => h.Run(q, ct));
        orders.MapGet("/{id:guid}", (Guid id, IHandler<GetMyOrderQuery, OrderDto> h, CancellationToken ct) => h.Run(new GetMyOrderQuery(id), ct));
        orders.MapPost("/{id:guid}/cancel", (Guid id, IHandler<CancelMyOrderCommand, OrderDto> h, CancellationToken ct) => h.Run(new CancelMyOrderCommand(id), ct));
        orders.MapPost("/{id:guid}/pay", (Guid id, IHandler<InitPaymentCommand, PaymentUrlDto> h, CancellationToken ct) => h.Run(new InitPaymentCommand(id), ct));
    }
}
