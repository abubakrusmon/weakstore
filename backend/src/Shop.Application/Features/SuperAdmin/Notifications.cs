using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;

namespace Shop.Application.Features.SuperAdmin;

public sealed record NotificationDto(Guid Id, string Kind, string Title, string Text, DateTime CreatedAt, bool IsRead);
public sealed record NotificationsDto(int Unread, IReadOnlyList<NotificationDto> Items);

public sealed record ListMyNotificationsQuery(bool UnreadOnly = false, int Limit = 50);

/// <summary>Уведомления текущего сотрудника (например, «вам изменили права»).</summary>
public sealed class ListMyNotificationsHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListMyNotificationsQuery, NotificationsDto>
{
    public async Task<Result<NotificationsDto>> Handle(ListMyNotificationsQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();

        var mine = db.AdminNotifications.AsNoTracking().Where(n => n.UserId == id);
        var unread = await mine.CountAsync(n => n.ReadAt == null, ct);
        if (q.UnreadOnly) mine = mine.Where(n => n.ReadAt == null);

        var rows = await mine.OrderByDescending(n => n.CreatedAt).Take(Math.Clamp(q.Limit, 1, 200)).ToListAsync(ct);
        return new NotificationsDto(unread, rows.Select(n => new NotificationDto(n.Id, n.Kind, n.Title, n.Text, n.CreatedAt, n.IsRead)).ToList());
    }
}

/// <summary>Ids = null или пусто — отметить все непрочитанные.</summary>
public sealed record MarkNotificationsReadCommand(IReadOnlyList<Guid>? Ids);

public sealed class MarkNotificationsReadHandler(IAppDbContext db, ICurrentUser current) : IHandler<MarkNotificationsReadCommand, Unit>
{
    public async Task<Result<Unit>> Handle(MarkNotificationsReadCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();

        var query = db.AdminNotifications.Where(n => n.UserId == id && n.ReadAt == null);
        if (c.Ids is { Count: > 0 }) query = query.Where(n => c.Ids.Contains(n.Id));
        foreach (var n in await query.ToListAsync(ct)) n.MarkRead();

        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
