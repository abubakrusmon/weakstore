using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;
using Shop.Domain.Notifications;
using Shop.Domain.Reviews;
using Shop.Domain.Settings;
using Shop.Domain.Access;
using Shop.Domain.Carts;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Content;
using Shop.Domain.Delivery;
using Shop.Domain.Marketing;
using Shop.Domain.Orders;
using Shop.Domain.Payments;
using Shop.Domain.Users;

namespace Shop.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, IRealtimePublisher? realtime = null, ILogger<AppDbContext>? logger = null,
    ISessionRevoker? sessions = null)
    : DbContext(options), IAppDbContext
{
    public DbSet<User> Users => Set<User>();
    public DbSet<RoleTemplate> RoleTemplates => Set<RoleTemplate>();
    public DbSet<UserRoleTemplate> UserRoleTemplates => Set<UserRoleTemplate>();
    public DbSet<UserPermissionOverride> PermissionOverrides => Set<UserPermissionOverride>();
    public DbSet<AdminRestriction> AdminRestrictions => Set<AdminRestriction>();
    public DbSet<ApprovalRequest> ApprovalRequests => Set<ApprovalRequest>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<EmailCode> EmailCodes => Set<EmailCode>();
    public DbSet<AdminNotification> AdminNotifications => Set<AdminNotification>();
    public DbSet<PasswordResetToken> PasswordResetTokens => Set<PasswordResetToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();
    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>();
    public DbSet<ProductAttributeValue> ProductAttributeValues => Set<ProductAttributeValue>();
    public DbSet<ProductCompatibility> ProductCompatibilities => Set<ProductCompatibility>();
    public DbSet<Warehouse> Warehouses => Set<Warehouse>();
    public DbSet<Stock> Stocks => Set<Stock>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<SerialUnit> SerialUnits => Set<SerialUnit>();
    public DbSet<StockSubscription> StockSubscriptions => Set<StockSubscription>();
    public DbSet<ProductView> ProductViews => Set<ProductView>();

    public DbSet<Cart> Carts => Set<Cart>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();
    public DbSet<PromoUsage> PromoUsages => Set<PromoUsage>();
    public DbSet<Promotion> Promotions => Set<Promotion>();
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<BonusSettings> BonusSettings => Set<BonusSettings>();
    public DbSet<BonusTransaction> BonusTransactions => Set<BonusTransaction>();
    public DbSet<Banner> Banners => Set<Banner>();
    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<Order> Orders => Set<Order>();
    public DbSet<DeliveryZone> DeliveryZones => Set<DeliveryZone>();
    public DbSet<DeliverySlot> DeliverySlots => Set<DeliverySlot>();
    public DbSet<Courier> Couriers => Set<Courier>();
    public DbSet<CourierShift> CourierShifts => Set<CourierShift>();
    public DbSet<DeliveryAttempt> DeliveryAttempts => Set<DeliveryAttempt>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentRefund> PaymentRefunds => Set<PaymentRefund>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<Address> Addresses => Set<Address>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<DeliveryRating> DeliveryRatings => Set<DeliveryRating>();
    public DbSet<AppSetting> Settings => Set<AppSetting>();
    public DbSet<AssignmentDecision> AssignmentDecisions => Set<AssignmentDecision>();
    public DbSet<DeliveryPhoto> DeliveryPhotos => Set<DeliveryPhoto>();
    public DbSet<CourierScheduleEntry> CourierSchedule => Set<CourierScheduleEntry>();
    public DbSet<ChatMessage> ChatMessages => Set<ChatMessage>();
    public DbSet<CourierLocationPoint> CourierLocations => Set<CourierLocationPoint>();
    public DbSet<StaticPage> Pages => Set<StaticPage>();
    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    /// <summary>
    /// Все даты хранятся в UTC. Npgsql отвергает DateTime без указания зоны (так приходят даты из строки запроса),
    /// поэтому здесь они помечаются как UTC.
    /// </summary>
    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Local ? v.ToUniversalTime() : DateTime.SpecifyKind(v, DateTimeKind.Utc),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    protected override void ConfigureConventions(ModelConfigurationBuilder builder) =>
        builder.Properties<DateTime>().HaveConversion<UtcConverter>();

    protected override void OnModelCreating(ModelBuilder m)
    {
        m.Entity<OutboxMessage>(b =>
        {
            b.ToTable("outbox_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(64).IsRequired();
            b.Property(x => x.Title).HasMaxLength(300).IsRequired();
            b.Property(x => x.Body).HasMaxLength(2000).IsRequired();
            b.Property(x => x.Address).HasMaxLength(256);
            b.Property(x => x.Error).HasMaxLength(500);
            b.Ignore(x => x.Variables);
            b.HasIndex(x => new { x.SentAt, x.FailedAt, x.SendAfter });
            b.HasIndex(x => new { x.UserId, x.Channel, x.CreatedAt });
        });

        m.Entity<Review>(b =>
        {
            b.ToTable("reviews");
            b.HasKey(x => x.Id);
            b.Property(x => x.Text).HasMaxLength(2000);
            b.Property(x => x.RejectReason).HasMaxLength(500);
            b.HasIndex(x => new { x.UserId, x.ProductId }).IsUnique();
            b.HasIndex(x => new { x.ProductId, x.Status });
            b.HasIndex(x => new { x.Status, x.CreatedAt });
        });

        m.Entity<DeliveryRating>(b =>
        {
            b.ToTable("delivery_ratings");
            b.HasKey(x => x.Id);
            b.Property(x => x.Comment).HasMaxLength(1000);
            b.HasIndex(x => x.OrderId).IsUnique();
            b.HasIndex(x => x.CourierId);
        });

        m.Entity<AppSetting>(b =>
        {
            b.ToTable("app_settings");
            b.HasKey(x => x.Key);
            b.Property(x => x.Key).HasMaxLength(100);
            b.Property(x => x.Value).HasMaxLength(500).IsRequired();
        });

        // ---------- Доступ ----------
        m.Entity<User>(b =>
        {
            b.ToTable("users");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Email).HasMaxLength(256);
            b.Property(x => x.Phone).HasMaxLength(32);
            b.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            b.Property(x => x.TwoFactorSecret).HasMaxLength(512);
            b.HasIndex(x => x.Email).IsUnique().HasFilter("\"Email\" IS NOT NULL");
            b.HasIndex(x => x.Phone).IsUnique().HasFilter("\"Phone\" IS NOT NULL");
            b.HasIndex(x => x.Type);
            b.HasOne(x => x.Restriction).WithOne().HasForeignKey<AdminRestriction>(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.RoleTemplates).WithOne().HasForeignKey(r => r.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.PermissionOverrides).WithOne().HasForeignKey(o => o.UserId).OnDelete(DeleteBehavior.Cascade);
            b.Navigation(x => x.RoleTemplates).UsePropertyAccessMode(PropertyAccessMode.Property);
            b.Navigation(x => x.PermissionOverrides).UsePropertyAccessMode(PropertyAccessMode.Property);
        });

        m.Entity<AdminRestriction>(b =>
        {
            b.ToTable("admin_restrictions");
            b.HasKey(x => x.UserId);
        });

        m.Entity<RoleTemplate>(b =>
        {
            b.ToTable("role_templates");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(100).IsRequired();
            b.HasIndex(x => x.Name).IsUnique();
        });

        m.Entity<UserRoleTemplate>(b =>
        {
            b.ToTable("user_role_templates");
            b.HasKey(x => new { x.UserId, x.RoleTemplateId });
            b.HasOne(x => x.RoleTemplate).WithMany().HasForeignKey(x => x.RoleTemplateId).OnDelete(DeleteBehavior.Restrict);
        });

        m.Entity<UserPermissionOverride>(b =>
        {
            b.ToTable("user_permission_overrides");
            b.HasKey(x => new { x.UserId, x.PermissionCode });
            b.Property(x => x.PermissionCode).HasMaxLength(100);
        });

        m.Entity<ApprovalRequest>(b =>
        {
            b.ToTable("approval_requests");
            b.HasKey(x => x.Id);
            b.Property(x => x.Action).HasMaxLength(100).IsRequired();
            b.Property(x => x.PayloadJson).HasColumnType("jsonb");
            b.HasIndex(x => new { x.Status, x.CreatedAt });
        });

        m.Entity<RefreshToken>(b =>
        {
            b.ToTable("refresh_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => x.UserId);
        });

        m.Entity<AdminNotification>(b =>
        {
            b.ToTable("admin_notifications");
            b.HasKey(x => x.Id);
            b.Property(x => x.Kind).HasMaxLength(64).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Text).HasMaxLength(2000).IsRequired();
            b.HasIndex(x => new { x.UserId, x.ReadAt, x.CreatedAt });
        });

        m.Entity<EmailCode>(b =>
        {
            b.ToTable("email_codes");
            b.HasKey(x => x.Id);
            b.Property(x => x.Email).HasMaxLength(200).IsRequired();
            b.Property(x => x.CodeHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

        m.Entity<OtpCode>(b =>
        {
            b.ToTable("otp_codes");
            b.HasKey(x => x.Id);
            b.Property(x => x.Phone).HasMaxLength(32).IsRequired();
            b.Property(x => x.CodeHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => new { x.Phone, x.CreatedAt });
        });

        m.Entity<PasswordResetToken>(b =>
        {
            b.ToTable("password_reset_tokens");
            b.HasKey(x => x.Id);
            b.Property(x => x.TokenHash).HasMaxLength(128).IsRequired();
            b.HasIndex(x => x.TokenHash).IsUnique();
            b.HasIndex(x => x.UserId);
        });

        m.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Action).HasMaxLength(100).IsRequired();
            b.Property(x => x.Entity).HasMaxLength(100).IsRequired();
            b.Property(x => x.Before).HasColumnType("jsonb");
            b.Property(x => x.After).HasColumnType("jsonb");
            b.HasIndex(x => x.CreatedAt);
            b.HasIndex(x => x.UserId);
        });

        // ---------- Каталог и склад ----------
        m.Entity<Category>(b =>
        {
            b.ToTable("categories");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Slug).HasMaxLength(200).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
            b.HasIndex(x => x.ParentId);
        });

        m.Entity<Brand>(b => { b.ToTable("brands"); b.HasKey(x => x.Id); b.Property(x => x.Name).HasMaxLength(200).IsRequired(); });

        m.Entity<Product>(b =>
        {
            b.ToTable("products");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(300).IsRequired();
            b.Property(x => x.Slug).HasMaxLength(300).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
            b.HasIndex(x => new { x.CategoryId, x.Status });
            b.HasMany(x => x.Variants).WithOne().HasForeignKey(v => v.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<ProductVariant>(b =>
        {
            b.ToTable("product_variants");
            b.HasKey(x => x.Id);
            b.Property(x => x.Sku).HasMaxLength(100).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Price).HasPrecision(12, 2);
            b.Property(x => x.OldPrice).HasPrecision(12, 2);
            b.HasIndex(x => x.Sku).IsUnique();
            b.Property(x => x.OptionsJson).HasColumnType("jsonb");
            b.Ignore(x => x.Options);
        });

        m.Entity<AttributeDefinition>(b =>
        {
            b.ToTable("attribute_definitions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(60).IsRequired();
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Unit).HasMaxLength(30);
            b.HasIndex(x => new { x.CategoryId, x.Code }).IsUnique();
        });

        m.Entity<ProductAttributeValue>(b =>
        {
            b.ToTable("product_attribute_values");
            b.HasKey(x => new { x.ProductId, x.AttributeId });
            b.Property(x => x.Value).HasMaxLength(500).IsRequired();
            b.HasIndex(x => new { x.AttributeId, x.Value });
        });

        m.Entity<ProductCompatibility>(b =>
        {
            b.ToTable("product_compatibilities");
            b.HasKey(x => new { x.AccessoryId, x.ModelId });
            b.HasIndex(x => x.ModelId);
        });

        m.Entity<Warehouse>(b => { b.ToTable("warehouses"); b.HasKey(x => x.Id); b.Property(x => x.Name).HasMaxLength(200).IsRequired(); });

        m.Entity<Stock>(b =>
        {
            b.ToTable("stocks");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.VariantId, x.WarehouseId }).IsUnique();
            // Оптимистичная блокировка: два одновременных заказа не смогут зарезервировать один и тот же остаток.
            b.Property<uint>("xmin").IsRowVersion();
        });

        m.Entity<StockMovement>(b =>
        {
            b.ToTable("stock_movements");
            b.HasKey(x => x.Id);
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Reason).HasMaxLength(500);
            b.HasIndex(x => new { x.VariantId, x.CreatedAt });
            b.HasIndex(x => new { x.WarehouseId, x.CreatedAt });
        });

        m.Entity<SerialUnit>(b =>
        {
            b.ToTable("serial_units");
            b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasMaxLength(32).IsRequired();
            b.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.VariantId, x.WarehouseId, x.Status });
            b.HasIndex(x => x.OrderId);
        });

        m.Entity<ProductView>(b =>
        {
            b.ToTable("product_views");
            b.HasKey(x => x.Id);
            b.Property(x => x.SessionKey).HasMaxLength(32).IsRequired();
            b.HasIndex(x => new { x.ProductId, x.SessionKey, x.Day }).IsUnique();
            b.HasIndex(x => x.Day);
            b.HasOne<Product>().WithMany().HasForeignKey(x => x.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<StockSubscription>(b =>
        {
            b.ToTable("stock_subscriptions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Email).HasMaxLength(200).IsRequired();
            b.HasIndex(x => new { x.VariantId, x.Email }).IsUnique();
        });

        // ---------- Корзина и маркетинг ----------
        m.Entity<Cart>(b =>
        {
            b.ToTable("carts");
            b.HasKey(x => x.Id);
            b.Property(x => x.GuestToken).HasMaxLength(64);
            b.Property(x => x.PromoCode).HasMaxLength(64);
            b.HasIndex(x => x.UserId).IsUnique().HasFilter("\"UserId\" IS NOT NULL");
            b.HasIndex(x => x.GuestToken).IsUnique().HasFilter("\"GuestToken\" IS NOT NULL");
            b.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.CartId).OnDelete(DeleteBehavior.Cascade);
        });
        m.Entity<CartItem>(b => { b.ToTable("cart_items"); b.HasKey(x => new { x.CartId, x.VariantId }); });

        m.Entity<PromoCode>(b =>
        {
            b.ToTable("promo_codes");
            b.HasKey(x => x.Id);
            b.Property(x => x.Code).HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Value).HasPrecision(12, 2);
            b.Property(x => x.MinOrderAmount).HasPrecision(12, 2);
            b.Property(x => x.MaxDiscountAmount).HasPrecision(12, 2);
        });

        m.Entity<PromoUsage>(b =>
        {
            b.ToTable("promo_usages");
            b.HasKey(x => new { x.PromoCodeId, x.OrderId });
            b.HasIndex(x => new { x.PromoCodeId, x.UserId });
            b.Property(x => x.Discount).HasPrecision(12, 2);
        });

        m.Entity<Promotion>(b =>
        {
            b.ToTable("promotions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.Percent).HasPrecision(5, 2);
        });

        m.Entity<Favorite>(b =>
        {
            b.ToTable("favorites");
            b.HasKey(x => new { x.UserId, x.ProductId });
            b.Property(x => x.PriceWhenAdded).HasPrecision(12, 2);
        });

        m.Entity<BonusSettings>(b =>
        {
            b.ToTable("bonus_settings");
            b.HasKey(x => x.Id);
            b.Property(x => x.AccrualPercent).HasPrecision(5, 2);
            b.Property(x => x.MaxSpendPercent).HasPrecision(5, 2);
        });

        m.Entity<BonusTransaction>(b =>
        {
            b.ToTable("bonus_transactions");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.UserId, x.CreatedAt });
            b.HasIndex(x => x.OrderId);
            b.Property(x => x.Type).HasConversion<string>().HasMaxLength(20);
            b.Property(x => x.Comment).HasMaxLength(300);
        });

        m.Entity<Banner>(b =>
        {
            b.ToTable("banners");
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.ImageUrl).HasMaxLength(1000).IsRequired();
            b.Property(x => x.LinkUrl).HasMaxLength(1000);
        });

        m.Entity<Collection>(b =>
        {
            b.ToTable("collections");
            b.HasKey(x => x.Id);
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Slug).HasMaxLength(100).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
        });

        // ---------- Заказы ----------
        m.HasSequence<long>("order_number_seq").StartsAt(1000);

        m.Entity<Order>(b =>
        {
            b.ToTable("orders");
            b.HasKey(x => x.Id);
            b.Property(x => x.Number).HasDefaultValueSql("nextval('order_number_seq')").ValueGeneratedOnAdd();
            b.HasIndex(x => x.Number).IsUnique();
            b.HasIndex(x => new { x.UserId, x.CreatedAt });
            b.HasIndex(x => new { x.CourierId, x.Status });
            b.HasIndex(x => new { x.Status, x.CreatedAt });
            b.Property(x => x.ContactName).HasMaxLength(200).IsRequired();
            b.Property(x => x.ContactPhone).HasMaxLength(32).IsRequired();
            b.Property(x => x.DeliveryCode).HasMaxLength(8).IsRequired();
            b.Property(x => x.CollectedAmount).HasPrecision(12, 2);
            b.Property(x => x.Version).IsConcurrencyToken();
            b.HasIndex(x => x.DeliveredAt);
            foreach (var p in new[] { nameof(Order.Subtotal), nameof(Order.Discount), nameof(Order.DeliveryPrice), nameof(Order.Total), nameof(Order.RefundedAmount) })
                b.Property(p).HasPrecision(12, 2);
            b.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.OrderId).OnDelete(DeleteBehavior.Cascade);
            b.HasMany(x => x.History).WithOne().HasForeignKey(h => h.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<OrderItem>(b =>
        {
            b.ToTable("order_items");
            b.HasKey(x => x.Id);
            b.Property(x => x.UnitPrice).HasPrecision(12, 2);
            b.Property(x => x.Sku).HasMaxLength(100);
            b.Property(x => x.NameSnapshot).HasMaxLength(500);
        });

        m.Entity<OrderStatusHistory>(b => { b.ToTable("order_status_history"); b.HasKey(x => x.Id); b.HasIndex(x => x.OrderId); });

        // ---------- Доставка и оплата ----------
        m.Entity<DeliveryZone>(b =>
        {
            b.ToTable("delivery_zones");
            b.HasKey(x => x.Id);
            b.Property(x => x.Name).HasMaxLength(200).IsRequired();
            b.Property(x => x.PolygonGeoJson).HasColumnType("jsonb");
            b.Property(x => x.Price).HasPrecision(12, 2);
            b.Property(x => x.FreeFrom).HasPrecision(12, 2);
            b.Property(x => x.MinOrderAmount).HasPrecision(12, 2);
        });

        m.Entity<DeliverySlot>(b =>
        {
            b.ToTable("delivery_slots");
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.ZoneId, x.Date, x.From }).IsUnique();
        });

        m.Entity<Courier>(b =>
        {
            b.ToTable("couriers");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.Property(x => x.Rating).HasPrecision(3, 2);
            b.HasOne<User>().WithOne().HasForeignKey<Courier>(c => c.Id).OnDelete(DeleteBehavior.Cascade);
        });

        m.Entity<CourierShift>(b =>
        {
            b.ToTable("courier_shifts");
            b.HasKey(x => x.Id);
            b.Property(x => x.CashCollected).HasPrecision(12, 2);
            b.Property(x => x.CashHandedOver).HasPrecision(12, 2);
            b.Property(x => x.CardCollected).HasPrecision(12, 2);
            b.HasIndex(x => new { x.CourierId, x.EndedAt });
        });

        m.Entity<DeliveryAttempt>(b =>
        {
            b.ToTable("delivery_attempts");
            b.HasKey(x => x.Id);
            b.Property(x => x.Earning).HasPrecision(12, 2);
            b.HasIndex(x => new { x.CourierId, x.CreatedAt });
        });

        m.Entity<Payment>(b =>
        {
            b.ToTable("payments");
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(12, 2);
            b.Property(x => x.CapturedAmount).HasPrecision(12, 2);
            b.Property(x => x.RefundedAmount).HasPrecision(12, 2);
            b.Property(x => x.Provider).HasMaxLength(50);
            b.Property(x => x.ProviderPaymentId).HasMaxLength(200);
            b.HasIndex(x => x.OrderId);
            b.HasIndex(x => new { x.State, x.CreatedAt });
        });

        m.Entity<PaymentRefund>(b =>
        {
            b.ToTable("payment_refunds");
            b.HasKey(x => x.Id);
            b.Property(x => x.Amount).HasPrecision(12, 2);
            b.Property(x => x.Reason).HasMaxLength(500).IsRequired();
            b.Property(x => x.ActorRole).HasMaxLength(30).IsRequired();
            b.Property(x => x.ProviderRefundId).HasMaxLength(200);
            b.Property(x => x.Error).HasMaxLength(500);
            b.HasIndex(x => x.OrderId);
            b.HasIndex(x => x.PaymentId);
        });

        m.Entity<IdempotencyRecord>(b =>
        {
            b.ToTable("idempotency_records");
            b.HasKey(x => x.Id);
            b.Property(x => x.Key).HasMaxLength(100).IsRequired();
            b.Property(x => x.RequestHash).HasMaxLength(64).IsRequired();
            b.HasIndex(x => new { x.UserId, x.Key }).IsUnique();
        });

        m.Entity<Address>(b => { b.ToTable("addresses"); b.HasKey(x => x.Id); b.HasIndex(x => x.UserId); });

        m.Entity<AssignmentDecision>(b =>
        {
            b.ToTable("assignment_decisions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Summary).HasMaxLength(500).IsRequired();
            b.Property(x => x.Details).HasColumnType("jsonb");
            b.HasIndex(x => x.CreatedAt);
            b.HasIndex(x => new { x.OrderId, x.CreatedAt });
        });

        m.Entity<DeliveryPhoto>(b =>
        {
            b.ToTable("delivery_photos");
            b.HasKey(x => x.Id);
            b.Property(x => x.FileKey).HasMaxLength(100).IsRequired();
            b.Property(x => x.ContentType).HasMaxLength(50).IsRequired();
            b.HasIndex(x => x.OrderId);
        });

        m.Entity<CourierScheduleEntry>(b =>
        {
            b.ToTable("courier_schedule");
            b.HasKey(x => x.Id);
            b.Property(x => x.Note).HasMaxLength(300);
            b.HasIndex(x => new { x.CourierId, x.Date });
        });

        m.Entity<ChatMessage>(b =>
        {
            b.ToTable("chat_messages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Text).HasMaxLength(ChatMessage.MaxLength).IsRequired();
            b.HasIndex(x => new { x.CourierId, x.CreatedAt });
        });

        m.Entity<CourierLocationPoint>(b =>
        {
            b.ToTable("courier_location_points");
            b.HasKey(x => x.Id);
            b.Property(x => x.Reason).HasMaxLength(30);
            b.HasIndex(x => new { x.CourierId, x.At });
            b.HasIndex(x => x.At);
        });

        m.Entity<StaticPage>(b =>
        {
            b.ToTable("static_pages");
            b.HasKey(x => x.Id);
            b.Property(x => x.Slug).HasMaxLength(100).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.HasIndex(x => x.Slug).IsUnique();
        });

        m.Entity<NotificationTemplate>(b =>
        {
            b.ToTable("notification_templates");
            b.HasKey(x => x.Id);
            b.Property(x => x.Key).HasMaxLength(64).IsRequired();
            b.Property(x => x.Title).HasMaxLength(200).IsRequired();
            b.Property(x => x.Body).HasMaxLength(1500).IsRequired();
            b.HasIndex(x => new { x.Key, x.Channel }).IsUnique();
        });

        m.Entity<PushSubscription>(b =>
        {
            b.ToTable("push_subscriptions");
            b.HasKey(x => x.Id);
            b.Property(x => x.Endpoint).HasMaxLength(1000).IsRequired();
            b.Property(x => x.P256dh).HasMaxLength(200).IsRequired();
            b.Property(x => x.Auth).HasMaxLength(100).IsRequired();
            b.Property(x => x.UserAgent).HasMaxLength(300);
            b.HasIndex(x => x.Endpoint).IsUnique();
            b.HasIndex(x => x.UserId);
        });

        // Все ключи Guid генерируются в коде (Guid v7), а не базой.
        foreach (var entity in m.Model.GetEntityTypes())
        {
            var idProp = entity.FindProperty("Id");
            if (idProp is not null && idProp.ClrType == typeof(Guid)) idProp.ValueGenerated = Microsoft.EntityFrameworkCore.Metadata.ValueGenerated.Never;
        }

        // enum → строки: читаемо в БД
        foreach (var entity in m.Model.GetEntityTypes())
            foreach (var prop in entity.GetProperties().Where(p => p.ClrType.IsEnum))
                prop.SetProviderClrType(typeof(string));
    }

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        // Журнал аудита только добавляется: изменение и удаление запрещены.
        var tampered = ChangeTracker.Entries<AuditLog>().Any(e => e.State is EntityState.Modified or EntityState.Deleted);
        if (tampered) throw new InvalidOperationException("Записи журнала аудита нельзя изменять или удалять.");

        await ApplyTemplatesAsync(ct);

        var revoked = sessions is null ? [] : await CollectRevokedAsync(ct);
        var pending = realtime is null ? null : CollectRealtime();
        var saved = await base.SaveChangesAsync(ct);
        if (revoked.Count > 0) await RevokeAsync(revoked, ct);
        if (pending is not null) await PublishAsync(pending, ct);
        return saved;
    }

    /// <summary>Чей доступ меняется этим сохранением: блокировка, удаление, смена пароля, прав, ролей или ограничений.</summary>
    private async Task<HashSet<Guid>> CollectRevokedAsync(CancellationToken ct)
    {
        var ids = new HashSet<Guid>();
        foreach (var e in ChangeTracker.Entries<User>().Where(e => e.State == EntityState.Modified))
            if ((e.Property(u => u.IsBlocked).IsModified && e.Entity.IsBlocked)
                || (e.Property(u => u.DeletedAt).IsModified && e.Entity.DeletedAt != null)
                || e.Property(u => u.PasswordHash).IsModified)
                ids.Add(e.Entity.Id);

        static bool Changed(EntityState s) => s is EntityState.Added or EntityState.Modified or EntityState.Deleted;
        ids.UnionWith(ChangeTracker.Entries<UserPermissionOverride>().Where(e => Changed(e.State)).Select(e => e.Entity.UserId));
        ids.UnionWith(ChangeTracker.Entries<UserRoleTemplate>().Where(e => Changed(e.State)).Select(e => e.Entity.UserId));
        ids.UnionWith(ChangeTracker.Entries<AdminRestriction>().Where(e => Changed(e.State)).Select(e => e.Entity.UserId));

        var roles = ChangeTracker.Entries<RoleTemplate>().Where(e => e.State is EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.Id).ToList();
        if (roles.Count > 0)
            ids.UnionWith(await Set<UserRoleTemplate>().Where(r => roles.Contains(r.RoleTemplateId)).Select(r => r.UserId).ToListAsync(ct));
        return ids;
    }

    private async Task RevokeAsync(HashSet<Guid> userIds, CancellationToken ct)
    {
        // Данные уже сохранены: сбой рассылки не должен превращать успешную операцию в ошибку.
        try { await sessions!.RevokeAsync(userIds, ct); }
        catch (Exception ex) { logger?.LogError(ex, "Не удалось разорвать соединения после изменения доступа"); }
    }

    /// <summary>Свои тексты уведомлений (из админки) подставляются в новые сообщения очереди.</summary>
    private async Task ApplyTemplatesAsync(CancellationToken ct)
    {
        var messages = ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added && e.Entity.Variables != null).Select(e => e.Entity).ToList();
        if (messages.Count == 0) return;
        var keys = messages.Select(m => m.Kind).Distinct().ToList();
        var templates = await NotificationTemplates.AsNoTracking().Where(t => keys.Contains(t.Key)).ToListAsync(ct);
        foreach (var message in messages)
        {
            var template = templates.FirstOrDefault(t => t.Key == message.Kind && t.Channel == message.Channel);
            if (template is not null)
                message.ApplyText(TemplateText.Render(template.Title, message.Variables!), TemplateText.Render(template.Body, message.Variables!));
        }
    }

    private sealed record Pending(List<(Order Order, Guid? PreviousCourier)> Orders, List<Courier> Couriers,
        List<OutboxMessage> Push, List<AdminNotification> Staff, List<ChatMessage> Chat);

    /// <summary>Что изменилось и интересно подключённым клиентам. Читается до сохранения, отправляется после.</summary>
    private Pending CollectRealtime()
    {
        var orders = ChangeTracker.Entries<Order>()
            .Where(e => e.State == EntityState.Added || (e.State == EntityState.Modified
                && (e.Property(o => o.Status).IsModified || e.Property(o => o.CourierId).IsModified || e.Property(o => o.ArrivedAt).IsModified)))
            .Select(e => (e.Entity, e.State == EntityState.Modified ? e.Property(o => o.CourierId).OriginalValue : null))
            .ToList();
        var couriers = ChangeTracker.Entries<Courier>()
            .Where(e => e.State == EntityState.Modified && e.Property(c => c.LocationUpdatedAt).IsModified)
            .Select(e => e.Entity).ToList();
        var push = ChangeTracker.Entries<OutboxMessage>()
            .Where(e => e.State == EntityState.Added && e.Entity.Channel == NotificationChannel.Push)
            .Select(e => e.Entity).ToList();
        var staff = ChangeTracker.Entries<AdminNotification>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        var chat = ChangeTracker.Entries<ChatMessage>().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        return new Pending(orders, couriers, push, staff, chat);
    }

    private async Task PublishAsync(Pending p, CancellationToken ct)
    {
        if (p.Orders.Count == 0 && p.Couriers.Count == 0 && p.Push.Count == 0 && p.Staff.Count == 0 && p.Chat.Count == 0) return;
        try
        {
            var notifications = p.Push.Where(m => m.UserId != null)
                .Select(m => new UserNotification(m.UserId!.Value, m.Kind, m.Title, m.Body, m.OrderId)).ToList();
            // Сотрудникам «в панели»: те, кому одновременно ушёл push, не получают событие дважды.
            notifications.AddRange(p.Staff.Where(s => !notifications.Any(n => n.UserId == s.UserId && n.Kind == s.Kind))
                .Select(s => new UserNotification(s.UserId, s.Kind, s.Title, s.Text, null)));

            var orderIds = notifications.Where(n => n.OrderId != null).Select(n => n.OrderId!.Value).Distinct().ToList();
            if (orderIds.Count > 0)
            {
                var numbers = await Orders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Number, ct);
                string Fill(string text, Guid? id) => id is { } i && numbers.TryGetValue(i, out var n) ? text.Replace("{number}", n.ToString()) : text;
                notifications = notifications.Select(n => n with { Title = Fill(n.Title, n.OrderId), Text = Fill(n.Text, n.OrderId) }).ToList();
            }

            var chatCouriers = p.Chat.Select(m => m.CourierId).Distinct().ToList();
            var chatZones = chatCouriers.Count == 0 ? [] : await Couriers.AsNoTracking().Where(c => chatCouriers.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.ZoneIds, ct);

            await realtime!.PublishAsync(new RealtimeBatch(
                p.Orders.Select(x => new OrderChanged(x.Order.Id, x.Order.Number, x.Order.Status.ToString(), x.Order.PaymentStatus.ToString(),
                    x.Order.ArrivedAt, x.Order.UserId, x.Order.CourierId, x.PreviousCourier, x.Order.DeliveryZoneId)).ToList(),
                p.Couriers.Where(c => c.CurrentLat != null && c.CurrentLng != null)
                    .Select(c => new CourierMoved(c.Id, c.CurrentLat!.Value, c.CurrentLng!.Value, c.LocationUpdatedAt ?? DateTime.UtcNow,
                        c.LocationSuspicious, c.ZoneIds)).ToList(),
                notifications)
            {
                Chat = p.Chat.Select(m => new ChatPosted(m.Id, m.CourierId,
                    chatZones.TryGetValue(m.CourierId, out var zones) ? zones : [], m.FromStaff, m.Text, m.CreatedAt)).ToList()
            }, ct);
        }
        catch (Exception ex)
        {
            // Данные уже сохранены: сбой рассылки не должен превращать успешный запрос в ошибку.
            logger?.LogWarning(ex, "Не удалось разослать события в реальном времени");
        }
    }
}
