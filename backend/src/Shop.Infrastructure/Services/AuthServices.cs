using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;

namespace Shop.Infrastructure.Services;

/// <summary>TOTP по RFC 6238 (HMAC-SHA1, 6 цифр, шаг 30 секунд), совместим с Google Authenticator, Authy и др.</summary>
public sealed class TotpService : ITotpService
{
    private const int Digits = 6;
    private const int Step = 30;
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public string GenerateSecret() => Base32Encode(RandomNumberGenerator.GetBytes(20));

    public string BuildUri(string issuer, string account, string secret) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}?secret={secret}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={Step}";

    /// <summary>Принимает код текущего шага и соседних (±1) — на случай расхождения часов.</summary>
    public bool Verify(string secret, string code, DateTime utcNow)
    {
        if (code.Length != Digits || !code.All(char.IsDigit)) return false;
        byte[] key;
        try { key = Base32Decode(secret); }
        catch (FormatException) { return false; }

        var counter = new DateTimeOffset(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc)).ToUnixTimeSeconds() / Step;
        var ok = false;
        for (var offset = -1; offset <= 1; offset++)
        {
            var expected = Compute(key, counter + offset);
            // Без раннего выхода, чтобы время проверки не зависело от результата.
            ok |= CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(code));
        }
        return ok;
    }

    /// <summary>Код для заданного момента времени (нужен тестам и проверке по RFC 6238).</summary>
    public static string CodeAt(string secret, DateTimeOffset time, int digits = Digits) =>
        Compute(Base32Decode(secret), time.ToUnixTimeSeconds() / Step, digits);

    private static string Compute(byte[] key, long counter, int digits = Digits)
    {
        var message = BitConverter.GetBytes(counter);
        if (BitConverter.IsLittleEndian) Array.Reverse(message);
        var hash = HMACSHA1.HashData(key, message);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        var mod = (int)Math.Pow(10, digits);
        return (binary % mod).ToString().PadLeft(digits, '0');
    }

    public static string Base32Encode(byte[] data)
    {
        var sb = new StringBuilder((data.Length * 8 + 4) / 5);
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Base32Decode(string input)
    {
        var clean = input.Trim().TrimEnd('=').Replace(" ", "").ToUpperInvariant();
        var bytes = new List<byte>(clean.Length * 5 / 8);
        int buffer = 0, bits = 0;
        foreach (var c in clean)
        {
            var value = Alphabet.IndexOf(c);
            if (value < 0) throw new FormatException("Недопустимый символ Base32.");
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                bytes.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }
        return bytes.ToArray();
    }
}

/// <summary>Шифрование секретов через ASP.NET Data Protection. В продакшене ключи нужно хранить вне контейнера (см. README).</summary>
public sealed class SecretProtector(IDataProtectionProvider provider) : ISecretProtector
{
    private readonly IDataProtector _protector = provider.CreateProtector("WeakStore.TwoFactorSecret.v1");
    public string Protect(string plain) => _protector.Protect(plain);
    public string Unprotect(string protectedValue) => _protector.Unprotect(protectedValue);
}

/// <summary>Только для разработки: «отправляет» SMS и письма в лог.</summary>
public sealed class LoggingSmsSender(ILogger<LoggingSmsSender> logger) : ISmsSender
{
    public Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        logger.LogWarning("[DEV SMS] {Phone}: {Text}", phone, text);
        return Task.CompletedTask;
    }
}

public sealed class LoggingEmailSender(ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        logger.LogWarning("[DEV EMAIL] to {To}: {Subject}\n{Body}", to, subject, body);
        return Task.CompletedTask;
    }
}

/// <summary>Если провайдер не подключён, отправка явно падает, а не «молча» теряет коды.</summary>
public sealed class NotConfiguredSmsSender : ISmsSender
{
    public Task SendAsync(string phone, string text, CancellationToken ct = default) =>
        throw new InvalidOperationException("SMS-провайдер не настроен (Sms:Provider). Для разработки используйте значение \"log\".");
}

public sealed class NotConfiguredEmailSender : IEmailSender
{
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default) =>
        throw new InvalidOperationException("Почтовый провайдер не настроен (Email:Provider). Для разработки используйте значение \"log\".");
}
