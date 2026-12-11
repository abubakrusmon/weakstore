using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;
using Shop.Domain.Carts;
using Shop.Domain.Catalog;
using Shop.Domain.Content;
using Shop.Domain.Delivery;
using Shop.Domain.Marketing;
using Shop.Domain.Notifications;
using Shop.Domain.Reviews;
using Shop.Domain.Settings;
using Shop.Domain.Orders;
using Shop.Domain.Payments;
using Shop.Domain.Users;

namespace Shop.Application.Common;

/// <summary>Обработчик одного сценария (команды или запроса).</summary>
public interface IHandler<in TRequest, TResponse>
{
    Task<Result<TResponse>> Handle(TRequest request, CancellationToken ct);
}

public interface IAppDbContext
{
    DbSet<User> Users { get; }
    DbSet<RoleTemplate> RoleTemplates { get; }
    DbSet<UserRoleTemplate> UserRoleTemplates { get; }
    DbSet<UserPermissionOverride> PermissionOverrides { get; }
    DbSet<AdminRestriction> AdminRestrictions { get; }
    DbSet<ApprovalRequest> ApprovalRequests { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<OtpCode> OtpCodes { get; }
    DbSet<EmailCode> EmailCodes { get; }
    DbSet<PasswordResetToken> PasswordResetTokens { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<AdminNotification> AdminNotifications { get; }

    DbSet<Category> Categories { get; }
    DbSet<Brand> Brands { get; }
    DbSet<Product> Products { get; }
    DbSet<ProductVariant> ProductVariants { get; }
    DbSet<AttributeDefinition> AttributeDefinitions { get; }
    DbSet<ProductAttributeValue> ProductAttributeValues { get; }
    DbSet<ProductCompatibility> ProductCompatibilities { get; }
    DbSet<Warehouse> Warehouses { get; }
    DbSet<Stock> Stocks { get; }
    DbSet<StockMovement> StockMovements { get; }
    DbSet<SerialUnit> SerialUnits { get; }
    DbSet<StockSubscription> StockSubscriptions { get; }
    DbSet<ProductView> ProductViews { get; }

    DbSet<Cart> Carts { get; }
    DbSet<PromoCode> PromoCodes { get; }
    DbSet<PromoUsage> PromoUsages { get; }
    DbSet<Promotion> Promotions { get; }
    DbSet<Favorite> Favorites { get; }
    DbSet<BonusSettings> BonusSettings { get; }
    DbSet<BonusTransaction> BonusTransactions { get; }
    DbSet<Banner> Banners { get; }
    DbSet<Collection> Collections { get; }

    DbSet<Order> Orders { get; }
    DbSet<DeliveryZone> DeliveryZones { get; }
    DbSet<DeliverySlot> DeliverySlots { get; }
    DbSet<Courier> Couriers { get; }
    DbSet<CourierShift> CourierShifts { get; }
    DbSet<DeliveryAttempt> DeliveryAttempts { get; }
    DbSet<Payment> Payments { get; }
    DbSet<PaymentRefund> PaymentRefunds { get; }
    DbSet<IdempotencyRecord> IdempotencyRecords { get; }
    DbSet<Address> Addresses { get; }
    DbSet<OutboxMessage> Outbox { get; }
    DbSet<Review> Reviews { get; }
    DbSet<DeliveryRating> DeliveryRatings { get; }
    DbSet<AppSetting> Settings { get; }
    DbSet<AssignmentDecision> AssignmentDecisions { get; }
    DbSet<DeliveryPhoto> DeliveryPhotos { get; }
    DbSet<CourierScheduleEntry> CourierSchedule { get; }
    DbSet<ChatMessage> ChatMessages { get; }
    DbSet<CourierLocationPoint> CourierLocations { get; }
    DbSet<StaticPage> Pages { get; }
    DbSet<NotificationTemplate> NotificationTemplates { get; }
    DbSet<PushSubscription> PushSubscriptions { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    UserType? Type { get; }
    string? Ip { get; }
    string? UserAgent { get; }
    bool IsAuthenticated { get; }
}

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string hash);
}

public sealed record AccessToken(string Token, DateTime ExpiresAt);

public interface ITokenService
{
    /// <summary>twoFactorVerified: true, если сессия прошла 2FA (claim «tfa»).</summary>
    AccessToken CreateAccessToken(User user, bool twoFactorVerified = false);
    /// <summary>Короткоживущий токен (5 минут) между вводом пароля и вводом кода 2FA.</summary>
    string CreateChallengeToken(Guid userId);
    Guid? ReadChallengeToken(string token);
    string GenerateRefreshToken();
    string HashToken(string token);
    TimeSpan RefreshLifetime { get; }
}

/// <summary>Итоговый набор прав пользователя (шаблоны + разрешения − запреты).</summary>
public sealed record PermissionSnapshot(
    Guid UserId,
    UserType Type,
    bool CanSignIn,
    IReadOnlySet<string> Permissions,
    AdminRestriction? Restriction,
    bool MustChangePassword = false)
{
    public bool IsSuperAdmin => Type == UserType.SuperAdmin;
    public bool Has(string code) => IsSuperAdmin || Permissions.Contains(code);
}

public interface IPermissionService
{
    Task<PermissionSnapshot?> GetAsync(Guid userId, CancellationToken ct = default);
    void Invalidate(Guid userId);
}

public interface IAuditLogger
{
    /// <summary>Добавляет запись в журнал аудита. Сохраняется вместе с остальными изменениями (SaveChanges).</summary>
    void Log(string action, string entity, string? entityId, object? before = null, object? after = null, Guid? userId = null);
}

public interface ISmsSender
{
    Task SendAsync(string phone, string text, CancellationToken ct = default);
}

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string body, CancellationToken ct = default);
}

/// <summary>Push-уведомления. Сейчас заглушка; реальную реализацию (Web Push / FCM) подключают в Infrastructure.</summary>
public interface IPushSender
{
    Task SendAsync(Guid userId, string title, string body, CancellationToken ct = default);
}

/// <summary>Хранилище загруженных картинок.</summary>
public interface IFileStorage
{
    /// <summary>Сохраняет картинку и возвращает URL, по которому она отдаётся.</summary>
    Task<string> SaveProductImageAsync(byte[] content, string extension, CancellationToken ct);
    void DeleteProductImage(string url);
    /// <summary>Фото вручения: закрытое хранилище, по прямой ссылке не отдаётся. Возвращает ключ файла.</summary>
    Task<string> SaveDeliveryPhotoAsync(byte[] content, string extension, CancellationToken ct);
    Task<byte[]?> ReadDeliveryPhotoAsync(string key, CancellationToken ct);
}

public sealed record MaskedCall(string Number, string? Extension, DateTime ExpiresAt);

/// <summary>
/// Подменные номера: звонящий набирает номер сервиса, а настоящий номер собеседника не раскрывается.
/// Реальный провайдер подключается реализацией этого интерфейса в Infrastructure.
/// </summary>
public interface IPhoneMasking
{
    Task<MaskedCall> CreateSessionAsync(Guid orderId, string fromPhone, string toPhone, CancellationToken ct);
}

public sealed record OrderChanged(Guid OrderId, long Number, string Status, string PaymentStatus, DateTime? ArrivedAt,
    Guid UserId, Guid? CourierId, Guid? PreviousCourierId, Guid? ZoneId);
public sealed record CourierMoved(Guid CourierId, double Lat, double Lng, DateTime At, bool Suspicious, IReadOnlyList<Guid> ZoneIds);
public sealed record UserNotification(Guid UserId, string Kind, string Title, string Text, Guid? OrderId);
public sealed record ChatPosted(Guid Id, Guid CourierId, IReadOnlyList<Guid> ZoneIds, bool FromStaff, string Text, DateTime At);
public sealed record RealtimeBatch(IReadOnlyList<OrderChanged> Orders, IReadOnlyList<CourierMoved> Couriers, IReadOnlyList<UserNotification> Notifications)
{
    public IReadOnlyList<ChatPosted> Chat { get; init; } = [];
}

/// <summary>Рассылка событий подключённым клиентам (SignalR). Вызывается после успешного сохранения в базу.</summary>
public interface IRealtimePublisher
{
    Task PublishAsync(RealtimeBatch batch, CancellationToken ct);
}

/// <summary>Доступ пользователей изменился: сбросить кэш прав и разорвать их открытые соединения на всех экземплярах API.</summary>
public interface ISessionRevoker
{
    Task RevokeAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct);
}

public interface ITotpService
{
    string GenerateSecret();
    string BuildUri(string issuer, string account, string secret);
    bool Verify(string secret, string code, DateTime utcNow);
}

/// <summary>Шифрует секреты (например, секрет TOTP) перед записью в БД.</summary>
public interface ISecretProtector
{
    string Protect(string plain);
    string Unprotect(string protectedValue);
}

public sealed class AuthOptions
{
    public const string Section = "Auth";
    /// <summary>Админам и супер-админу без включённой 2FA доступ в панель закрыт (кроме настройки 2FA).</summary>
    public bool RequireTwoFactorForStaff { get; set; } = true;
    /// <summary>Сотрудник с временным паролем ничего не может, пока его не сменит.</summary>
    public bool EnforcePasswordChange { get; set; } = true;
    public int MaxFailedLogins { get; set; } = 10;
    public int LockoutMinutes { get; set; } = 15;
    public int OtpTtlMinutes { get; set; } = 5;
    public int OtpMaxPerHour { get; set; } = 5;
    public int OtpResendSeconds { get; set; } = 60;
    public int EmailCodeTtlMinutes { get; set; } = 10;
    public string Issuer { get; set; } = "WeakStore";
    public string ResetPasswordUrl { get; set; } = "http://localhost:3000/reset-password";
}

public static class PhoneNormalizer
{
    /// <summary>Приводит номер к виду +992XXXXXXXXX (Таджикистан) или +7XXXXXXXXXX (Россия). Возвращает null, если номер некорректен.</summary>
    public static string? Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var digits = new string(input.Where(char.IsDigit).ToArray());
        // Таджикистан: +992 и 9 цифр (допускается ввод без кода страны).
        if (digits.Length == 12 && digits.StartsWith("992")) return "+" + digits;
        if (digits.Length == 9) return "+992" + digits;
        if (digits.Length == 11 && (digits[0] == '8' || digits[0] == '7')) digits = digits[1..];
        else if (digits.Length != 10) return null;
        return digits[0] == '9' || digits[0] is '3' or '4' or '8' ? "+7" + digits : null;
    }
}
