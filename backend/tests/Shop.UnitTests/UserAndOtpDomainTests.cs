using Shop.Domain.Access;
using Shop.Domain.Common;
using Shop.Domain.Users;

namespace Shop.UnitTests;

public class UserSecurityTests
{
    private static User NewUser() => User.Create(UserType.Admin, "A", "a@x.ru", null, "hash");

    [Fact]
    public void LocksAfterTooManyFailures_AndResetsOnSuccess()
    {
        var u = NewUser();
        var now = DateTime.UtcNow;
        u.RegisterFailedLogin(now, 3, TimeSpan.FromMinutes(15));
        u.RegisterFailedLogin(now, 3, TimeSpan.FromMinutes(15));
        Assert.False(u.IsLockedOut(now));
        u.RegisterFailedLogin(now, 3, TimeSpan.FromMinutes(15));
        Assert.True(u.IsLockedOut(now));
        Assert.False(u.IsLockedOut(now.AddMinutes(16)));

        u.ResetLoginFailures();
        Assert.False(u.IsLockedOut(now));
    }

    [Fact]
    public void TwoFactor_EnableRequiresSecret_AndRecoveryCodesAreSingleUse()
    {
        var u = NewUser();
        Assert.Throws<DomainException>(() => u.EnableTwoFactor(["h1"]));

        u.BeginTwoFactorSetup("secret");
        Assert.False(u.TwoFactorEnabled);
        u.EnableTwoFactor(["h1", "h2"]);
        Assert.True(u.TwoFactorEnabled);
        Assert.Throws<DomainException>(() => u.BeginTwoFactorSetup("other"));

        Assert.True(u.ConsumeRecoveryCode("h1"));
        Assert.False(u.ConsumeRecoveryCode("h1"));
        Assert.False(u.ConsumeRecoveryCode("zzz"));

        u.DisableTwoFactor();
        Assert.False(u.TwoFactorEnabled);
        Assert.Null(u.TwoFactorSecret);
        Assert.Empty(u.RecoveryCodeHashes);
    }

    [Fact]
    public void CreateByPhone_HasNoPassword()
    {
        var u = User.CreateByPhone("+79123456789");
        Assert.False(u.HasPassword);
        Assert.True(u.PhoneConfirmed);
        Assert.Equal(UserType.Customer, u.Type);
    }

    [Fact]
    public void Anonymize_RemovesPersonalData()
    {
        var u = User.Create(UserType.Customer, "Иван", "i@x.ru", "+79123456789", "hash");
        u.Anonymize();
        Assert.Null(u.Email);
        Assert.Null(u.Phone);
        Assert.True(u.IsDeleted);
        Assert.False(u.HasPassword);
        Assert.NotEqual("Иван", u.Name);
    }
}

public class OneTimeCodeTests
{
    [Fact]
    public void OtpExpiresGetsUsedAndLimitsAttempts()
    {
        var now = DateTime.UtcNow;
        var otp = OtpCode.Create("+79123456789", "h", now.AddMinutes(5), null);
        Assert.True(otp.IsActive(now));
        Assert.False(otp.IsActive(now.AddMinutes(6)));

        for (var i = 0; i < OtpCode.MaxAttempts; i++) otp.RegisterAttempt();
        Assert.False(otp.IsActive(now));

        var other = OtpCode.Create("+79123456789", "h", now.AddMinutes(5), null);
        other.MarkUsed();
        Assert.False(other.IsActive(now));
    }

    [Fact]
    public void ResetTokenIsSingleUse()
    {
        var t = PasswordResetToken.Create(Guid.NewGuid(), "h", DateTime.UtcNow.AddHours(1));
        Assert.True(t.IsActive(DateTime.UtcNow));
        t.MarkUsed();
        Assert.False(t.IsActive(DateTime.UtcNow));
    }
}
