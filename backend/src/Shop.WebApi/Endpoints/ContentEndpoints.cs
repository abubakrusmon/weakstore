using Shop.Application.Common;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Notifications;
using Shop.Application.Features.Reviews;
using Shop.Domain.Access;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Контент и маркетинг: страницы, шаблоны уведомлений, скидки, баннеры, подборки, свои отзывы.</summary>
public static class ContentEndpoints
{
    public sealed record PageBody(string Slug, string Title, string Body, bool IsPublished);
    public sealed record TemplateBody(string Title, string Body);
    public sealed record DiscountBody(string Name, decimal Percent, DateTime? StartsAt, DateTime? EndsAt,
        IReadOnlyList<Guid>? CategoryIds, IReadOnlyList<Guid>? ProductIds, bool? IsActive);
    public sealed record BannerBody(string Title, string ImageUrl, string? LinkUrl, int SortOrder, DateTime? StartsAt, DateTime? EndsAt, bool? IsActive);
    public sealed record CollectionBody(string Title, string Slug, string? Description, int SortOrder, IReadOnlyList<Guid>? ProductIds, bool? IsActive);
    public sealed record ReviewEditBody(int Rating, string? Text);

    public static void MapContent(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(Policies.Admin);

        // ---- Страницы ----
        admin.MapGet("/pages", (IHandler<ListPagesQuery, IReadOnlyList<PageListItemDto>> h, CancellationToken ct) => h.Run(new ListPagesQuery(), ct))
            .RequirePermission(Permissions.Content.ManagePages);
        admin.MapGet("/pages/{id:guid}", (Guid id, IHandler<GetPageQuery, PageDto> h, CancellationToken ct) => h.Run(new GetPageQuery(id), ct))
            .RequirePermission(Permissions.Content.ManagePages);
        admin.MapPost("/pages", (PageBody b, IHandler<SavePageCommand, PageDto> h, CancellationToken ct) =>
                h.Run(new SavePageCommand(null, b.Slug, b.Title, b.Body, b.IsPublished), ct))
            .RequirePermission(Permissions.Content.ManagePages);
        admin.MapPut("/pages/{id:guid}", (Guid id, PageBody b, IHandler<SavePageCommand, PageDto> h, CancellationToken ct) =>
                h.Run(new SavePageCommand(id, b.Slug, b.Title, b.Body, b.IsPublished), ct))
            .RequirePermission(Permissions.Content.ManagePages);
        admin.MapDelete("/pages/{id:guid}", (Guid id, IHandler<DeletePageCommand, Unit> h, CancellationToken ct) => h.Run(new DeletePageCommand(id), ct))
            .RequirePermission(Permissions.Content.ManagePages);

        // ---- Шаблоны уведомлений ----
        admin.MapGet("/notification-templates", (IHandler<ListNotificationTemplatesQuery, IReadOnlyList<NotificationTemplateDto>> h, CancellationToken ct) =>
                h.Run(new ListNotificationTemplatesQuery(), ct))
            .RequirePermission(Permissions.Content.ManageTemplates);
        admin.MapPut("/notification-templates/{key}/{channel}", (string key, string channel, TemplateBody b,
                    IHandler<SaveNotificationTemplateCommand, NotificationTemplateDto> h, CancellationToken ct) =>
                h.Run(new SaveNotificationTemplateCommand(key, channel, b.Title, b.Body), ct))
            .RequirePermission(Permissions.Content.ManageTemplates);
        admin.MapDelete("/notification-templates/{key}/{channel}", (string key, string channel,
                    IHandler<ResetNotificationTemplateCommand, Unit> h, CancellationToken ct) =>
                h.Run(new ResetNotificationTemplateCommand(key, channel), ct))
            .RequirePermission(Permissions.Content.ManageTemplates);

        // ---- Скидки на товары и категории ----
        admin.MapGet("/discounts", (IHandler<ListPromotionsQuery, IReadOnlyList<PromotionDto>> h, CancellationToken ct) => h.Run(new ListPromotionsQuery(), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);
        admin.MapGet("/discounts/{id:guid}", (Guid id, IHandler<GetPromotionQuery, PromotionDto> h, CancellationToken ct) => h.Run(new GetPromotionQuery(id), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);
        admin.MapPost("/discounts", (DiscountBody b, IHandler<CreatePromotionCommand, PromotionDto> h, CancellationToken ct) =>
                h.Run(new CreatePromotionCommand(b.Name, b.Percent, b.StartsAt, b.EndsAt, b.CategoryIds, b.ProductIds), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);
        admin.MapPut("/discounts/{id:guid}", (Guid id, DiscountBody b, IHandler<UpdatePromotionCommand, PromotionDto> h, CancellationToken ct) =>
                h.Run(new UpdatePromotionCommand(id, b.Name, b.Percent, b.StartsAt, b.EndsAt, b.CategoryIds, b.ProductIds, b.IsActive ?? true), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);
        admin.MapDelete("/discounts/{id:guid}", (Guid id, IHandler<DeletePromotionCommand, Unit> h, CancellationToken ct) => h.Run(new DeletePromotionCommand(id), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);

        // ---- Баннеры и подборки: изменение и удаление ----
        admin.MapPut("/banners/{id:guid}", (Guid id, BannerBody b, IHandler<SaveBannerCommand, BannerDto> h, CancellationToken ct) =>
                h.Run(new SaveBannerCommand(id, b.Title, b.ImageUrl, b.LinkUrl, b.SortOrder, b.StartsAt, b.EndsAt, b.IsActive ?? true), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        admin.MapDelete("/banners/{id:guid}", (Guid id, IHandler<DeleteBannerCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteBannerCommand(id), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        admin.MapPut("/collections/{id:guid}", (Guid id, CollectionBody b, IHandler<SaveCollectionCommand, CollectionDto> h, CancellationToken ct) =>
                h.Run(new SaveCollectionCommand(id, b.Title, b.Slug, b.Description, b.SortOrder, b.ProductIds, b.IsActive ?? true), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        admin.MapDelete("/collections/{id:guid}", (Guid id, IHandler<DeleteCollectionCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteCollectionCommand(id), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);

        // ---- Свои отзывы ----
        var reviews = app.MapGroup("/api/store/reviews").WithTags("Store").RequireAuthorization(Policies.Customer);
        reviews.MapPut("/{id:guid}", (Guid id, ReviewEditBody b, IHandler<UpdateReviewCommand, MyReviewDto> h, CancellationToken ct) =>
            h.Run(new UpdateReviewCommand(id, b.Rating, b.Text), ct));
        reviews.MapDelete("/{id:guid}", (Guid id, IHandler<DeleteReviewCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteReviewCommand(id), ct));
        reviews.MapPost("/{id:guid}/photos", async (Guid id, IFormFile file, IHandler<AddReviewPhotoCommand, MyReviewDto> h, CancellationToken ct) =>
            {
                if (file.Length > AddReviewPhotoHandler.MaxBytes)
                    return Http.ToProblem(Errors.Validation("Файл слишком большой (максимум 5 МБ).", "image_too_large"));
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                return await h.Run(new AddReviewPhotoCommand(id, buffer.ToArray()), ct);
            })
            .DisableAntiforgery();
        reviews.MapDelete("/{id:guid}/photos", (Guid id, string? url, IHandler<DeleteReviewPhotoCommand, MyReviewDto> h, CancellationToken ct) =>
            h.Run(new DeleteReviewPhotoCommand(id, url), ct));

        // ---- Страницы сайта открыты всем: «Политика конфиденциальности» нужна и до входа. ----
        var pages = app.MapGroup("/api/store/pages").WithTags("Store").AllowAnonymous();
        pages.MapGet("/", (IHandler<ListStorePagesQuery, IReadOnlyList<StorePageLinkDto>> h, CancellationToken ct) => h.Run(new ListStorePagesQuery(), ct));
        pages.MapGet("/{slug}", (string slug, IHandler<GetStorePageQuery, StorePageDto> h, CancellationToken ct) => h.Run(new GetStorePageQuery(slug), ct));
    }
}
