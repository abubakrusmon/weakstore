using Shop.Domain.Common;

namespace Shop.Domain.Access;

/// <summary>Сессия пользователя (refresh-токен хранится только в виде хеша).</summary>
public class RefreshToken : Entity
{
    private RefreshToken() { }

    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = default!;
    public string? Device { get; private set; }
    public string? Ip { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; private set; }
    public DateTime? RevokedAt { get; private set; }
    /// <summary>Сессия прошла 2FA (нужно для входа в панели админа).</summary>
    public bool TwoFactorVerified { get; private set; }

    public bool IsActive(DateTime utcNow) => RevokedAt is null && ExpiresAt > utcNow;

    public static RefreshToken Create(Guid userId, string tokenHash, DateTime expiresAt, string? device, string? ip, bool twoFactorVerified = false) =>
        new() { UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAt, Device = device, Ip = ip, TwoFactorVerified = twoFactorVerified };

    public void Revoke() => RevokedAt ??= DateTime.UtcNow;
}
