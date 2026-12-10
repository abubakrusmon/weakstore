using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Notifications;

namespace Shop.Application.Features.Notifications;

public sealed record FeedItemDto(Guid Id, string Kind, string Title, string Text, Guid? OrderId, DateTime CreatedAt, bool IsRead);
public sealed record FeedDto(int Unread, IReadOnlyList<FeedItemDto> Items);

/// <summary>Лента уведомлений покупателя или курьера (то же, что приходит push-ем).</summary>
public sealed record ListFeedQuery(bool UnreadOnly = false, int Limit = 50);

public sealed class ListFeedHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListFeedQuery, FeedDto>
{
    public async Task<Result<FeedDto>> Handle(ListFeedQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var mine = db.Outbox.AsNoTracking().Where(m => m.UserId == id && m.Channel == NotificationChannel.Push);
        var unread = await mine.CountAsync(m => m.ReadAt == null, ct);
        if (q.UnreadOnly) mine = mine.Where(m => m.ReadAt == null);
        var rows = await mine.OrderByDescending(m => m.CreatedAt).Take(Math.Clamp(q.Limit, 1, 200)).ToListAsync(ct);
        var numbers = await OrderNumbers.LoadAsync(db, rows.Select(r => r.OrderId), ct);
        return new FeedDto(unread, rows.Select(m => new FeedItemDto(m.Id, m.Kind,
            OrderNumbers.Apply(m.Title, m.OrderId, numbers), OrderNumbers.Apply(m.Body, m.OrderId, numbers),
            m.OrderId, m.CreatedAt, m.ReadAt != null)).ToList());
    }
}

public sealed record MarkFeedReadCommand(IReadOnlyList<Guid>? Ids);

public sealed class MarkFeedReadHandler(IAppDbContext db, ICurrentUser current) : IHandler<MarkFeedReadCommand, Unit>
{
    public async Task<Result<Unit>> Handle(MarkFeedReadCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var query = db.Outbox.Where(m => m.UserId == id && m.Channel == NotificationChannel.Push && m.ReadAt == null);
        if (c.Ids is { Count: > 0 }) query = query.Where(m => c.Ids.Contains(m.Id));
        foreach (var m in await query.ToListAsync(ct)) m.MarkRead();
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record NotificationSettingsDto(bool MarketingConsent);

public sealed record GetNotificationSettingsQuery;

public sealed class GetNotificationSettingsHandler(IAppDbContext db, ICurrentUser current) : IHandler<GetNotificationSettingsQuery, NotificationSettingsDto>
{
    public async Task<Result<NotificationSettingsDto>> Handle(GetNotificationSettingsQuery q, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == current.UserId, ct);
        return user is null ? Errors.Unauthorized() : new NotificationSettingsDto(user.MarketingConsent);
    }
}

public sealed record SetNotificationSettingsCommand(bool MarketingConsent);

public sealed class SetNotificationSettingsHandler(IAppDbContext db, ICurrentUser current) : IHandler<SetNotificationSettingsCommand, NotificationSettingsDto>
{
    public async Task<Result<NotificationSettingsDto>> Handle(SetNotificationSettingsCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == current.UserId, ct);
        if (user is null) return Errors.Unauthorized();
        user.SetMarketingConsent(c.MarketingConsent);
        await db.SaveChangesAsync(ct);
        return new NotificationSettingsDto(user.MarketingConsent);
    }
}
