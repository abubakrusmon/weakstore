using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Notifications;

namespace Shop.Application.Features.Notifications;

/// <summary>Открытый VAPID-ключ для браузера. null — Web Push не настроен, уведомления только пишутся в лог.</summary>
public interface IWebPushKeys
{
    string? PublicKey { get; }
}

/// <summary>Адреса служб доставки браузеров. Произвольные адреса не принимаются: сервер сам ходит по этой ссылке.</summary>
public static class PushEndpoints
{
    private static readonly string[] Hosts = ["fcm.googleapis.com", "android.googleapis.com"];
    private static readonly string[] Suffixes = [".push.services.mozilla.com", ".push.apple.com", ".notify.windows.com"];

    public static bool IsAllowed(string? endpoint) =>
        endpoint is { Length: <= 1000 } && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && (Hosts.Contains(uri.Host) || Suffixes.Any(s => uri.Host.EndsWith(s, StringComparison.Ordinal)));

    /// <summary>base64url ровно заданной длины.</summary>
    public static bool IsKey(string? value, int bytes)
    {
        if (value is null || value.Length > 200) return false;
        var text = value.TrimEnd('=').Replace('-', '+').Replace('_', '/');
        var buffer = new byte[200];
        return Convert.TryFromBase64String(text.PadRight((text.Length + 3) / 4 * 4, '='), buffer, out var written) && written == bytes;
    }
}

public sealed record PushKeys(string? P256dh, string? Auth);

/// <summary>Тело — то, что возвращает PushSubscription.toJSON() в браузере.</summary>
public sealed record SubscribePushCommand(string? Endpoint, PushKeys? Keys);

public sealed class SubscribePushHandler(IAppDbContext db, ICurrentUser current) : IHandler<SubscribePushCommand, Unit>
{
    public const int MaxPerUser = 10;

    public async Task<Result<Unit>> Handle(SubscribePushCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return Errors.Unauthorized();
        if (!PushEndpoints.IsAllowed(c.Endpoint) || !PushEndpoints.IsKey(c.Keys?.P256dh, 65) || !PushEndpoints.IsKey(c.Keys?.Auth, 16))
            return Errors.Validation("Некорректная подписка на уведомления.", "bad_subscription");

        var existing = await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == c.Endpoint, ct);
        if (existing is not null) existing.Bind(userId, c.Keys!.P256dh!, c.Keys.Auth!, current.UserAgent);
        else
        {
            var mine = await db.PushSubscriptions.Where(s => s.UserId == userId).OrderBy(s => s.CreatedAt).ToListAsync(ct);
            foreach (var old in mine.Take(Math.Max(0, mine.Count - MaxPerUser + 1))) db.PushSubscriptions.Remove(old);
            db.PushSubscriptions.Add(PushSubscription.Create(userId, c.Endpoint!, c.Keys!.P256dh!, c.Keys.Auth!, current.UserAgent));
        }
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record UnsubscribePushCommand(string? Endpoint);

public sealed class UnsubscribePushHandler(IAppDbContext db, ICurrentUser current) : IHandler<UnsubscribePushCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UnsubscribePushCommand c, CancellationToken ct)
    {
        // Чужую подписку так не удалить; повторное удаление — не ошибка.
        var mine = await db.PushSubscriptions.Where(s => s.UserId == current.UserId && s.Endpoint == c.Endpoint).ToListAsync(ct);
        if (mine.Count == 0) return Unit.Value;
        db.PushSubscriptions.RemoveRange(mine);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
