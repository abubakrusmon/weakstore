using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Common;

namespace Shop.Application.Features.Auth;

public sealed record SendEmailCodeCommand;
public sealed record EmailCodeSentDto(string Email, int ResendAfterSeconds, int ExpiresInSeconds);

/// <summary>Отправляет текущему пользователю 6-значный код на его email.</summary>
public sealed class SendEmailCodeHandler(IAppDbContext db, ICurrentUser current, ITokenService tokens, IEmailSender email,
    IOptions<AuthOptions> options, ILogger<SendEmailCodeHandler> logger) : IHandler<SendEmailCodeCommand, EmailCodeSentDto>
{
    public async Task<Result<EmailCodeSentDto>> Handle(SendEmailCodeCommand _, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return Errors.Unauthorized("Нужно войти в аккаунт.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, ct);
        if (user is null) return Errors.Unauthorized("Нужно войти в аккаунт.");
        if (string.IsNullOrWhiteSpace(user.Email)) return Errors.Validation("В профиле не указан email.", "email_missing");
        if (user.EmailConfirmed) return Errors.Conflict("Email уже подтверждён.", "email_already_confirmed");

        var o = options.Value;
        var now = DateTime.UtcNow;
        var recent = await db.EmailCodes.Where(c => c.UserId == userId && c.CreatedAt > now.AddHours(-1))
            .OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        if (recent.Count >= o.OtpMaxPerHour)
            return Errors.Conflict("Слишком много запросов кода. Попробуйте через час.", "email_code_rate_limited");
        if (recent.Count > 0 && recent[0].CreatedAt > now.AddSeconds(-o.OtpResendSeconds))
            return Errors.Conflict("Код уже отправлен. Подождите перед повторной отправкой.", "email_code_cooldown");

        foreach (var c in recent.Where(c => c.IsActive(now))) c.MarkUsed();

        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        var entity = EmailCode.Create(userId, user.Email, tokens.HashToken($"{userId}:{user.Email}:{code}"), now.AddMinutes(o.EmailCodeTtlMinutes));
        db.EmailCodes.Add(entity);
        await db.SaveChangesAsync(ct);

        try
        {
            await email.SendAsync(user.Email, $"{o.Issuer}: код подтверждения email",
                $"Ваш код подтверждения: {code}\n\nКод действует {o.EmailCodeTtlMinutes} минут. Никому его не сообщайте.\nЕсли вы не запрашивали код, просто проигнорируйте это письмо.", ct);
        }
        catch (Exception ex)
        {
            // Письмо не ушло: этот код бесполезен, не оставляем его активным и не блокируем повторную попытку.
            logger.LogError(ex, "Не удалось отправить код подтверждения на {Email}", user.Email);
            db.EmailCodes.Remove(entity);
            await db.SaveChangesAsync(ct);
            return Errors.Conflict("Не удалось отправить письмо. Попробуйте позже.", "email_send_failed");
        }

        return new EmailCodeSentDto(user.Email, o.OtpResendSeconds, o.EmailCodeTtlMinutes * 60);
    }
}

public sealed record ConfirmEmailCommand(string Code);

public sealed class ConfirmEmailHandler(IAppDbContext db, ICurrentUser current, ITokenService tokens) : IHandler<ConfirmEmailCommand, UserDto>
{
    private static readonly Error Invalid = Errors.Validation("Неверный или просроченный код.", "email_code_invalid");

    public async Task<Result<UserDto>> Handle(ConfirmEmailCommand r, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return Errors.Unauthorized("Нужно войти в аккаунт.");
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.DeletedAt == null, ct);
        if (user is null) return Errors.Unauthorized("Нужно войти в аккаунт.");
        if (string.IsNullOrWhiteSpace(user.Email)) return Errors.Validation("В профиле не указан email.", "email_missing");
        if (user.EmailConfirmed) return AuthHelper.ToDto(user);

        var code = (r.Code ?? "").Trim();
        if (code.Length != 6 || !code.All(char.IsDigit)) return Invalid;

        var now = DateTime.UtcNow;
        // Код действителен только для адреса, на который он отправлен: после смены email старые коды не подходят.
        var entity = await db.EmailCodes.Where(c => c.UserId == userId && c.Email == user.Email && c.UsedAt == null)
            .OrderByDescending(c => c.CreatedAt).FirstOrDefaultAsync(ct);
        if (entity is null || !entity.IsActive(now)) return Invalid;

        entity.RegisterAttempt();
        if (!AuthHelper.ConstantEquals(tokens.HashToken($"{userId}:{user.Email}:{code}"), entity.CodeHash))
        {
            await db.SaveChangesAsync(ct);
            return Invalid;
        }

        entity.MarkUsed();
        user.ConfirmEmail();
        await db.SaveChangesAsync(ct);
        return AuthHelper.ToDto(user);
    }
}
