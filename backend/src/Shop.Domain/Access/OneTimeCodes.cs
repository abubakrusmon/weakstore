using Shop.Domain.Common;

namespace Shop.Domain.Access;

/// <summary>Одноразовый код входа по SMS. Хранится только хеш.</summary>
public class OtpCode : Entity
{
    public const int MaxAttempts = 5;

    private OtpCode() { }

    public string Phone { get; private set; } = default!;
    public string CodeHash { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTime? UsedAt { get; private set; }
    public string? Ip { get; private set; }
    /// <summary>Для чего выдан код: «login» — вход по SMS, «order» — подтверждение телефона при дорогом заказе.</summary>
    public string Purpose { get; private set; } = LoginPurpose;

    public const string LoginPurpose = "login";
    public const string OrderPurpose = "order";

    public static OtpCode Create(string phone, string codeHash, DateTime expiresAt, string? ip, string purpose = LoginPurpose) =>
        new() { Phone = phone, CodeHash = codeHash, ExpiresAt = expiresAt, Ip = ip, Purpose = purpose };

    public bool IsActive(DateTime utcNow) => UsedAt is null && ExpiresAt > utcNow && Attempts < MaxAttempts;

    public void RegisterAttempt() => Attempts++;
    public void MarkUsed() => UsedAt ??= DateTime.UtcNow;
}

/// <summary>Одноразовый 6-значный код для сброса пароля. Хранится только хеш; число попыток ограничено.</summary>
public class PasswordResetToken : Entity
{
    public const int MaxAttempts = 5;

    private PasswordResetToken() { }

    public Guid UserId { get; private set; }
    public string TokenHash { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; private set; }
    public DateTime? UsedAt { get; private set; }
    public int Attempts { get; private set; }

    public static PasswordResetToken Create(Guid userId, string tokenHash, DateTime expiresAt) =>
        new() { UserId = userId, TokenHash = tokenHash, ExpiresAt = expiresAt };

    public bool IsActive(DateTime utcNow) => UsedAt is null && ExpiresAt > utcNow && Attempts < MaxAttempts;
    public void RegisterAttempt() => Attempts++;
    public void MarkUsed() => UsedAt ??= DateTime.UtcNow;
}

/// <summary>Код подтверждения email (6 цифр). Хранится только хеш; привязан к адресу, на который отправлен.</summary>
public class EmailCode : Entity
{
    public const int MaxAttempts = 5;

    private EmailCode() { }

    public Guid UserId { get; private set; }
    public string Email { get; private set; } = default!;
    public string CodeHash { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime ExpiresAt { get; private set; }
    public int Attempts { get; private set; }
    public DateTime? UsedAt { get; private set; }

    public static EmailCode Create(Guid userId, string email, string codeHash, DateTime expiresAt) =>
        new() { UserId = userId, Email = email, CodeHash = codeHash, ExpiresAt = expiresAt };

    public bool IsActive(DateTime utcNow) => UsedAt is null && ExpiresAt > utcNow && Attempts < MaxAttempts;

    public void RegisterAttempt() => Attempts++;
    public void MarkUsed() => UsedAt ??= DateTime.UtcNow;
}
