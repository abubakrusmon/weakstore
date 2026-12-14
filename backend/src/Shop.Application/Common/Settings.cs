using System.Globalization;
using Microsoft.EntityFrameworkCore;

namespace Shop.Application.Common;

/// <summary>Время магазина без перехода на летнее время (по умолчанию Душанбе, UTC+5; конфиг Store:UtcOffsetHours). В базе всё хранится в UTC.</summary>
public static class StoreTime
{
    public static TimeSpan Offset { get; private set; } = TimeSpan.FromHours(5);

    /// <summary>Вызывается один раз при запуске, до первого запроса.</summary>
    public static void Configure(double utcOffsetHours)
    {
        if (utcOffsetHours is < -12 or > 14) throw new InvalidOperationException("Store:UtcOffsetHours: от -12 до 14.");
        Offset = TimeSpan.FromHours(utcOffsetHours);
    }

    public static DateTime SlotToUtc(DateOnly date, TimeOnly time) => DateTime.SpecifyKind(date.ToDateTime(time) - Offset, DateTimeKind.Utc);
    public static DateOnly DateOf(DateTime utc) => DateOnly.FromDateTime(utc + Offset);
    public static DateOnly Today => DateOf(DateTime.UtcNow);
    /// <summary>Начало суток магазина в UTC.</summary>
    public static DateTime StartOfDayUtc(DateOnly date) => SlotToUtc(date, TimeOnly.MinValue);

    /// <summary>
    /// Период из строки запроса. «from»/«to» без времени — это целые дни магазина («to» включительно).
    /// Возвращает полуинтервал [From, To) в UTC.
    /// </summary>
    public static (DateTime From, DateTime To) Range(DateTime? from, DateTime? to, int defaultDays = 1)
    {
        static bool DateOnlyValue(DateTime d) => d.Kind == DateTimeKind.Unspecified && d.TimeOfDay == TimeSpan.Zero;
        static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : DateTime.SpecifyKind(d, DateTimeKind.Utc);

        var end = to is null ? StartOfDayUtc(Today.AddDays(1))
            : DateOnlyValue(to.Value) ? StartOfDayUtc(DateOnly.FromDateTime(to.Value).AddDays(1))
            : Utc(to.Value).AddTicks(1);
        var start = from is null ? StartOfDayUtc(DateOf(end.AddTicks(-1)).AddDays(1 - defaultDays))
            : DateOnlyValue(from.Value) ? StartOfDayUtc(DateOnly.FromDateTime(from.Value))
            : Utc(from.Value);
        return (start, end);
    }
}

public sealed record SettingDefinition(string Key, string Title, decimal? DefaultNumber, string? DefaultText, decimal Min = 0, decimal Max = 0, IReadOnlyList<string>? Allowed = null)
{
    public bool IsNumber => DefaultNumber is not null;
}

/// <summary>Все настройки, которые супер-админ может менять. Каждая из них реально используется системой.</summary>
public static class SettingKeys
{
    public const string CourierRatePerOrder = "courier.rate_per_order";
    public const string CourierRatePerFailed = "courier.rate_per_failed";
    public const string CourierAcceptTimeoutMinutes = "courier.accept_timeout_minutes";
    public const string OnTimeGraceMinutes = "delivery.on_time_grace_minutes";
    public const string AbandonedCartHours = "carts.abandoned_after_hours";
    public const string UnpaidTimeoutMinutes = "payments.unpaid_timeout_minutes";
    public const string HighValueThreshold = "payments.high_value_threshold";
    public const string CompanyName = "store.company_name";
    public const string ContactPhone = "store.contact_phone";
    public const string ContactEmail = "store.contact_email";
    public const string City = "store.city";
    public const string PickupAddress = "store.pickup_address";
    public const string WorkingHours = "store.working_hours";
    public const string DefaultCompanyName = "WeakStore";
    public const string DefaultCity = "Душанбе";
    public const string CommissionPercent = "payments.commission_percent";
    public const string TerminalCommissionPercent = "payments.terminal_commission_percent";
    public const string AutoAssignEnabled = "delivery.auto_assign_enabled";
    public const string AutoAssignMaxOrders = "delivery.auto_assign_max_orders";
    public const string LocationTtlMinutes = "delivery.location_ttl_minutes";
    public const string OnFootMaxKm = "delivery.on_foot_max_km";
    public const string BicycleMaxKm = "delivery.bicycle_max_km";
    public const string OnFootMaxKg = "delivery.on_foot_max_kg";
    public const string BicycleMaxKg = "delivery.bicycle_max_kg";
    public const string Maintenance = "system.maintenance";
    public const string PhotoRequiredMode = "delivery.photo_required_mode";
    public const string MaintenanceMessage = "system.maintenance_message";
    public const string DefaultMaintenanceMessage = "Ведутся технические работы. Загляните чуть позже.";

    public static readonly IReadOnlyList<SettingDefinition> All =
    [
        new(CourierRatePerOrder, "Оплата курьеру за доставленный заказ, сомони", 20, null, 0, 10000),
        new(CourierRatePerFailed, "Оплата курьеру за недоставку, сомони", 0, null, 0, 10000),
        new(CourierAcceptTimeoutMinutes, "Через сколько минут непринятый заказ считается проблемным", 10, null, 1, 1440),
        new(OnTimeGraceMinutes, "Допустимое опоздание, чтобы доставка считалась вовремя, минут", 0, null, 0, 600),
        new(AbandonedCartHours, "Напоминать о брошенной корзине через, часов", 24, null, 1, 720),
        // Пока два следующих не заданы здесь, действуют значения из конфигурации (секция Payments).
        new(UnpaidTimeoutMinutes, "Автоотмена неоплаченного онлайн-заказа через, минут", 30, null, 1, 1440),
        new(HighValueThreshold, "Порог дорогого заказа, сомони", 5000, null, 0, 1000000000),
        new(CompanyName, "Название компании", null, DefaultCompanyName),
        new(City, "Город магазина (показывается на сайте)", null, DefaultCity),
        new(PickupAddress, "Адрес магазина и самовывоза", null, ""),
        new(WorkingHours, "Часы работы", null, ""),
        new(ContactPhone, "Телефон для клиентов", null, ""),
        new(ContactEmail, "Email для клиентов", null, ""),
        new(CommissionPercent, "Комиссия за онлайн-оплату, % (для финансового отчёта)", 0, null, 0, 100),
        new(TerminalCommissionPercent, "Комиссия терминала курьера, % (для финансового отчёта)", 0, null, 0, 100),
        new(AutoAssignEnabled, "Автоназначение заказов курьерам (1 — включено, 0 — выключено)", 0, null, 0, 1),
        new(AutoAssignMaxOrders, "Автоназначение: не больше активных заказов у одного курьера", 3, null, 1, 20),
        new(LocationTtlMinutes, "Геопозиция курьера считается свежей, минут", 10, null, 1, 240),
        new(OnFootMaxKm, "Пеший курьер: не дальше, км", 2, null, 0.1m, 100),
        new(BicycleMaxKm, "Курьер на велосипеде: не дальше, км", 7, null, 0.1m, 100),
        new(OnFootMaxKg, "Пеший курьер: вес заказа не больше, кг", 5, null, 0.1m, 100),
        new(BicycleMaxKg, "Курьер на велосипеде: вес заказа не больше, кг", 10, null, 0.1m, 100),
        new(Maintenance, "Режим обслуживания (1 — магазин закрыт для покупателей, 0 — работает)", 0, null, 0, 1),
        new(MaintenanceMessage, "Режим обслуживания: что показать покупателям", null, DefaultMaintenanceMessage),
        new(PhotoRequiredMode, "Фото вручения: never — не требуется, failed_only — при недоставке и без передачи в руки, always — всегда",
            null, "failed_only", Allowed: ["never", "failed_only", "always"]),
    ];
}

public static class SettingsReader
{
    /// <summary>Значение настройки из базы; если не задано — fallback, а без него значение по умолчанию.</summary>
    public static async Task<decimal> NumberAsync(this IAppDbContext db, string key, CancellationToken ct, decimal? fallback = null)
    {
        var stored = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).FirstOrDefaultAsync(ct);
        return stored is not null && decimal.TryParse(stored, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
            ? value
            : fallback ?? SettingKeys.All.First(d => d.Key == key).DefaultNumber ?? 0;
    }
}
