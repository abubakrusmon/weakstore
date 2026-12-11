using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Orders;
using Shop.Domain.Reviews;

namespace Shop.Application.Features.Reviews;

public sealed record PublicReviewDto(Guid Id, string Author, int Rating, string? Text, DateTime CreatedAt, IReadOnlyList<string> PhotoUrls);
public sealed record ProductReviewsDto(decimal? Rating, int Count, bool CanReview, int Total, int Page, int PageSize, IReadOnlyList<PublicReviewDto> Items);

internal static class ReviewRules
{
    /// <summary>Заказ, по которому покупатель получил этот товар (без этого отзыв оставить нельзя).</summary>
    public static async Task<Guid?> DeliveredOrderAsync(IAppDbContext db, Guid userId, Guid productId, CancellationToken ct)
    {
        var variants = await db.ProductVariants.AsNoTracking().Where(v => v.ProductId == productId).Select(v => v.Id).ToListAsync(ct);
        return await db.Orders.AsNoTracking()
            .Where(o => o.UserId == userId && (o.Status == OrderStatus.Delivered || o.Status == OrderStatus.PartiallyDelivered)
                        && o.Items.Any(i => variants.Contains(i.VariantId) && i.DeliveredQuantity > 0))
            .Select(o => (Guid?)o.Id).FirstOrDefaultAsync(ct);
    }

    public static decimal? Average(IReadOnlyCollection<int> ratings) =>
        ratings.Count == 0 ? null : Math.Round((decimal)ratings.Sum() / ratings.Count, 1);

    /// <summary>«Али Рахимов» → «Али Р.»: фамилию целиком не публикуем.</summary>
    public static string Author(string? name)
    {
        var parts = (name ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch { 0 => "Покупатель", 1 => parts[0], _ => $"{parts[0]} {parts[1][0]}." };
    }
}

public sealed record ListProductReviewsQuery(string Slug, int Page = 1, int PageSize = 20);

public sealed class ListProductReviewsHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListProductReviewsQuery, ProductReviewsDto>
{
    public async Task<Result<ProductReviewsDto>> Handle(ListProductReviewsQuery q, CancellationToken ct)
    {
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == q.Slug && p.Status == ProductStatus.Published, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 50);

        var published = db.Reviews.AsNoTracking().Where(r => r.ProductId == product.Id && r.Status == ReviewStatus.Published);
        var ratings = await published.Select(r => r.Rating).ToListAsync(ct);
        var rows = await (from r in published
                          join u in db.Users.AsNoTracking() on r.UserId equals u.Id
                          orderby r.CreatedAt descending
                          select new { r, u.Name }).Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var canReview = current.UserId is { } id && current.Type == Domain.Access.UserType.Customer
            && !await db.Reviews.AnyAsync(r => r.ProductId == product.Id && r.UserId == id, ct)
            && await ReviewRules.DeliveredOrderAsync(db, id, product.Id, ct) is not null;

        return new ProductReviewsDto(ReviewRules.Average(ratings), ratings.Count, canReview, ratings.Count, page, size,
            rows.Select(x => new PublicReviewDto(x.r.Id, ReviewRules.Author(x.Name), x.r.Rating, x.r.Text, x.r.CreatedAt, x.r.PhotoUrls)).ToList());
    }
}

public sealed record MyReviewDto(Guid Id, Guid ProductId, string ProductName, string ProductSlug, int Rating, string? Text,
    ReviewStatus Status, string? RejectReason, DateTime CreatedAt, IReadOnlyList<string> PhotoUrls, string? ProductImageUrl)
{
    public static MyReviewDto From(Review r, Product p) => new(r.Id, r.ProductId, p.Name, p.Slug, r.Rating, r.Text, r.Status,
        r.RejectReason, r.CreatedAt, r.PhotoUrls, p.ImageUrls.FirstOrDefault());
}

public sealed record CreateReviewCommand(string Slug, int Rating, string? Text);

public sealed class CreateReviewHandler(IAppDbContext db, ICurrentUser current) : IHandler<CreateReviewCommand, MyReviewDto>
{
    public async Task<Result<MyReviewDto>> Handle(CreateReviewCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == c.Slug, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");
        if (await ReviewRules.DeliveredOrderAsync(db, id, product.Id, ct) is not { } orderId)
            return Errors.Forbidden("Отзыв можно оставить только после получения товара.", "not_purchased");
        if (await db.Reviews.AnyAsync(r => r.ProductId == product.Id && r.UserId == id, ct))
            return Errors.Conflict("Вы уже оставили отзыв об этом товаре.", "already_reviewed");

        Review review;
        try { review = Review.Create(product.Id, id, orderId, c.Rating, c.Text); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        db.Reviews.Add(review);
        await db.SaveChangesAsync(ct);
        return MyReviewDto.From(review, product);
    }
}

public sealed record ListMyReviewsQuery;

public sealed class ListMyReviewsHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListMyReviewsQuery, IReadOnlyList<MyReviewDto>>
{
    public async Task<Result<IReadOnlyList<MyReviewDto>>> Handle(ListMyReviewsQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var rows = await (from r in db.Reviews.AsNoTracking()
                          join p in db.Products.AsNoTracking() on r.ProductId equals p.Id
                          where r.UserId == id
                          orderby r.CreatedAt descending
                          select new { r, p }).ToListAsync(ct);
        return Result<IReadOnlyList<MyReviewDto>>.Success(rows.Select(x => MyReviewDto.From(x.r, x.p)).ToList());
    }
}

// ---------- Свой отзыв: правка и фото. Любое изменение возвращает отзыв на модерацию. ----------

internal static class OwnReview
{
    public static async Task<(Review? Review, Product? Product, Error? Error)> LoadAsync(IAppDbContext db, ICurrentUser current, Guid id, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return (null, null, Errors.Unauthorized());
        // Чужой отзыв неотличим от несуществующего.
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (review is null) return (null, null, Errors.NotFound("Отзыв не найден."));
        var product = await db.Products.AsNoTracking().FirstAsync(p => p.Id == review.ProductId, ct);
        return (review, product, null);
    }
}

public sealed record UpdateReviewCommand(Guid Id, int Rating, string? Text);

public sealed class UpdateReviewHandler(IAppDbContext db, ICurrentUser current) : IHandler<UpdateReviewCommand, MyReviewDto>
{
    public async Task<Result<MyReviewDto>> Handle(UpdateReviewCommand c, CancellationToken ct)
    {
        var (review, product, error) = await OwnReview.LoadAsync(db, current, c.Id, ct);
        if (review is null) return error!;
        try { review.Edit(c.Rating, c.Text); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        await db.SaveChangesAsync(ct);
        return MyReviewDto.From(review, product!);
    }
}

public sealed record DeleteReviewCommand(Guid Id);

public sealed class DeleteReviewHandler(IAppDbContext db, ICurrentUser current, IFileStorage files) : IHandler<DeleteReviewCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteReviewCommand c, CancellationToken ct)
    {
        var (review, _, error) = await OwnReview.LoadAsync(db, current, c.Id, ct);
        if (review is null) return error!;
        var photos = review.PhotoUrls.ToList();
        db.Reviews.Remove(review);
        await db.SaveChangesAsync(ct);
        foreach (var url in photos) files.DeleteProductImage(url);
        return Unit.Value;
    }
}

public sealed record AddReviewPhotoCommand(Guid Id, byte[] Content);

public sealed class AddReviewPhotoHandler(IAppDbContext db, ICurrentUser current, IFileStorage files) : IHandler<AddReviewPhotoCommand, MyReviewDto>
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public async Task<Result<MyReviewDto>> Handle(AddReviewPhotoCommand c, CancellationToken ct)
    {
        var (review, product, error) = await OwnReview.LoadAsync(db, current, c.Id, ct);
        if (review is null) return error!;
        if (c.Content.Length > MaxBytes) return Errors.Validation("Файл слишком большой (максимум 5 МБ).", "image_too_large");
        if (ImageFormat.Detect(c.Content) is not { } format) return Errors.Validation("Нужна картинка в формате JPEG, PNG или WebP.", "image_bad_format");
        if (review.PhotoUrls.Count >= Review.MaxPhotos) return Errors.Conflict($"К отзыву уже приложено {Review.MaxPhotos} фото.", "too_many_images");

        var url = await files.SaveProductImageAsync(c.Content, format.Extension, ct);
        review.AddPhoto(url);
        await db.SaveChangesAsync(ct);
        return MyReviewDto.From(review, product!);
    }
}

public sealed record DeleteReviewPhotoCommand(Guid Id, string? Url);

public sealed class DeleteReviewPhotoHandler(IAppDbContext db, ICurrentUser current, IFileStorage files) : IHandler<DeleteReviewPhotoCommand, MyReviewDto>
{
    public async Task<Result<MyReviewDto>> Handle(DeleteReviewPhotoCommand c, CancellationToken ct)
    {
        var (review, product, error) = await OwnReview.LoadAsync(db, current, c.Id, ct);
        if (review is null) return error!;
        if (c.Url is null || !review.PhotoUrls.Contains(c.Url)) return Errors.NotFound("Такого фото в отзыве нет.");
        review.RemovePhoto(c.Url);
        await db.SaveChangesAsync(ct);
        files.DeleteProductImage(c.Url);
        return MyReviewDto.From(review, product!);
    }
}

public sealed record RateDeliveryCommand(Guid OrderId, int Score, string? Comment);

/// <summary>Оценка доставки и курьера после получения заказа. Средняя оценка курьера пересчитывается.</summary>
public sealed class RateDeliveryHandler(IAppDbContext db, ICurrentUser current) : IHandler<RateDeliveryCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RateDeliveryCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == c.OrderId && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (order.CourierId is not { } courierId || order.Status is not (OrderStatus.Delivered or OrderStatus.PartiallyDelivered))
            return Errors.Conflict("Оценить можно только доставленный курьером заказ.", "not_delivered");
        if (await db.DeliveryRatings.AnyAsync(r => r.OrderId == order.Id, ct))
            return Errors.Conflict("Вы уже оценили эту доставку.", "already_rated");

        DeliveryRating rating;
        try { rating = DeliveryRating.Create(order.Id, id, courierId, c.Score, c.Comment); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        db.DeliveryRatings.Add(rating);

        var courier = await db.Couriers.FirstOrDefaultAsync(x => x.Id == courierId, ct);
        if (courier is not null)
        {
            var scores = await db.DeliveryRatings.AsNoTracking().Where(r => r.CourierId == courierId).Select(r => r.Score).ToListAsync(ct);
            scores.Add(rating.Score);
            courier.Rating = Math.Round((decimal)scores.Sum() / scores.Count, 2);
        }
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Модерация ----------

public sealed record AdminReviewDto(Guid Id, Guid ProductId, string ProductName, Guid UserId, string UserName, int Rating, string? Text,
    ReviewStatus Status, string? RejectReason, DateTime CreatedAt, IReadOnlyList<string> PhotoUrls);

/// <param name="Status">Имя статуса; пусто — все статусы.</param>
public sealed record AdminListReviewsQuery(string? Status, int Page = 1, int PageSize = 30);

public sealed class AdminListReviewsHandler(IAppDbContext db) : IHandler<AdminListReviewsQuery, PagedResult<AdminReviewDto>>
{
    public async Task<Result<PagedResult<AdminReviewDto>>> Handle(AdminListReviewsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var query = db.Reviews.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Status))
        {
            if (!Enum.TryParse<ReviewStatus>(q.Status, true, out var s) || !Enum.IsDefined(s))
                return Errors.Validation($"Статус отзыва: {string.Join(", ", Enum.GetNames<ReviewStatus>())} или пусто.", "bad_status");
            query = query.Where(r => r.Status == s);
        }
        var total = await query.CountAsync(ct);
        var rows = await (from r in query
                          join p in db.Products.AsNoTracking() on r.ProductId equals p.Id
                          join u in db.Users.AsNoTracking() on r.UserId equals u.Id
                          orderby r.CreatedAt descending
                          select new { r, Product = p.Name, User = u.Name }).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<AdminReviewDto>(rows.Select(x => new AdminReviewDto(x.r.Id, x.r.ProductId, x.Product, x.r.UserId, x.User,
            x.r.Rating, x.r.Text, x.r.Status, x.r.RejectReason, x.r.CreatedAt, x.r.PhotoUrls)).ToList(), total, page, size);
    }
}

public sealed record ModerateReviewCommand(Guid Id, bool Approve, string? Reason);

public sealed class ModerateReviewHandler(IAppDbContext db, ICurrentUser current, IAuditLogger audit) : IHandler<ModerateReviewCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ModerateReviewCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actor) return Errors.Unauthorized();
        var review = await db.Reviews.FirstOrDefaultAsync(r => r.Id == c.Id, ct);
        if (review is null) return Errors.NotFound("Отзыв не найден.");
        if (!c.Approve && string.IsNullOrWhiteSpace(c.Reason)) return Errors.Validation("Укажите причину отклонения.", "reason_required");
        if (c.Reason is { Length: > 500 }) return Errors.Validation("Слишком длинная причина.");

        review.Moderate(c.Approve, actor, c.Reason);
        audit.Log(c.Approve ? "reviews.publish" : "reviews.reject", "Review", review.Id.ToString(), after: new { c.Reason });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
