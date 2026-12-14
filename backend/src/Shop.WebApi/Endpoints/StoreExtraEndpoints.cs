using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Notifications;
using Shop.Application.Features.Orders;
using Shop.Application.Features.Reviews;
using Shop.Infrastructure.Services;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Покупатель: отслеживание, отзывы, уведомления. Плюс раздача картинок товаров.</summary>
public static partial class StoreExtraEndpoints
{
    public sealed record ReviewBody(int Rating, string? Text);
    public sealed record RateBody(int Score, string? Comment);
    public sealed record ReadBody(IReadOnlyList<Guid>? Ids);
    public sealed record SettingsBody(bool MarketingConsent);
    public sealed record StoreInfoDto(string CompanyName, string Phone, string Email, string Currency,
        string City, string Address, string WorkingHours, double UtcOffsetHours);

    [System.Text.RegularExpressions.GeneratedRegex("^[0-9a-f]{32}\\.(jpg|png|webp)$")]
    private static partial System.Text.RegularExpressions.Regex ImageName();

    public static void MapStoreExtra(this WebApplication app)
    {
        var g = app.MapGroup("/api/store").WithTags("Store").RequireAuthorization(Policies.Authenticated);

        g.MapGet("/info", async (IAppDbContext db, CancellationToken ct) =>
        {
            var values = await db.Settings.AsNoTracking().Where(s => s.Key.StartsWith("store.")).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
            string Value(string key, string fallback = "") => values.GetValueOrDefault(key) is { Length: > 0 } v ? v : fallback;
            return Results.Ok(new StoreInfoDto(Value(SettingKeys.CompanyName, SettingKeys.DefaultCompanyName),
                Value(SettingKeys.ContactPhone), Value(SettingKeys.ContactEmail), Money.Currency,
                Value(SettingKeys.City, SettingKeys.DefaultCity), Value(SettingKeys.PickupAddress), Value(SettingKeys.WorkingHours),
                StoreTime.Offset.TotalHours));
        });

        g.MapGet("/products/{slug}/reviews", (string slug, int? page, int? pageSize, IHandler<ListProductReviewsQuery, ProductReviewsDto> h, CancellationToken ct) =>
            h.Run(new ListProductReviewsQuery(slug, page ?? 1, pageSize ?? 20), ct));

        var customer = g.MapGroup("").RequireAuthorization(Policies.Customer);
        customer.MapPost("/products/{slug}/reviews", (string slug, ReviewBody b, IHandler<CreateReviewCommand, MyReviewDto> h, CancellationToken ct) =>
            h.Run(new CreateReviewCommand(slug, b.Rating, b.Text), ct));
        customer.MapGet("/reviews/mine", (IHandler<ListMyReviewsQuery, IReadOnlyList<MyReviewDto>> h, CancellationToken ct) => h.Run(new ListMyReviewsQuery(), ct));
        customer.MapGet("/orders/{id:guid}/tracking", (Guid id, IHandler<GetTrackingQuery, TrackingDto> h, CancellationToken ct) => h.Run(new GetTrackingQuery(id), ct));
        customer.MapPost("/orders/{id:guid}/rate-delivery", (Guid id, RateBody b, IHandler<RateDeliveryCommand, Unit> h, CancellationToken ct) =>
            h.Run(new RateDeliveryCommand(id, b.Score, b.Comment), ct));
        customer.MapGet("/orders/{id:guid}/payment-status", (Guid id, IHandler<GetPaymentStatusQuery, PaymentStatusDto> h, CancellationToken ct) =>
            h.Run(new GetPaymentStatusQuery(id), ct));
        customer.MapGet("/notifications", (bool? unreadOnly, int? limit, IHandler<ListFeedQuery, FeedDto> h, CancellationToken ct) =>
            h.Run(new ListFeedQuery(unreadOnly ?? false, limit ?? 50), ct));
        customer.MapPost("/notifications/read", (ReadBody? b, IHandler<MarkFeedReadCommand, Unit> h, CancellationToken ct) =>
            h.Run(new MarkFeedReadCommand(b?.Ids), ct));
        customer.MapGet("/notification-settings", (IHandler<GetNotificationSettingsQuery, NotificationSettingsDto> h, CancellationToken ct) =>
            h.Run(new GetNotificationSettingsQuery(), ct));
        customer.MapPut("/notification-settings", (SettingsBody b, IHandler<SetNotificationSettingsCommand, NotificationSettingsDto> h, CancellationToken ct) =>
            h.Run(new SetNotificationSettingsCommand(b.MarketingConsent), ct));

        // Открытый ключ не секрет: фронту он нужен, чтобы подписаться. null — Web Push не настроен.
        app.MapGet("/api/push/public-key", (IWebPushKeys keys) => Results.Ok(new { publicKey = keys.PublicKey }))
            .AllowAnonymous().WithTags("Me");

        // ---- Web Push: подписка своего браузера (любой вошедший пользователь) ----
        var push = app.MapGroup("/api/me/push-subscriptions").WithTags("Me").RequireAuthorization(Policies.Authenticated);
        push.MapGet("/key", (IWebPushKeys keys) => Results.Ok(new { publicKey = keys.PublicKey }));
        push.MapPost("", (SubscribePushCommand c, IHandler<SubscribePushCommand, Unit> h, CancellationToken ct) => h.Run(c, ct));
        push.MapDelete("", ([FromBody] UnsubscribePushCommand c, IHandler<UnsubscribePushCommand, Unit> h, CancellationToken ct) => h.Run(c, ct));

        // Картинки открыты без токена: тег <img> не умеет его передавать, а имя файла — случайный Guid.
        app.MapGet("/api/media/products/{file}", (string file, IConfiguration config, IWebHostEnvironment env, HttpContext http) =>
        {
            if (!ImageName().IsMatch(file)) return Results.NotFound();
            var path = Path.Combine(LocalFileStorage.Folder(config, env.ContentRootPath), file);
            if (!File.Exists(path)) return Results.NotFound();
            var type = Path.GetExtension(file) switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
            http.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(path, type);
        }).AllowAnonymous().WithTags("Media");
    }
}
