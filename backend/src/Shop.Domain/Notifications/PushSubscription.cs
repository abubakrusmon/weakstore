using Shop.Domain.Common;

namespace Shop.Domain.Notifications;

/// <summary>Подписка браузера на Web Push.</summary>
public class PushSubscription : Entity
{
    private PushSubscription() { }

    public Guid UserId { get; private set; }
    public string Endpoint { get; private set; } = default!;
    public string P256dh { get; private set; } = default!;
    public string Auth { get; private set; } = default!;
    public string? UserAgent { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static PushSubscription Create(Guid userId, string endpoint, string p256dh, string auth, string? userAgent)
    {
        var s = new PushSubscription { Endpoint = endpoint };
        s.Bind(userId, p256dh, auth, userAgent);
        return s;
    }

    /// <summary>Тот же браузер, но вошёл другой пользователь или обновились ключи.</summary>
    public void Bind(Guid userId, string p256dh, string auth, string? userAgent)
    {
        UserId = userId;
        P256dh = p256dh;
        Auth = auth;
        UserAgent = userAgent;
    }
}
