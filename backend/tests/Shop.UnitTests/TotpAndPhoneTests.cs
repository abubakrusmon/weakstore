using Shop.Application.Common;
using Shop.Infrastructure.Services;

namespace Shop.UnitTests;

public class TotpTests
{
    // Тестовый секрет из RFC 6238 («12345678901234567890» в Base32). 6-значные коды — последние 6 цифр 8-значных эталонов RFC.
    private const string Secret = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";

    [Theory]
    [InlineData(59L, "287082")]
    [InlineData(1111111109L, "081804")]
    [InlineData(1111111111L, "050471")]
    [InlineData(1234567890L, "005924")]
    [InlineData(2000000000L, "279037")]
    [InlineData(20000000000L, "353130")]
    public void MatchesRfc6238Vectors(long unix, string expected)
    {
        Assert.Equal(expected, TotpService.CodeAt(Secret, DateTimeOffset.FromUnixTimeSeconds(unix)));
        Assert.True(new TotpService().Verify(Secret, expected, DateTimeOffset.FromUnixTimeSeconds(unix).UtcDateTime));
    }

    [Fact]
    public void AcceptsNeighbourStepButNotFarOnes()
    {
        var totp = new TotpService();
        var t = DateTimeOffset.FromUnixTimeSeconds(1111111109L);
        var code = TotpService.CodeAt(Secret, t);
        Assert.True(totp.Verify(Secret, code, t.AddSeconds(30).UtcDateTime));
        Assert.True(totp.Verify(Secret, code, t.AddSeconds(-30).UtcDateTime));
        Assert.False(totp.Verify(Secret, code, t.AddSeconds(120).UtcDateTime));
    }

    [Fact]
    public void RejectsBadInput()
    {
        var totp = new TotpService();
        Assert.False(totp.Verify(Secret, "12345", DateTime.UtcNow));
        Assert.False(totp.Verify(Secret, "abcdef", DateTime.UtcNow));
        Assert.False(totp.Verify("!!!not-base32", "123456", DateTime.UtcNow));
    }

    [Fact]
    public void Base32RoundTrips()
    {
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(20);
        Assert.Equal(bytes, TotpService.Base32Decode(TotpService.Base32Encode(bytes)));
    }

    [Fact]
    public void GeneratedSecretWorks()
    {
        var totp = new TotpService();
        var secret = totp.GenerateSecret();
        Assert.True(totp.Verify(secret, TotpService.CodeAt(secret, DateTimeOffset.UtcNow), DateTime.UtcNow));
        Assert.StartsWith("otpauth://totp/", totp.BuildUri("WeakStore", "a@x.ru", secret));
    }
}

public class PhoneNormalizerTests
{
    [Theory]
    [InlineData("8 (912) 345-67-89", "+79123456789")]
    [InlineData("+7 912 345 67 89", "+79123456789")]
    [InlineData("9123456789", "+79123456789")]
    [InlineData("79123456789", "+79123456789")]
    public void Normalizes(string input, string expected) => Assert.Equal(expected, PhoneNormalizer.Normalize(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("123")]
    [InlineData("+1 202 555 0100")]
    [InlineData("abc")]
    public void RejectsInvalid(string? input) => Assert.Null(PhoneNormalizer.Normalize(input));
}
