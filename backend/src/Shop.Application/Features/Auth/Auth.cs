using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Domain.Access;
using Shop.Domain.Notifications;
using Shop.Domain.Users;

namespace Shop.Application.Features.Auth;

public sealed record UserDto(Guid Id, string Name, string? Email, string? Phone, UserType Type, bool MustChangePassword,
    bool TwoFactorEnabled = false, bool EmailConfirmed = false);

/// <summary>
/// Ответ на вход. Обычный случай: токены и пользователь.
/// RequiresTwoFactor: пароль верный, нужен код из приложения (ChallengeToken → /api/auth/2fa/verify).
/// TwoFactorSetupRequired: сотрудник вошёл, но 2FA не настроена — доступна только настройка 2FA.
/// </summary>
public sealed record AuthResponse(
    string? AccessToken, DateTime? AccessTokenExpiresAt, string? RefreshToken, UserDto? User,
    bool RequiresTwoFactor = false, string? ChallengeToken = null, bool TwoFactorSetupRequired = false,
    bool MustChangePassword = false);

internal static class AuthHelper
{
    public static UserDto ToDto(User u) => new(u.Id, u.Name, u.Email, u.Phone, u.Type, u.MustChangePassword, u.TwoFactorEnabled, u.EmailConfirmed);

    public static async Task<AuthResponse> IssueAsync(User user, IAppDbContext db, ITokenService tokens, ICurrentUser current,
        bool twoFactorVerified, CancellationToken ct, bool setupRequired = false)
    {
        if (user.IsStaff) await WarnAboutNewDeviceAsync(user, db, current, ct);
        var access = tokens.CreateAccessToken(user, twoFactorVerified);
        var refresh = tokens.GenerateRefreshToken();
        db.RefreshTokens.Add(RefreshToken.Create(
            user.Id, tokens.HashToken(refresh), DateTime.UtcNow.Add(tokens.RefreshLifetime), current.UserAgent, current.Ip, twoFactorVerified));
        await db.SaveChangesAsync(ct);
        return new AuthResponse(access.Token, access.ExpiresAt, refresh, ToDto(user), TwoFactorSetupRequired: setupRequired,
            MustChangePassword: user.IsStaff && user.MustChangePassword);
    }

    /// <summary>Вход сотрудника с устройства, с которого он раньше не входил: письмо и запись в журнале безопасности.</summary>
    private static async Task WarnAboutNewDeviceAsync(User user, IAppDbContext db, ICurrentUser current, CancellationToken ct)
    {
        var device = current.UserAgent;
        var hasSessions = await db.RefreshTokens.AnyAsync(t => t.UserId == user.Id, ct);
        if (!hasSessions || await db.RefreshTokens.AnyAsync(t => t.UserId == user.Id && t.Device == device, ct)) return;

        db.AuditLogs.Add(AuditLog.Create(user.Id, "auth.new_device", "User", user.Id.ToString(), null,
            System.Text.Json.JsonSerializer.Serialize(new { device }), current.Ip));
        db.Outbox.Add(Notifications.NotificationCatalog.Create(NotificationChannel.Email, "new_device", user.Id, null, null,
            ("address", current.Ip ?? "неизвестен")));
    }

    /// <summary>Проверки «можно ли этому пользователю войти сейчас» (блокировка, срок доступа, IP, часы).</summary>
    public static Error? CheckAccess(User user, ICurrentUser current, DateTime now)
    {
        if (user.IsLockedOut(now)) return Errors.Forbidden("Слишком много неудачных попыток. Попробуйте позже.", "locked_out");
        if (!user.CanSignIn(now)) return Errors.Forbidden("Аккаунт заблокирован или срок доступа истёк.", "account_disabled");
        if (user.IsStaff && user.Restriction is { } restriction)
        {
            if (!restriction.IsIpAllowed(current.Ip)) return Errors.Forbidden("Вход с этого IP-адреса запрещён.", "ip_not_allowed");
            if (!restriction.IsHourAllowed(now)) return Errors.Forbidden("Вход в это время запрещён.", "hour_not_allowed");
        }
        return null;
    }

    public static void RevokeAll(IEnumerable<RefreshToken> tokens)
    {
        foreach (var t in tokens) t.Revoke();
    }

    /// <summary>Резервные коды хешируются без учёта регистра и дефисов.</summary>
    public static string NormalizeRecoveryCode(string code) => code.Replace("-", "").Replace(" ", "").ToUpperInvariant();

    public static bool ConstantEquals(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}

// ---------- Регистрация покупателя ----------

public sealed record RegisterCommand(string Name, string? Email, string? Phone, string Password, string? GuestToken);

public sealed class RegisterHandler(IAppDbContext db, IPasswordHasher hasher, ITokenService tokens, ICurrentUser current, CartService carts)
    : IHandler<RegisterCommand, AuthResponse>
{
    public async Task<Result<AuthResponse>> Handle(RegisterCommand r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Name)) return Errors.Validation("Укажите имя.");
        if (string.IsNullOrWhiteSpace(r.Email) && string.IsNullOrWhiteSpace(r.Phone)) return Errors.Validation("Укажите email или телефон.");
        if (r.Password is null || r.Password.Length < 8) return Errors.Validation("Пароль должен быть не короче 8 символов.");

        var email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim().ToLowerInvariant();
        if (email is not null && !email.Contains('@')) return Errors.Validation("Некорректный email.");

        string? phone = null;
        if (!string.IsNullOrWhiteSpace(r.Phone))
        {
            phone = PhoneNormalizer.Normalize(r.Phone);
            if (phone is null) return Errors.Validation("Некорректный номер телефона.");
        }

        if (email is not null && await db.Users.AnyAsync(u => u.Email == email, ct)) return Errors.Conflict("Пользователь с таким email уже есть.");
        if (phone is not null && await db.Users.AnyAsync(u => u.Phone == phone, ct)) return Errors.Conflict("Пользователь с таким телефоном уже есть.");

        var user = User.Create(UserType.Customer, r.Name, email, phone, hasher.Hash(r.Password));
        user.RegisterLogin();
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);

        await carts.MergeGuestCartAsync(user.Id, r.GuestToken, ct);
        return await AuthHelper.IssueAsync(user, db, tokens, current, false, ct);
    }
}

// ---------- Вход по логину и паролю ----------

public sealed record LoginCommand(string Login, string Password, string? GuestToken);

public sealed class LoginHandler(
    IAppDbContext db, IPasswordHasher hasher, ITokenService tokens, ICurrentUser current, IAuditLogger audit,
    CartService carts, IOptions<AuthOptions> options) : IHandler<LoginCommand, AuthResponse>
{
    private static readonly Error BadCredentials = Errors.Unauthorized("Неверный логин или пароль.", "bad_credentials");
    private static string? _dummyHash;

    public async Task<Result<AuthResponse>> Handle(LoginCommand r, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(r.Login) || string.IsNullOrEmpty(r.Password)) return BadCredentials;

        var login = r.Login.Trim();
        var email = login.ToLowerInvariant();
        var phone = PhoneNormalizer.Normalize(login);

        var user = await db.Users
            .Include(u => u.Restriction)
            .FirstOrDefaultAsync(u => u.DeletedAt == null && (u.Email == email || (phone != null && u.Phone == phone)), ct);

        var now = DateTime.UtcNow;
        if (user is null)
        {
            // Выравниваем время ответа, чтобы нельзя было определить, существует ли такой пользователь.
            _dummyHash ??= hasher.Hash("dummy-password-for-timing");
            hasher.Verify(r.Password, _dummyHash);
            return BadCredentials;
        }

        if (user.IsLockedOut(now)) return Errors.Forbidden("Слишком много неудачных попыток. Попробуйте позже.", "locked_out");

        if (!hasher.Verify(r.Password, user.PasswordHash))
        {
            user.RegisterFailedLogin(now, o.MaxFailedLogins, TimeSpan.FromMinutes(o.LockoutMinutes));
            if (user.IsStaff) audit.Log("auth.login_failed", "User", user.Id.ToString(), userId: user.Id);
            await db.SaveChangesAsync(ct);
            return BadCredentials;
        }

        var denied = AuthHelper.CheckAccess(user, current, now);
        if (denied is not null) return denied;

        if (user.IsStaff && user.TwoFactorEnabled)
        {
            // Пароль верный — теперь нужен код 2FA. Счётчик ошибок не сбрасываем до ввода кода.
            return new AuthResponse(null, null, null, null, RequiresTwoFactor: true, ChallengeToken: tokens.CreateChallengeToken(user.Id));
        }

        user.ResetLoginFailures();
        user.RegisterLogin();
        if (user.IsStaff) audit.Log("auth.login", "User", user.Id.ToString(), userId: user.Id);

        var setupRequired = user.IsStaff && o.RequireTwoFactorForStaff;
        var response = await AuthHelper.IssueAsync(user, db, tokens, current, false, ct, setupRequired);
        if (user.Type == UserType.Customer) await carts.MergeGuestCartAsync(user.Id, r.GuestToken, ct);
        return response;
    }
}

// ---------- Вход по SMS-коду ----------

public sealed record SendOtpCommand(string Phone);
public sealed record OtpSentDto(int ResendAfterSeconds, int ExpiresInSeconds);

public sealed class SendOtpHandler(IAppDbContext db, ITokenService tokens, ISmsSender sms, ICurrentUser current, IOptions<AuthOptions> options)
    : IHandler<SendOtpCommand, OtpSentDto>
{
    public async Task<Result<OtpSentDto>> Handle(SendOtpCommand r, CancellationToken ct)
    {
        var o = options.Value;
        var phone = PhoneNormalizer.Normalize(r.Phone);
        if (phone is null) return Errors.Validation("Некорректный номер телефона.");

        var result = new OtpSentDto(o.OtpResendSeconds, o.OtpTtlMinutes * 60);
        var now = DateTime.UtcNow;

        var recent = await db.OtpCodes.Where(c => c.Phone == phone && c.Purpose == OtpCode.LoginPurpose && c.CreatedAt > now.AddHours(-1))
            .OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        if (recent.Count >= o.OtpMaxPerHour)
            return Errors.Conflict("Слишком много запросов кода. Попробуйте через час.", "otp_rate_limited");
        if (recent.Count > 0 && recent[0].CreatedAt > now.AddSeconds(-o.OtpResendSeconds))
            return Errors.Conflict("Код уже отправлен. Подождите перед повторной отправкой.", "otp_cooldown");

        // Для сотрудников и заблокированных вход по SMS закрыт. Ответ одинаков, чтобы не раскрывать, кто зарегистрирован.
        var existing = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.DeletedAt == null && u.Phone == phone, ct);
        if (existing is not null && (existing.Type != UserType.Customer || existing.IsBlocked)) return result;

        foreach (var c in recent.Where(c => c.IsActive(now))) c.MarkUsed();

        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        db.OtpCodes.Add(OtpCode.Create(phone, tokens.HashToken($"{phone}:{code}"), now.AddMinutes(o.OtpTtlMinutes), current.Ip));
        await db.SaveChangesAsync(ct);

        await sms.SendAsync(phone, $"{o.Issuer}: ваш код {code}. Никому его не сообщайте.", ct);
        return result;
    }
}

public sealed record VerifyOtpCommand(string Phone, string Code, string? GuestToken);

public sealed class VerifyOtpHandler(IAppDbContext db, ITokenService tokens, ICurrentUser current, CartService carts)
    : IHandler<VerifyOtpCommand, AuthResponse>
{
    private static readonly Error Invalid = Errors.Unauthorized("Неверный или просроченный код.", "otp_invalid");

    public async Task<Result<AuthResponse>> Handle(VerifyOtpCommand r, CancellationToken ct)
    {
        var phone = PhoneNormalizer.Normalize(r.Phone);
        if (phone is null) return Errors.Validation("Некорректный номер телефона.");
        if (string.IsNullOrWhiteSpace(r.Code)) return Invalid;

        var now = DateTime.UtcNow;
        var otp = await db.OtpCodes.Where(c => c.Phone == phone && c.Purpose == OtpCode.LoginPurpose && c.UsedAt == null)
            .OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync(ct);
        if (otp is null || !otp.IsActive(now)) return Invalid;

        otp.RegisterAttempt();
        var expected = tokens.HashToken($"{phone}:{r.Code.Trim()}");
        if (!AuthHelper.ConstantEquals(expected, otp.CodeHash))
        {
            await db.SaveChangesAsync(ct);
            return Invalid;
        }
        otp.MarkUsed();

        var user = await db.Users.Include(u => u.Restriction).FirstOrDefaultAsync(u => u.DeletedAt == null && u.Phone == phone, ct);
        if (user is null)
        {
            user = User.CreateByPhone(phone);
            db.Users.Add(user);
        }
        else if (user.Type != UserType.Customer)
        {
            await db.SaveChangesAsync(ct);
            return Errors.Forbidden("Для этой учётной записи вход по SMS недоступен.", "otp_not_allowed");
        }

        var denied = AuthHelper.CheckAccess(user, current, now);
        if (denied is not null)
        {
            await db.SaveChangesAsync(ct);
            return denied;
        }

        user.ConfirmPhone();
        user.ResetLoginFailures();
        user.RegisterLogin();
        await db.SaveChangesAsync(ct);

        await carts.MergeGuestCartAsync(user.Id, r.GuestToken, ct);
        return await AuthHelper.IssueAsync(user, db, tokens, current, false, ct);
    }
}

// ---------- Двухфакторная аутентификация (сотрудники) ----------

public sealed record VerifyTwoFactorCommand(string ChallengeToken, string Code);

public sealed class VerifyTwoFactorHandler(
    IAppDbContext db, ITokenService tokens, ITotpService totp, ISecretProtector protector, ICurrentUser current,
    IAuditLogger audit, IOptions<AuthOptions> options) : IHandler<VerifyTwoFactorCommand, AuthResponse>
{
    private static readonly Error Invalid = Errors.Unauthorized("Неверный код.", "tfa_invalid");

    public async Task<Result<AuthResponse>> Handle(VerifyTwoFactorCommand r, CancellationToken ct)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(r.ChallengeToken) || string.IsNullOrWhiteSpace(r.Code))
            return Errors.Unauthorized("Сессия входа истекла. Войдите заново.", "challenge_invalid");
        if (tokens.ReadChallengeToken(r.ChallengeToken) is not { } userId)
            return Errors.Unauthorized("Сессия входа истекла. Войдите заново.", "challenge_invalid");

        var user = await db.Users.Include(u => u.Restriction).FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, ct);
        if (user is null || !user.TwoFactorEnabled || user.TwoFactorSecret is null)
            return Errors.Unauthorized("Сессия входа истекла. Войдите заново.", "challenge_invalid");

        var now = DateTime.UtcNow;
        var denied = AuthHelper.CheckAccess(user, current, now);
        if (denied is not null) return denied;

        var code = r.Code.Trim();
        var digits = code.Replace(" ", "");
        var ok = false;
        if (digits.Length == 6 && digits.All(char.IsDigit))
            ok = totp.Verify(protector.Unprotect(user.TwoFactorSecret), digits, now);
        else
            ok = user.ConsumeRecoveryCode(tokens.HashToken(AuthHelper.NormalizeRecoveryCode(code)));

        if (!ok)
        {
            user.RegisterFailedLogin(now, o.MaxFailedLogins, TimeSpan.FromMinutes(o.LockoutMinutes));
            audit.Log("auth.2fa_failed", "User", user.Id.ToString(), userId: user.Id);
            await db.SaveChangesAsync(ct);
            return Invalid;
        }

        user.ResetLoginFailures();
        user.RegisterLogin();
        audit.Log("auth.login", "User", user.Id.ToString(), userId: user.Id);
        return await AuthHelper.IssueAsync(user, db, tokens, current, true, ct);
    }
}

public sealed record BeginTwoFactorSetupCommand;
public sealed record TwoFactorSetupDto(string Secret, string OtpAuthUri);

public sealed class BeginTwoFactorSetupHandler(IAppDbContext db, ICurrentUser current, ITotpService totp, ISecretProtector protector, IOptions<AuthOptions> options)
    : IHandler<BeginTwoFactorSetupCommand, TwoFactorSetupDto>
{
    public async Task<Result<TwoFactorSetupDto>> Handle(BeginTwoFactorSetupCommand r, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Errors.Unauthorized();
        if (!user.IsStaff) return Errors.Forbidden("Двухфакторная защита настраивается для сотрудников.");
        if (user.TwoFactorEnabled) return Errors.Conflict("Двухфакторная аутентификация уже включена.", "tfa_already_enabled");

        var secret = totp.GenerateSecret();
        user.BeginTwoFactorSetup(protector.Protect(secret));
        await db.SaveChangesAsync(ct);

        var account = user.Email ?? user.Phone ?? user.Name;
        return new TwoFactorSetupDto(secret, totp.BuildUri(options.Value.Issuer, account, secret));
    }
}

public sealed record EnableTwoFactorCommand(string Code);
public sealed record EnableTwoFactorResult(IReadOnlyList<string> RecoveryCodes, AuthResponse Auth);

public sealed class EnableTwoFactorHandler(
    IAppDbContext db, ICurrentUser current, ITotpService totp, ISecretProtector protector, ITokenService tokens,
    IAuditLogger audit) : IHandler<EnableTwoFactorCommand, EnableTwoFactorResult>
{
    public async Task<Result<EnableTwoFactorResult>> Handle(EnableTwoFactorCommand r, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Errors.Unauthorized();
        if (!user.IsStaff) return Errors.Forbidden();
        if (user.TwoFactorEnabled) return Errors.Conflict("Двухфакторная аутентификация уже включена.", "tfa_already_enabled");
        if (user.TwoFactorSecret is null) return Errors.Validation("Сначала начните настройку 2FA.", "tfa_not_started");

        var code = (r.Code ?? "").Replace(" ", "");
        if (!totp.Verify(protector.Unprotect(user.TwoFactorSecret), code, DateTime.UtcNow))
            return Errors.Validation("Неверный код из приложения.", "tfa_invalid");

        var plain = Enumerable.Range(0, 8).Select(_ => GenerateRecoveryCode()).ToList();
        user.EnableTwoFactor(plain.Select(c => tokens.HashToken(AuthHelper.NormalizeRecoveryCode(c))));
        audit.Log("auth.2fa_enabled", "User", user.Id.ToString());

        // Старые сессии (без 2FA) закрываем; выдаём новую, уже подтверждённую.
        var old = await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAt == null).ToListAsync(ct);
        AuthHelper.RevokeAll(old);

        var auth = await AuthHelper.IssueAsync(user, db, tokens, current, true, ct);
        return new EnableTwoFactorResult(plain, auth);
    }

    private static string GenerateRecoveryCode()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var chars = Enumerable.Range(0, 8).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray();
        return new string(chars[..4]) + "-" + new string(chars[4..]);
    }
}

// ---------- Обновление токена (с ротацией) ----------

public sealed record RefreshCommand(string RefreshToken);

public sealed class RefreshHandler(IAppDbContext db, ITokenService tokens, ICurrentUser current, IOptions<AuthOptions> options)
    : IHandler<RefreshCommand, AuthResponse>
{
    public async Task<Result<AuthResponse>> Handle(RefreshCommand r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.RefreshToken)) return Errors.Unauthorized();

        var hash = tokens.HashToken(r.RefreshToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        var now = DateTime.UtcNow;
        if (stored is null) return Errors.Unauthorized("Сессия недействительна.");

        if (stored.RevokedAt is not null)
        {
            // Повторное использование отозванного токена: считаем его украденным и закрываем все сессии пользователя.
            var all = await db.RefreshTokens.Where(t => t.UserId == stored.UserId && t.RevokedAt == null).ToListAsync(ct);
            AuthHelper.RevokeAll(all);
            await db.SaveChangesAsync(ct);
            return Errors.Unauthorized("Сессия недействительна.");
        }

        if (!stored.IsActive(now)) return Errors.Unauthorized("Сессия истекла.");

        var user = await db.Users.Include(u => u.Restriction).FirstOrDefaultAsync(u => u.Id == stored.UserId, ct);
        if (user is null || !user.CanSignIn(now)) return Errors.Unauthorized("Аккаунт недоступен.");

        stored.Revoke();
        var setupRequired = user.IsStaff && options.Value.RequireTwoFactorForStaff && !stored.TwoFactorVerified;
        return await AuthHelper.IssueAsync(user, db, tokens, current, stored.TwoFactorVerified, ct, setupRequired);
    }
}

// ---------- Выход ----------

public sealed record LogoutCommand(string RefreshToken);

public sealed class LogoutHandler(IAppDbContext db, ITokenService tokens) : IHandler<LogoutCommand, Unit>
{
    public async Task<Result<Unit>> Handle(LogoutCommand r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.RefreshToken)) return Unit.Value;
        var hash = tokens.HashToken(r.RefreshToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        stored?.Revoke();
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Профиль и права ----------

public sealed record GetMeQuery;

public sealed record MeDto(UserDto User, IReadOnlyList<string> Permissions, bool MustChangePassword = false);

public sealed class GetMeHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<GetMeQuery, MeDto>
{
    public async Task<Result<MeDto>> Handle(GetMeQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Errors.Unauthorized();

        var snapshot = await permissions.GetAsync(id, ct);
        IReadOnlyList<string> list = user.Type == UserType.SuperAdmin
            ? Permissions.All.Select(p => p.Code).ToList()
            : snapshot?.Permissions.OrderBy(p => p).ToList() ?? [];

        return new MeDto(AuthHelper.ToDto(user), list, user.IsStaff && user.MustChangePassword);
    }
}

// ---------- Смена пароля ----------

/// <param name="CurrentPassword">Действующий пароль. <c>OldPassword</c> — прежнее имя поля, принимается тоже.</param>
/// <param name="RefreshToken">Токен текущей сессии: она остаётся, остальные завершаются.</param>
public sealed record ChangePasswordCommand(string? OldPassword, string NewPassword, string? CurrentPassword = null, string? RefreshToken = null);

public sealed class ChangePasswordHandler(IAppDbContext db, ICurrentUser current, IPasswordHasher hasher, ITokenService tokens, IAuditLogger audit)
    : IHandler<ChangePasswordCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ChangePasswordCommand r, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        // Требование то же, что при регистрации.
        if (r.NewPassword is null || r.NewPassword.Length < 8) return Errors.Validation("Новый пароль должен быть не короче 8 символов.");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Errors.Unauthorized();
        // Если пароля ещё нет (вход только по SMS), старый не требуется.
        if (user.HasPassword && !hasher.Verify(r.CurrentPassword ?? r.OldPassword ?? "", user.PasswordHash))
            return Errors.Validation("Старый пароль указан неверно.", "bad_old_password");
        // Иначе временный пароль можно было бы «сменить» на него же.
        if (user.MustChangePassword && hasher.Verify(r.NewPassword, user.PasswordHash))
            return Errors.Validation("Новый пароль должен отличаться от временного.", "password_unchanged");

        user.SetPassword(hasher.Hash(r.NewPassword));

        var keep = string.IsNullOrEmpty(r.RefreshToken) ? null : tokens.HashToken(r.RefreshToken);
        var sessions = await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAt == null && t.TokenHash != keep).ToListAsync(ct);
        AuthHelper.RevokeAll(sessions);

        if (user.IsStaff) audit.Log("auth.change_password", "User", id.ToString());
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Сброс пароля по email (6-значный код) ----------

public sealed record ForgotPasswordCommand(string Email);

public sealed class ForgotPasswordHandler(IAppDbContext db, ITokenService tokens, IEmailSender email, IOptions<AuthOptions> options)
    : IHandler<ForgotPasswordCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ForgotPasswordCommand r, CancellationToken ct)
    {
        // Всегда отвечаем успехом, чтобы нельзя было узнать, зарегистрирован ли email.
        if (string.IsNullOrWhiteSpace(r.Email)) return Unit.Value;
        var address = r.Email.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;

        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.DeletedAt == null && !u.IsBlocked && u.Email == address, ct);
        if (user is null) return Unit.Value;

        var previous = await db.PasswordResetTokens.Where(t => t.UserId == user.Id && t.UsedAt == null && t.ExpiresAt > now).ToListAsync(ct);
        if (previous.Any(t => t.CreatedAt > now.AddSeconds(-options.Value.OtpResendSeconds))) return Unit.Value; // не чаще раза в минуту
        foreach (var t in previous) t.MarkUsed();

        var o = options.Value;
        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        db.PasswordResetTokens.Add(PasswordResetToken.Create(user.Id, tokens.HashToken($"reset:{user.Id}:{code}"), now.AddMinutes(o.EmailCodeTtlMinutes)));
        await db.SaveChangesAsync(ct);

        await email.SendAsync(address, $"{o.Issuer}: код для сброса пароля",
            $"Код для сброса пароля: {code}\n\nКод действует {o.EmailCodeTtlMinutes} минут. Никому его не сообщайте.\nЕсли вы не запрашивали сброс, просто проигнорируйте письмо.", ct);
        return Unit.Value;
    }
}

public sealed record VerifyResetCodeCommand(string Email, string Code);

/// <summary>
/// Проверка кода из письма до ввода нового пароля. Код не расходуется; неверный ввод считается той же попыткой,
/// что и при смене пароля, поэтому подбирать код через этот шаг не легче.
/// </summary>
public sealed class VerifyResetCodeHandler(IAppDbContext db, ITokenService tokens) : IHandler<VerifyResetCodeCommand, Unit>
{
    public async Task<Result<Unit>> Handle(VerifyResetCodeCommand r, CancellationToken ct)
    {
        var (_, token, matches) = await ResetCode.CheckAsync(db, tokens, r.Email, r.Code, ct);
        if (token is null) return ResetCode.Invalid;
        if (matches) return Unit.Value;

        token.RegisterAttempt();
        await db.SaveChangesAsync(ct);
        return ResetCode.Invalid;
    }
}

internal static class ResetCode
{
    public static readonly Error Invalid = Errors.Validation("Неверный или просроченный код.", "reset_invalid");

    /// <summary>Действующий код пользователя и совпал ли он с введённым. Без token — проверять нечего.</summary>
    public static async Task<(User? User, PasswordResetToken? Token, bool Matches)> CheckAsync(
        IAppDbContext db, ITokenService tokens, string? email, string? input, CancellationToken ct)
    {
        var code = (input ?? "").Trim();
        if (string.IsNullOrWhiteSpace(email) || code.Length != 6 || !code.All(char.IsDigit)) return default;

        var address = email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.DeletedAt == null && u.Email == address, ct);
        if (user is null) return default;

        var token = await db.PasswordResetTokens.Where(t => t.UserId == user.Id && t.UsedAt == null)
            .OrderByDescending(t => t.CreatedAt).FirstOrDefaultAsync(ct);
        if (token is null || !token.IsActive(DateTime.UtcNow)) return default;

        return (user, token, AuthHelper.ConstantEquals(tokens.HashToken($"reset:{user.Id}:{code}"), token.TokenHash));
    }
}

public sealed record ResetPasswordCommand(string Email, string Code, string NewPassword);

public sealed class ResetPasswordHandler(IAppDbContext db, ITokenService tokens, IPasswordHasher hasher, IAuditLogger audit)
    : IHandler<ResetPasswordCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ResetPasswordCommand r, CancellationToken ct)
    {
        if (r.NewPassword is null || r.NewPassword.Length < 8) return Errors.Validation("Пароль должен быть не короче 8 символов.");
        var (user, token, matches) = await ResetCode.CheckAsync(db, tokens, r.Email, r.Code, ct);
        if (user is null || token is null) return ResetCode.Invalid;

        token.RegisterAttempt();
        if (!matches)
        {
            await db.SaveChangesAsync(ct);
            return ResetCode.Invalid;
        }

        token.MarkUsed();
        user.SetPassword(hasher.Hash(r.NewPassword));
        user.ResetLoginFailures();

        var sessions = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct);
        AuthHelper.RevokeAll(sessions);

        if (user.IsStaff) audit.Log("auth.reset_password", "User", user.Id.ToString(), userId: user.Id);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
