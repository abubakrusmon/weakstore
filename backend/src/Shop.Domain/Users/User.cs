using Shop.Domain.Access;
using Shop.Domain.Common;

namespace Shop.Domain.Users;

public class User : Entity
{
    private User() { }

    public string? Phone { get; private set; }
    public string? Email { get; private set; }
    public string Name { get; private set; } = default!;
    public string PasswordHash { get; private set; } = default!;
    public UserType Type { get; private set; }
    public bool IsBlocked { get; private set; }
    public bool MustChangePassword { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; private set; }
    public DateTime? DeletedAt { get; private set; }

    public AdminRestriction? Restriction { get; set; }
    public List<UserRoleTemplate> RoleTemplates { get; private set; } = [];
    public List<UserPermissionOverride> PermissionOverrides { get; private set; } = [];

    public int FailedLoginCount { get; private set; }
    public DateTime? LockoutUntil { get; private set; }
    public bool PhoneConfirmed { get; private set; }
    /// <summary>Согласие на рекламные уведомления (брошенная корзина и т. п.).</summary>
    public bool MarketingConsent { get; private set; }
    public bool EmailConfirmed { get; private set; }

    /// <summary>Двухфакторная аутентификация (TOTP). Секрет хранится в зашифрованном виде.</summary>
    public bool TwoFactorEnabled { get; private set; }
    public string? TwoFactorSecret { get; private set; }
    public List<string> RecoveryCodeHashes { get; private set; } = [];

    public bool IsStaff => Type is UserType.Admin or UserType.SuperAdmin;
    public bool IsDeleted => DeletedAt is not null;

    public static User Create(UserType type, string name, string? email, string? phone, string passwordHash, Guid? createdBy = null, bool mustChangePassword = false)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Имя обязательно.");
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(phone))
            throw new DomainException("Нужно указать email или телефон.");

        return new User
        {
            Type = type,
            Name = name.Trim(),
            Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant(),
            Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            PasswordHash = passwordHash,
            CreatedBy = createdBy,
            MustChangePassword = mustChangePassword
        };
    }

    public void UpdateProfile(string name, string? email, string? phone)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Имя обязательно.");
        Name = name.Trim();
        SetEmail(email);
        Phone = string.IsNullOrWhiteSpace(phone) ? null : phone.Trim();
    }

    public void SetPassword(string passwordHash, bool mustChange = false)
    {
        PasswordHash = passwordHash;
        MustChangePassword = mustChange;
    }

    /// <summary>Покупатель, вошедший по SMS: пароля нет (hash "!" никогда не пройдёт проверку).</summary>
    public static User CreateByPhone(string phone)
    {
        var user = Create(UserType.Customer, "Покупатель", null, phone, "!");
        user.PhoneConfirmed = true;
        return user;
    }

    public bool HasPassword => PasswordHash != "!";

    public bool IsLockedOut(DateTime utcNow) => LockoutUntil is not null && LockoutUntil > utcNow;

    /// <summary>Учитывает неудачную попытку входа; после maxAttempts ошибок подряд блокирует вход на lockFor.</summary>
    public void RegisterFailedLogin(DateTime utcNow, int maxAttempts, TimeSpan lockFor)
    {
        FailedLoginCount++;
        if (FailedLoginCount >= maxAttempts)
        {
            LockoutUntil = utcNow.Add(lockFor);
            FailedLoginCount = 0;
        }
    }

    public void ResetLoginFailures()
    {
        FailedLoginCount = 0;
        LockoutUntil = null;
    }

    public void ConfirmPhone() => PhoneConfirmed = true;

    public void ConfirmEmail()
    {
        if (string.IsNullOrWhiteSpace(Email)) throw new DomainException("Нет email для подтверждения.");
        EmailConfirmed = true;
    }

    /// <summary>Смена адреса сбрасывает подтверждение: новый адрес нужно подтвердить заново.</summary>
    private void SetEmail(string? email)
    {
        var normalized = string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant();
        if (normalized != Email) EmailConfirmed = false;
        Email = normalized;
    }

    /// <summary>Шаг 1 включения 2FA: сохраняем секрет, но защита ещё не включена.</summary>
    public void BeginTwoFactorSetup(string protectedSecret)
    {
        if (TwoFactorEnabled) throw new DomainException("Двухфакторная аутентификация уже включена.");
        TwoFactorSecret = protectedSecret;
    }

    /// <summary>Шаг 2: код подтверждён — включаем 2FA и сохраняем хеши резервных кодов.</summary>
    public void EnableTwoFactor(IEnumerable<string> recoveryCodeHashes)
    {
        if (string.IsNullOrEmpty(TwoFactorSecret)) throw new DomainException("Сначала начните настройку 2FA.");
        TwoFactorEnabled = true;
        RecoveryCodeHashes = recoveryCodeHashes.ToList();
    }

    public void DisableTwoFactor()
    {
        TwoFactorEnabled = false;
        TwoFactorSecret = null;
        RecoveryCodeHashes = [];
    }

    /// <summary>Использует одноразовый резервный код. Возвращает false, если такого нет.</summary>
    public bool ConsumeRecoveryCode(string hash)
    {
        if (!RecoveryCodeHashes.Contains(hash)) return false;
        RecoveryCodeHashes = RecoveryCodeHashes.Where(h => h != hash).ToList();
        return true;
    }

    /// <summary>Удаление аккаунта по запросу пользователя (152-ФЗ): личные данные стираются, заказы остаются без привязки к данным.</summary>
    public void Anonymize()
    {
        Name = "Удалённый пользователь";
        Email = null;
        Phone = null;
        PasswordHash = "!";
        DisableTwoFactor();
        SoftDelete();
    }

    public void SetMarketingConsent(bool value) => MarketingConsent = value;

    public void Block() => IsBlocked = true;
    public void Unblock() => IsBlocked = false;
    public void SoftDelete() { DeletedAt = DateTime.UtcNow; IsBlocked = true; }
    public void RegisterLogin() => LastLoginAt = DateTime.UtcNow;

    public bool CanSignIn(DateTime utcNow) =>
        !IsBlocked && !IsDeleted && (Restriction is null || !Restriction.IsExpired(utcNow));

    public void ChangeEmailAndName(string name, string? email)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Имя обязательно.");
        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(Phone)) throw new DomainException("Нужно указать email или телефон.");
        Name = name.Trim();
        SetEmail(email);
    }
}
