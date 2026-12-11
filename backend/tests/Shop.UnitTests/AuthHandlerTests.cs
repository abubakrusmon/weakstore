using Shop.Application.Common;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Features.Auth;
using Shop.Domain.Access;
using Shop.Domain.Users;

namespace Shop.UnitTests;

public class PasswordLoginTests
{
    [Fact]
    public async Task Register_ThenLogin_Works_AndDuplicatesRejected()
    {
        using var env = new Env();
        var reg = await env.Register.Handle(new RegisterCommand("Иван", "ivan@x.ru", "8 912 345-67-89", "Password123", null), default);
        Assert.True(reg.IsSuccess);
        Assert.NotNull(reg.Value!.AccessToken);
        Assert.Equal("+79123456789", reg.Value.User!.Phone);

        var dup = await env.Register.Handle(new RegisterCommand("Пётр", "other@x.ru", "+7 912 345 67 89", "Password123", null), default);
        Assert.False(dup.IsSuccess);

        var login = await env.Login.Handle(new LoginCommand("IVAN@x.ru", "Password123", null), default);
        Assert.True(login.IsSuccess);
        var byPhone = await env.Login.Handle(new LoginCommand("89123456789", "Password123", null), default);
        Assert.True(byPhone.IsSuccess);
    }

    [Fact]
    public async Task Register_RejectsBadInput()
    {
        using var env = new Env();
        Assert.False((await env.Register.Handle(new RegisterCommand("", "a@x.ru", null, "Password123", null), default)).IsSuccess);
        Assert.False((await env.Register.Handle(new RegisterCommand("A", "a@x.ru", null, "short", null), default)).IsSuccess);
        Assert.False((await env.Register.Handle(new RegisterCommand("A", null, "123", "Password123", null), default)).IsSuccess);
    }

    [Fact]
    public async Task WrongPassword_AndUnknownUser_GiveSameError()
    {
        using var env = new Env();
        await env.AddUser(UserType.Customer, "c@x.ru");
        var wrong = await env.Login.Handle(new LoginCommand("c@x.ru", "bad", null), default);
        var unknown = await env.Login.Handle(new LoginCommand("nobody@x.ru", "bad", null), default);
        Assert.Equal("bad_credentials", wrong.Error!.Code);
        Assert.Equal("bad_credentials", unknown.Error!.Code);
    }

    [Fact]
    public async Task LocksOutAfterRepeatedFailures_EvenWithCorrectPassword()
    {
        using var env = new Env();
        await env.AddUser(UserType.Customer, "c@x.ru");
        for (var i = 0; i < env.Options.MaxFailedLogins; i++)
            await env.Login.Handle(new LoginCommand("c@x.ru", "bad", null), default);

        var locked = await env.Login.Handle(new LoginCommand("c@x.ru", "Password123", null), default);
        Assert.False(locked.IsSuccess);
        Assert.Equal("locked_out", locked.Error!.Code);
    }

    [Fact]
    public async Task BlockedUser_CannotLogin()
    {
        using var env = new Env();
        var u = await env.AddUser(UserType.Customer, "c@x.ru");
        u.Block();
        await env.Db.SaveChangesAsync();
        var r = await env.Login.Handle(new LoginCommand("c@x.ru", "Password123", null), default);
        Assert.Equal("account_disabled", r.Error!.Code);
    }

    [Fact]
    public async Task Staff_WithoutTwoFactor_GetsSetupRequiredFlag()
    {
        using var env = new Env();
        await env.AddUser(UserType.Admin, "admin@x.ru");
        var r = await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default);
        Assert.True(r.IsSuccess);
        Assert.True(r.Value!.TwoFactorSetupRequired);
        Assert.False(r.Value.RequiresTwoFactor);
    }

    [Fact]
    public async Task Staff_TwoFactorNotRequired_WhenDisabledInConfig()
    {
        using var env = new Env();
        env.Options.RequireTwoFactorForStaff = false;
        await env.AddUser(UserType.Admin, "admin@x.ru");
        var r = await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default);
        Assert.False(r.Value!.TwoFactorSetupRequired);
    }
}

public class TwoFactorTests
{
    [Fact]
    public async Task Login_WithTwoFactor_RequiresCode_ThenIssuesVerifiedSession()
    {
        using var env = new Env();
        var (admin, secret) = await env.AddAdminWithTwoFactor();

        var step1 = await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default);
        Assert.True(step1.Value!.RequiresTwoFactor);
        Assert.Null(step1.Value.AccessToken);
        Assert.NotNull(step1.Value.ChallengeToken);
        Assert.Equal(admin.Id, env.Tokens.ReadChallengeToken(step1.Value.ChallengeToken!));

        var step2 = await env.VerifyTwoFactor.Handle(new VerifyTwoFactorCommand(step1.Value.ChallengeToken!, env.CurrentCode(secret)), default);
        Assert.True(step2.IsSuccess);
        Assert.NotNull(step2.Value!.AccessToken);

        var stored = await env.Db.RefreshTokens.SingleAsync();
        Assert.True(stored.TwoFactorVerified);
    }

    [Fact]
    public async Task WrongCode_IsRejected_AndCountsTowardsLockout()
    {
        using var env = new Env();
        await env.AddAdminWithTwoFactor();
        var step1 = await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default);

        for (var i = 0; i < env.Options.MaxFailedLogins; i++)
        {
            var bad = await env.VerifyTwoFactor.Handle(new VerifyTwoFactorCommand(step1.Value!.ChallengeToken!, "000000"), default);
            Assert.False(bad.IsSuccess);
        }
        var after = await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default);
        Assert.Equal("locked_out", after.Error!.Code);
    }

    [Fact]
    public async Task RecoveryCode_WorksOnce()
    {
        using var env = new Env();
        await env.AddAdminWithTwoFactor();
        var c1 = (await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default)).Value!.ChallengeToken!;
        var first = await env.VerifyTwoFactor.Handle(new VerifyTwoFactorCommand(c1, "aaaa-bbbb"), default);
        Assert.True(first.IsSuccess);

        var c2 = (await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default)).Value!.ChallengeToken!;
        var second = await env.VerifyTwoFactor.Handle(new VerifyTwoFactorCommand(c2, "AAAA-BBBB"), default);
        Assert.False(second.IsSuccess);
    }

    [Fact]
    public async Task InvalidChallengeToken_IsRejected()
    {
        using var env = new Env();
        var r = await env.VerifyTwoFactor.Handle(new VerifyTwoFactorCommand("garbage", "123456"), default);
        Assert.Equal("challenge_invalid", r.Error!.Code);
        Assert.Null(env.Tokens.ReadChallengeToken("garbage"));
    }

    [Fact]
    public async Task Setup_ThenEnable_IssuesRecoveryCodes_AndVerifiedSession()
    {
        using var env = new Env();
        var admin = await env.AddUser(UserType.Admin, "admin@x.ru");
        env.Current.UserId = admin.Id;

        var setup = await env.BeginSetup.Handle(new BeginTwoFactorSetupCommand(), default);
        Assert.True(setup.IsSuccess);

        var wrong = await env.EnableTwoFactor.Handle(new EnableTwoFactorCommand("000000"), default);
        Assert.False(wrong.IsSuccess);

        var ok = await env.EnableTwoFactor.Handle(new EnableTwoFactorCommand(env.CurrentCode(setup.Value!.Secret)), default);
        Assert.True(ok.IsSuccess);
        Assert.Equal(8, ok.Value!.RecoveryCodes.Count);
        Assert.True(ok.Value.Auth.User!.TwoFactorEnabled);

        var again = await env.BeginSetup.Handle(new BeginTwoFactorSetupCommand(), default);
        Assert.Equal("tfa_already_enabled", again.Error!.Code);

        // Секрет в БД хранится в зашифрованном виде.
        var stored = await env.Db.Users.SingleAsync();
        Assert.NotEqual(setup.Value.Secret, stored.TwoFactorSecret);
    }

    [Fact]
    public async Task Customers_CannotSetUpTwoFactor()
    {
        using var env = new Env();
        var c = await env.AddUser(UserType.Customer, "c@x.ru");
        env.Current.UserId = c.Id;
        var r = await env.BeginSetup.Handle(new BeginTwoFactorSetupCommand(), default);
        Assert.False(r.IsSuccess);
    }
}

public class OtpLoginTests
{
    [Fact]
    public async Task SendAndVerify_CreatesCustomer_AndLogsIn()
    {
        using var env = new Env();
        var sent = await env.SendOtp.Handle(new SendOtpCommand("8 912 345-67-89"), default);
        Assert.True(sent.IsSuccess);
        Assert.Single(env.Sms.Sent);
        Assert.Equal("+79123456789", env.Sms.Sent[0].Phone);

        var verify = await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", env.Sms.LastCode(), null), default);
        Assert.True(verify.IsSuccess);
        Assert.Equal(UserType.Customer, verify.Value!.User!.Type);
        Assert.Equal(1, await env.Db.Users.CountAsync());

        // Второй вход по тому же номеру — тот же аккаунт.
        env.Current.Ip = "127.0.0.2";
        var again = await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        Assert.Equal("otp_cooldown", again.Error!.Code);
    }

    [Fact]
    public async Task CodeCannotBeReused()
    {
        using var env = new Env();
        await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        var code = env.Sms.LastCode();
        Assert.True((await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", code, null), default)).IsSuccess);
        var reuse = await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", code, null), default);
        Assert.Equal("otp_invalid", reuse.Error!.Code);
    }

    [Fact]
    public async Task WrongCode_DiesAfterMaxAttempts_EvenIfLaterCorrect()
    {
        using var env = new Env();
        await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        var good = env.Sms.LastCode();
        var bad = good == "111111" ? "222222" : "111111";

        for (var i = 0; i < OtpCode.MaxAttempts; i++)
            Assert.Equal("otp_invalid", (await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", bad, null), default)).Error!.Code);

        var late = await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", good, null), default);
        Assert.False(late.IsSuccess);
    }

    [Fact]
    public async Task HourlyLimitAndCooldown_AreEnforced()
    {
        using var env = new Env();
        env.Options.OtpResendSeconds = 0;
        for (var i = 0; i < env.Options.OtpMaxPerHour; i++)
            Assert.True((await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default)).IsSuccess);
        var blocked = await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        Assert.Equal("otp_rate_limited", blocked.Error!.Code);
    }

    [Fact]
    public async Task NewCode_InvalidatesPreviousOne()
    {
        using var env = new Env();
        env.Options.OtpResendSeconds = 0;
        await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        var first = env.Sms.LastCode();
        await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        var second = env.Sms.LastCode();
        if (first == second) return; // совпадение случайных кодов (1 из 900 000)
        Assert.False((await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", first, null), default)).IsSuccess);
        Assert.True((await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", second, null), default)).IsSuccess);
    }

    [Fact]
    public async Task Staff_CannotUseSms_AndNothingIsSent()
    {
        using var env = new Env();
        await env.AddUser(UserType.Admin, "admin@x.ru", phone: "+79123456789");
        var sent = await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        Assert.True(sent.IsSuccess); // ответ такой же, как для обычного номера
        Assert.Empty(env.Sms.Sent);
    }

    [Theory]
    [InlineData("+992900112233", "+992900112233")]
    [InlineData("900112233", "+992900112233")]
    [InlineData("+992 90 011 22 33", "+992900112233")]
    [InlineData("+79123456789", "+79123456789")]
    public void PhoneNormalizer_AcceptsTajikAndRussian(string input, string expected) =>
        Assert.Equal(expected, PhoneNormalizer.Normalize(input));

    [Fact]
    public async Task InvalidPhone_IsRejected()
    {
        using var env = new Env();
        Assert.False((await env.SendOtp.Handle(new SendOtpCommand("123"), default)).IsSuccess);
    }
}

public class SessionTests
{
    [Fact]
    public async Task Refresh_RotatesToken_AndKeepsTwoFactorFlag()
    {
        using var env = new Env();
        var (_, secret) = await env.AddAdminWithTwoFactor();
        var ch = (await env.Login.Handle(new LoginCommand("admin@x.ru", "Password123", null), default)).Value!.ChallengeToken!;
        var auth = (await env.VerifyTwoFactor.Handle(new VerifyTwoFactorCommand(ch, env.CurrentCode(secret)), default)).Value!;

        var next = await env.Refresh.Handle(new RefreshCommand(auth.RefreshToken!), default);
        Assert.True(next.IsSuccess);
        Assert.NotEqual(auth.RefreshToken, next.Value!.RefreshToken);
        Assert.Equal(1, await env.Db.RefreshTokens.CountAsync(t => t.RevokedAt == null && t.TwoFactorVerified));
    }

    [Fact]
    public async Task ReusingRotatedToken_RevokesAllSessions()
    {
        using var env = new Env();
        var reg = (await env.Register.Handle(new RegisterCommand("A", "a@x.ru", null, "Password123", null), default)).Value!;
        var rotated = (await env.Refresh.Handle(new RefreshCommand(reg.RefreshToken!), default)).Value!;

        var replay = await env.Refresh.Handle(new RefreshCommand(reg.RefreshToken!), default);
        Assert.False(replay.IsSuccess);

        // Новый токен тоже больше не работает: сессии закрыты целиком.
        var afterTheft = await env.Refresh.Handle(new RefreshCommand(rotated.RefreshToken!), default);
        Assert.False(afterTheft.IsSuccess);
    }

    [Fact]
    public async Task Refresh_RejectsUnknownAndEmptyTokens()
    {
        using var env = new Env();
        Assert.False((await env.Refresh.Handle(new RefreshCommand("nope"), default)).IsSuccess);
        Assert.False((await env.Refresh.Handle(new RefreshCommand(""), default)).IsSuccess);
    }
}

public class PasswordResetTests
{
    [Fact]
    public async Task Forgot_SendsCode_AndReset_ChangesPassword_AndRevokesSessions()
    {
        using var env = new Env();
        await env.Register.Handle(new RegisterCommand("A", "a@x.ru", null, "OldPassword1", null), default);

        await env.Forgot.Handle(new ForgotPasswordCommand("A@x.ru"), default);
        Assert.Single(env.Email.Sent);
        var token = env.Email.LastToken();
        Assert.False(string.IsNullOrEmpty(token));

        var reset = await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", token, "NewPassword1"), default);
        Assert.True(reset.IsSuccess);
        Assert.Equal(0, await env.Db.RefreshTokens.CountAsync(t => t.RevokedAt == null));

        Assert.False((await env.Login.Handle(new LoginCommand("a@x.ru", "OldPassword1", null), default)).IsSuccess);
        Assert.True((await env.Login.Handle(new LoginCommand("a@x.ru", "NewPassword1", null), default)).IsSuccess);

        // Код одноразовый.
        Assert.False((await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", token, "Another12345"), default)).IsSuccess);
    }

    [Fact]
    public async Task Reset_WrongCode_IsRejected_AndBlockedAfterMaxAttempts()
    {
        using var env = new Env();
        await env.AddUser(UserType.Customer, "a@x.ru");
        await env.Forgot.Handle(new ForgotPasswordCommand("a@x.ru"), default);
        var good = env.Email.LastToken();
        var bad = good == "111111" ? "222222" : "111111";
        for (var i = 0; i < 5; i++)
            Assert.False((await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", bad, "NewPassword1"), default)).IsSuccess);
        // После 5 неверных попыток даже правильный код не принимается.
        Assert.False((await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", good, "NewPassword1"), default)).IsSuccess);
    }

    [Fact]
    public async Task VerifyResetCode_DoesNotSpendCode_AndSharesAttemptLimit()
    {
        using var env = new Env();
        await env.AddUser(UserType.Customer, "a@x.ru");
        await env.Forgot.Handle(new ForgotPasswordCommand("a@x.ru"), default);
        var good = env.Email.LastToken();
        var bad = good == "111111" ? "222222" : "111111";

        // Верный код можно проверять сколько угодно: он не расходуется.
        for (var i = 0; i < 7; i++)
            Assert.True((await env.VerifyReset.Handle(new VerifyResetCodeCommand("a@x.ru", good), default)).IsSuccess);

        for (var i = 0; i < 5; i++)
            Assert.False((await env.VerifyReset.Handle(new VerifyResetCodeCommand("a@x.ru", bad), default)).IsSuccess);
        // Пять неверных вводов при проверке сжигают код и для смены пароля.
        Assert.False((await env.VerifyReset.Handle(new VerifyResetCodeCommand("a@x.ru", good), default)).IsSuccess);
        Assert.False((await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", good, "NewPassword1"), default)).IsSuccess);
    }

    [Fact]
    public async Task VerifyResetCode_ForUnknownEmail_LooksLikeWrongCode()
    {
        using var env = new Env();
        var r = await env.VerifyReset.Handle(new VerifyResetCodeCommand("nobody@x.ru", "123456"), default);
        Assert.Equal("reset_invalid", r.Error!.Code);
    }

    [Fact]
    public async Task Forgot_ForUnknownEmail_SucceedsSilently()
    {
        using var env = new Env();
        var r = await env.Forgot.Handle(new ForgotPasswordCommand("nobody@x.ru"), default);
        Assert.True(r.IsSuccess);
        Assert.Empty(env.Email.Sent);
    }

    [Fact]
    public async Task Reset_RejectsBadTokenAndWeakPassword()
    {
        using var env = new Env();
        Assert.False((await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", "000000", "NewPassword1"), default)).IsSuccess);
        Assert.False((await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", "123456", "short"), default)).IsSuccess);
    }

    [Fact]
    public async Task Reset_ClearsLockout()
    {
        using var env = new Env();
        await env.AddUser(UserType.Customer, "a@x.ru");
        for (var i = 0; i < env.Options.MaxFailedLogins; i++)
            await env.Login.Handle(new LoginCommand("a@x.ru", "bad", null), default);
        Assert.Equal("locked_out", (await env.Login.Handle(new LoginCommand("a@x.ru", "Password123", null), default)).Error!.Code);

        await env.Forgot.Handle(new ForgotPasswordCommand("a@x.ru"), default);
        await env.Reset.Handle(new ResetPasswordCommand("a@x.ru", env.Email.LastToken(), "NewPassword1"), default);
        Assert.True((await env.Login.Handle(new LoginCommand("a@x.ru", "NewPassword1", null), default)).IsSuccess);
    }
}

public class AccountTests
{
    private static AddressInput Addr(string text, bool def = false) => new(text, null, null, null, null, null, null, null, def);

    [Fact]
    public async Task Addresses_FirstIsDefault_DeleteDefaultPromotesAnother_LimitApplies()
    {
        using var env = new Env();
        var u = await env.AddUser(UserType.Customer, "c@x.ru");
        env.Current.UserId = u.Id;
        var create = new CreateAddressHandler(env.Db, env.Current);

        var a1 = (await create.Handle(new CreateAddressCommand(Addr("Москва, ул. Первая, 1")), default)).Value!;
        var a2 = (await create.Handle(new CreateAddressCommand(Addr("Москва, ул. Вторая, 2")), default)).Value!;
        Assert.True(a1.IsDefault);
        Assert.False(a2.IsDefault);

        await new SetDefaultAddressHandler(env.Db, env.Current).Handle(new SetDefaultAddressCommand(a2.Id), default);
        var list = (await new ListAddressesHandler(env.Db, env.Current).Handle(new ListAddressesQuery(), default)).Value!;
        Assert.Single(list, a => a.IsDefault);
        Assert.Equal(a2.Id, list[0].Id);

        await new DeleteAddressHandler(env.Db, env.Current).Handle(new DeleteAddressCommand(a2.Id), default);
        var left = (await new ListAddressesHandler(env.Db, env.Current).Handle(new ListAddressesQuery(), default)).Value!;
        Assert.Single(left);
        Assert.True(left[0].IsDefault);

        for (var i = 0; i < 19; i++) await create.Handle(new CreateAddressCommand(Addr($"Адрес {i}")), default);
        var over = await create.Handle(new CreateAddressCommand(Addr("Лишний")), default);
        Assert.Equal("too_many_addresses", over.Error!.Code);
    }

    [Fact]
    public async Task Addresses_AreIsolatedBetweenUsers()
    {
        using var env = new Env();
        var owner = await env.AddUser(UserType.Customer, "o@x.ru");
        var stranger = await env.AddUser(UserType.Customer, "s@x.ru");
        env.Current.UserId = owner.Id;
        var created = (await new CreateAddressHandler(env.Db, env.Current).Handle(new CreateAddressCommand(Addr("Секрет")), default)).Value!;

        env.Current.UserId = stranger.Id;
        Assert.False((await new DeleteAddressHandler(env.Db, env.Current).Handle(new DeleteAddressCommand(created.Id), default)).IsSuccess);
        Assert.False((await new UpdateAddressHandler(env.Db, env.Current).Handle(new UpdateAddressCommand(created.Id, Addr("Взлом")), default)).IsSuccess);
        Assert.Empty((await new ListAddressesHandler(env.Db, env.Current).Handle(new ListAddressesQuery(), default)).Value!);
    }

    [Fact]
    public async Task UpdateProfile_ChangesNameAndEmail_RejectsTakenEmail()
    {
        using var env = new Env();
        var a = await env.AddUser(UserType.Customer, "a@x.ru");
        await env.AddUser(UserType.Customer, "b@x.ru");
        env.Current.UserId = a.Id;
        var h = new UpdateProfileHandler(env.Db, env.Current);

        var ok = await h.Handle(new UpdateProfileCommand("Новое имя", "new@x.ru"), default);
        Assert.Equal("Новое имя", ok.Value!.Name);
        Assert.Equal("new@x.ru", ok.Value.Email);
        Assert.False((await h.Handle(new UpdateProfileCommand("X", "b@x.ru"), default)).IsSuccess);
    }

    [Fact]
    public async Task DeleteAccount_NeedsPassword_Anonymizes_AndClosesSessions()
    {
        using var env = new Env();
        var reg = (await env.Register.Handle(new RegisterCommand("Иван", "ivan@x.ru", "+79123456789", "Password123", null), default)).Value!;
        env.Current.UserId = reg.User!.Id;

        Assert.False((await env.DeleteAccount.Handle(new DeleteAccountCommand("wrong"), default)).IsSuccess);
        Assert.True((await env.DeleteAccount.Handle(new DeleteAccountCommand("Password123"), default)).IsSuccess);

        var user = await env.Db.Users.SingleAsync();
        Assert.True(user.IsDeleted);
        Assert.Null(user.Email);
        Assert.Null(user.Phone);
        Assert.Equal(0, await env.Db.RefreshTokens.CountAsync(t => t.RevokedAt == null));
        Assert.False((await env.Login.Handle(new LoginCommand("ivan@x.ru", "Password123", null), default)).IsSuccess);
    }

    [Fact]
    public async Task DeleteAccount_ForbiddenForStaff()
    {
        using var env = new Env();
        var admin = await env.AddUser(UserType.Admin, "admin@x.ru");
        env.Current.UserId = admin.Id;
        Assert.False((await env.DeleteAccount.Handle(new DeleteAccountCommand("Password123"), default)).IsSuccess);
    }

    [Fact]
    public async Task OtpOnlyCustomer_CanDeleteWithoutPassword()
    {
        using var env = new Env();
        await env.SendOtp.Handle(new SendOtpCommand("+79123456789"), default);
        var auth = (await env.VerifyOtp.Handle(new VerifyOtpCommand("+79123456789", env.Sms.LastCode(), null), default)).Value!;
        env.Current.UserId = auth.User!.Id;
        Assert.True((await env.DeleteAccount.Handle(new DeleteAccountCommand(null), default)).IsSuccess);
    }

    [Fact]
    public async Task SuperAdmin_CanResetTwoFactor()
    {
        using var env = new Env();
        var (admin, _) = await env.AddAdminWithTwoFactor();
        var h = new Shop.Application.Features.SuperAdmin.ResetAdminTwoFactorHandler(env.Db, new FakePermissions(), new Shop.Application.Common.AuditLogger(env.Db, env.Current));
        var r = await h.Handle(new Shop.Application.Features.SuperAdmin.ResetAdminTwoFactorCommand(admin.Id), default);
        Assert.True(r.IsSuccess);
        Assert.False((await env.Db.Users.SingleAsync()).TwoFactorEnabled);
    }
}
