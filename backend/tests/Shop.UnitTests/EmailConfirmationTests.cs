using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Application.Common;
using Shop.Application.Features.Auth;
using Shop.Domain.Access;
using Shop.Domain.Users;

namespace Shop.UnitTests;

public class EmailConfirmationTests
{
    private sealed class FailingEmail : IEmailSender
    {
        public Task SendAsync(string to, string subject, string body, CancellationToken ct = default) => throw new InvalidOperationException("smtp down");
    }

    private static SendEmailCodeHandler Send(Env e, IEmailSender? mail = null) =>
        new(e.Db, e.Current, e.Tokens, mail ?? e.Email, e.Opts, NullLogger<SendEmailCodeHandler>.Instance);

    private static ConfirmEmailHandler Confirm(Env e) => new(e.Db, e.Current, e.Tokens);

    private static async Task<User> Customer(Env e, string email = "buyer@example.com")
    {
        var u = await e.AddUser(UserType.Customer, email);
        e.Current.UserId = u.Id;
        return u;
    }

    private static string LastCode(Env e) => Regex.Match(e.Email.Sent[^1].Body, @"\b\d{6}\b").Value;

    [Fact]
    public async Task Sends_six_digit_code_to_user_email()
    {
        using var e = new Env();
        var u = await Customer(e);
        var r = await Send(e).Handle(new SendEmailCodeCommand(), default);

        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal("buyer@example.com", r.Value!.Email);
        var mail = Assert.Single(e.Email.Sent);
        Assert.Equal("buyer@example.com", mail.To);
        Assert.Matches(@"\b\d{6}\b", mail.Body);
        // В базе только хеш, самого кода нет
        Assert.DoesNotContain(LastCode(e), e.Db.EmailCodes.Single().CodeHash);
        Assert.Equal(u.Id, e.Db.EmailCodes.Single().UserId);
    }

    [Fact]
    public async Task Correct_code_confirms_email()
    {
        using var e = new Env();
        var u = await Customer(e);
        await Send(e).Handle(new SendEmailCodeCommand(), default);

        var r = await Confirm(e).Handle(new ConfirmEmailCommand(" " + LastCode(e) + " "), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.True(r.Value!.EmailConfirmed);
        Assert.True(e.Db.Users.Single(x => x.Id == u.Id).EmailConfirmed);
        Assert.NotNull(e.Db.EmailCodes.Single().UsedAt);

        // повторно отправлять уже незачем
        Assert.Equal("email_already_confirmed", (await Send(e).Handle(new SendEmailCodeCommand(), default)).Error!.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("1234567")]
    [InlineData("12a456")]
    public async Task Malformed_codes_are_rejected(string code)
    {
        using var e = new Env();
        await Customer(e);
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        var r = await Confirm(e).Handle(new ConfirmEmailCommand(code), default);
        Assert.Equal("email_code_invalid", r.Error!.Code);
        Assert.Equal(0, e.Db.EmailCodes.Single().Attempts);   // мусор не тратит попытки
    }

    [Fact]
    public async Task Wrong_code_is_rejected_and_attempts_are_limited()
    {
        using var e = new Env();
        var u = await Customer(e);
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        var good = LastCode(e);
        var bad = good == "000000" ? "111111" : "000000";

        for (var i = 0; i < EmailCode.MaxAttempts; i++)
            Assert.Equal("email_code_invalid", (await Confirm(e).Handle(new ConfirmEmailCommand(bad), default)).Error!.Code);

        // после лимита даже верный код не принимается
        Assert.False((await Confirm(e).Handle(new ConfirmEmailCommand(good), default)).IsSuccess);
        Assert.False(e.Db.Users.Single(x => x.Id == u.Id).EmailConfirmed);
    }

    [Fact]
    public async Task Expired_code_is_rejected()
    {
        using var e = new Env();
        await Customer(e);
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        var code = LastCode(e);
        var entity = e.Db.EmailCodes.Single();
        typeof(EmailCode).GetProperty(nameof(EmailCode.ExpiresAt))!.SetValue(entity, DateTime.UtcNow.AddMinutes(-1));
        await e.Db.SaveChangesAsync();

        Assert.Equal("email_code_invalid", (await Confirm(e).Handle(new ConfirmEmailCommand(code), default)).Error!.Code);
    }

    [Fact]
    public async Task Resend_is_throttled_and_new_code_replaces_old()
    {
        using var e = new Env();
        await Customer(e);
        Assert.True((await Send(e).Handle(new SendEmailCodeCommand(), default)).IsSuccess);
        Assert.Equal("email_code_cooldown", (await Send(e).Handle(new SendEmailCodeCommand(), default)).Error!.Code);

        e.Options.OtpResendSeconds = 0;
        var first = LastCode(e);
        string second;
        do
        {
            Assert.True((await Send(e).Handle(new SendEmailCodeCommand(), default)).IsSuccess);
            second = LastCode(e);
        } while (second == first && e.Email.Sent.Count < 3);
        if (second != first)
            Assert.False((await Confirm(e).Handle(new ConfirmEmailCommand(first), default)).IsSuccess);   // старый код погашен
        Assert.True((await Confirm(e).Handle(new ConfirmEmailCommand(second), default)).IsSuccess);
    }

    [Fact]
    public async Task Hourly_limit_applies()
    {
        using var e = new Env();
        await Customer(e);
        e.Options.OtpResendSeconds = 0;
        for (var i = 0; i < e.Options.OtpMaxPerHour; i++)
            Assert.True((await Send(e).Handle(new SendEmailCodeCommand(), default)).IsSuccess);
        Assert.Equal("email_code_rate_limited", (await Send(e).Handle(new SendEmailCodeCommand(), default)).Error!.Code);
    }

    [Fact]
    public async Task Mail_failure_does_not_leave_a_code_behind()
    {
        using var e = new Env();
        await Customer(e);
        var r = await Send(e, new FailingEmail()).Handle(new SendEmailCodeCommand(), default);
        Assert.Equal("email_send_failed", r.Error!.Code);
        Assert.Empty(e.Db.EmailCodes);
        // и повторная попытка не упирается в «подождите»
        Assert.True((await Send(e).Handle(new SendEmailCodeCommand(), default)).IsSuccess);
    }

    [Fact]
    public async Task Changing_email_resets_confirmation_and_old_codes()
    {
        using var e = new Env();
        var u = await Customer(e);
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        var oldCode = LastCode(e);
        await Confirm(e).Handle(new ConfirmEmailCommand(oldCode), default);
        Assert.True(u.EmailConfirmed);

        u.UpdateProfile("Тест", "new@example.com", null);
        await e.Db.SaveChangesAsync();
        Assert.False(u.EmailConfirmed);

        e.Options.OtpResendSeconds = 0;
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        Assert.Equal("new@example.com", e.Email.Sent[^1].To);
        Assert.True((await Confirm(e).Handle(new ConfirmEmailCommand(LastCode(e)), default)).IsSuccess);

        // тот же адрес, что и был — подтверждение не сбрасывается
        u.UpdateProfile("Тест 2", "NEW@example.com", null);
        Assert.True(u.EmailConfirmed);
    }

    [Fact]
    public async Task Requires_login_and_email()
    {
        using var e = new Env();
        e.Current.UserId = null;
        Assert.Equal(ErrorType.Unauthorized, (await Send(e).Handle(new SendEmailCodeCommand(), default)).Error!.Type);
        Assert.Equal(ErrorType.Unauthorized, (await Confirm(e).Handle(new ConfirmEmailCommand("123456"), default)).Error!.Type);

        var phoneOnly = User.CreateByPhone("+79990001122");
        e.Db.Users.Add(phoneOnly);
        await e.Db.SaveChangesAsync();
        e.Current.UserId = phoneOnly.Id;
        Assert.Equal("email_missing", (await Send(e).Handle(new SendEmailCodeCommand(), default)).Error!.Code);
    }

    [Fact]
    public async Task Code_of_another_user_does_not_work()
    {
        using var e = new Env();
        await Customer(e, "a@example.com");
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        var codeA = LastCode(e);

        await Customer(e, "b@example.com");
        await Send(e).Handle(new SendEmailCodeCommand(), default);
        var codeB = LastCode(e);
        if (codeA != codeB)
            Assert.False((await Confirm(e).Handle(new ConfirmEmailCommand(codeA), default)).IsSuccess);
    }
}
