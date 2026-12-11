using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Application.Features.Auth;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;
using Shop.Infrastructure.Services;

namespace Shop.UnitTests;

/// <summary>Быстрый хешер для тестов (настоящий PBKDF2 с 210 000 итераций замедлил бы тесты).</summary>
public sealed class FastHasher : IPasswordHasher
{
    public string Hash(string password) => "h:" + password;
    public bool Verify(string password, string hash) => hash == "h:" + password;
}

public sealed class FakeCurrentUser : ICurrentUser
{
    public Guid? UserId { get; set; }
    public UserType? Type { get; set; }
    public string? Ip { get; set; } = "127.0.0.1";
    public string? UserAgent { get; set; } = "tests";
    public bool IsAuthenticated => UserId is not null;
}

public sealed class FakeSms : ISmsSender
{
    public List<(string Phone, string Text)> Sent { get; } = [];
    public Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        Sent.Add((phone, text));
        return Task.CompletedTask;
    }
    public string LastCode() => Regex.Match(Sent[^1].Text, @"\d{6}").Value;
}

public sealed class FakeEmail : IEmailSender
{
    public List<(string To, string Subject, string Body)> Sent { get; } = [];
    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        Sent.Add((to, subject, body));
        return Task.CompletedTask;
    }
    public string LastToken() => Regex.Match(Sent[^1].Body, @"(\d{6})").Groups[1].Value;
}

/// <summary>Подставной платёжный провайдер: запоминает вызовы, умеет отказывать.</summary>
public sealed class FakeProvider : IPaymentProvider
{
    public string Name => "fake";
    public bool FailCreate { get; set; }
    public bool FailCapture { get; set; }
    public bool FailVoid { get; set; }
    public bool FailRefund { get; set; }
    public List<string> Calls { get; } = [];

    public Task<ProviderPaymentResponse> CreateAsync(ProviderPaymentRequest r, CancellationToken ct)
    {
        Calls.Add("create");
        return Task.FromResult(FailCreate
            ? new ProviderPaymentResponse(false, null, null, "недоступно")
            : new ProviderPaymentResponse(true, "prov-" + r.PaymentId.ToString("N"), "/pay/" + r.OrderId, null));
    }
    public Task<ProviderResult> CaptureAsync(string id, decimal amount, CancellationToken ct) { Calls.Add($"capture:{amount:0.##}"); return Task.FromResult(new ProviderResult(!FailCapture, id, FailCapture ? "отказ" : null)); }
    public Task<ProviderResult> VoidAsync(string id, CancellationToken ct) { Calls.Add("void"); return Task.FromResult(new ProviderResult(!FailVoid, id, FailVoid ? "отказ" : null)); }
    public Task<ProviderResult> RefundAsync(string id, decimal amount, string? reason, CancellationToken ct) { Calls.Add($"refund:{amount:0.##}"); return Task.FromResult(new ProviderResult(!FailRefund, "r-1", FailRefund ? "отказ" : null)); }
}

public sealed class FakePermissions : IPermissionService
{
    public Task<PermissionSnapshot?> GetAsync(Guid userId, CancellationToken ct = default) => Task.FromResult<PermissionSnapshot?>(null);
    public void Invalidate(Guid userId) { }
}

/// <summary>Собирает обработчики на базе EF InMemory и подставных SMS/почты.</summary>
public sealed class Env : IDisposable
{
    public AppDbContext Db { get; }
    public FakeCurrentUser Current { get; } = new();
    public FakeSms Sms { get; } = new();
    public FakeEmail Email { get; } = new();
    public FastHasher Hasher { get; } = new();
    public AuthOptions Options { get; } = new() { RequireTwoFactorForStaff = true, MaxFailedLogins = 3, LockoutMinutes = 15, OtpResendSeconds = 60, OtpMaxPerHour = 5 };
    public TokenService Tokens { get; }
    public TotpService Totp { get; } = new();
    public SecretProtector Protector { get; } = new(new EphemeralDataProtectionProvider());
    public IOptions<AuthOptions> Opts => Microsoft.Extensions.Options.Options.Create(Options);

    public Env()
    {
        Db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Tokens = new TokenService(Microsoft.Extensions.Options.Options.Create(new JwtOptions { Key = "test-secret-key-0123456789-abcdefghijklmnop", AccessMinutes = 15, RefreshDays = 30 }));
    }

    public FakeProvider Provider { get; } = new();
    public PaymentOptions PayOptions { get; } = new() { Provider = "fake", TwoStage = true, UnpaidTimeoutMinutes = 30, HighValueThreshold = 5000m };
    public PaymentService Payments => new(Db, Provider, Microsoft.Extensions.Options.Options.Create(PayOptions));
    public OrderStatusService Statuses => new(Db, Payments);
    public DistrictZoneChecker ZoneChecker => new(Db);
    public CheckoutHandler Checkout => new(Db, Current, Payments, Statuses, ZoneChecker, Tokens);
    public IPermissionService RealPermissions => new PermissionService(Db, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
    public IAuditLogger AuditLog => new AuditLogger(Db, Current);

    private CartService Carts => new(Db, Current);
    private AuditLogger Audit => new(Db, Current);

    public RegisterHandler Register => new(Db, Hasher, Tokens, Current, Carts);
    public LoginHandler Login => new(Db, Hasher, Tokens, Current, Audit, Carts, Opts);
    public SendOtpHandler SendOtp => new(Db, Tokens, Sms, Current, Opts);
    public VerifyOtpHandler VerifyOtp => new(Db, Tokens, Current, Carts);
    public VerifyTwoFactorHandler VerifyTwoFactor => new(Db, Tokens, Totp, Protector, Current, Audit, Opts);
    public BeginTwoFactorSetupHandler BeginSetup => new(Db, Current, Totp, Protector, Opts);
    public EnableTwoFactorHandler EnableTwoFactor => new(Db, Current, Totp, Protector, Tokens, Audit);
    public RefreshHandler Refresh => new(Db, Tokens, Current, Opts);
    public ForgotPasswordHandler Forgot => new(Db, Tokens, Email, Opts);
    public VerifyResetCodeHandler VerifyReset => new(Db, Tokens);
    public ResetPasswordHandler Reset => new(Db, Tokens, Hasher, Audit);
    public DeleteAccountHandler DeleteAccount => new(Db, Current, Hasher);

    public async Task<User> AddUser(UserType type, string email, string password = "Password123", string? phone = null)
    {
        var user = User.Create(type, "Тест", email, phone, Hasher.Hash(password));
        Db.Users.Add(user);
        await Db.SaveChangesAsync();
        return user;
    }

    /// <summary>Админ с включённой 2FA. Возвращает пользователя и открытый секрет.</summary>
    public async Task<(User User, string Secret)> AddAdminWithTwoFactor(string email = "admin@x.ru")
    {
        var user = await AddUser(UserType.Admin, email);
        var secret = Totp.GenerateSecret();
        user.BeginTwoFactorSetup(Protector.Protect(secret));
        user.EnableTwoFactor([Tokens.HashToken("AAAABBBB")]);
        await Db.SaveChangesAsync();
        return (user, secret);
    }

    public string CurrentCode(string secret) => TotpService.CodeAt(secret, DateTimeOffset.UtcNow);

    public void Dispose() => Db.Dispose();
}
