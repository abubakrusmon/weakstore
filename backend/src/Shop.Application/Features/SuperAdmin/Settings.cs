using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Orders;

namespace Shop.Application.Features.SuperAdmin;

public sealed record SettingDto(string Key, string Title, string Type, string Value, bool IsDefault, DateTime? UpdatedAt);

internal static class SettingsView
{
    public static async Task<IReadOnlyList<SettingDto>> LoadAsync(IAppDbContext db, PaymentOptions payments, CancellationToken ct)
    {
        var stored = await db.Settings.AsNoTracking().ToDictionaryAsync(s => s.Key, ct);
        return SettingKeys.All.Select(d =>
        {
            var row = stored.GetValueOrDefault(d.Key);
            var fallback = d.Key switch
            {
                SettingKeys.UnpaidTimeoutMinutes => payments.UnpaidTimeoutMinutes.ToString(CultureInfo.InvariantCulture),
                SettingKeys.HighValueThreshold => payments.HighValueThreshold.ToString(CultureInfo.InvariantCulture),
                _ => d.IsNumber ? d.DefaultNumber!.Value.ToString(CultureInfo.InvariantCulture) : d.DefaultText!
            };
            return new SettingDto(d.Key, d.Title, d.IsNumber ? "number" : "text", row?.Value ?? fallback, row is null, row?.UpdatedAt);
        }).ToList();
    }
}

public sealed record GetSettingsQuery;

public sealed class GetSettingsHandler(IAppDbContext db, IOptions<PaymentOptions> payments) : IHandler<GetSettingsQuery, IReadOnlyList<SettingDto>>
{
    public async Task<Result<IReadOnlyList<SettingDto>>> Handle(GetSettingsQuery q, CancellationToken ct) =>
        Result<IReadOnlyList<SettingDto>>.Success(await SettingsView.LoadAsync(db, payments.Value, ct));
}

/// <summary>Меняет только перечисленные ключи. Все значения передаются строками, числа — с точкой.</summary>
public sealed record UpdateSettingsCommand(IReadOnlyDictionary<string, string> Values);

public sealed class UpdateSettingsHandler(IAppDbContext db, ICurrentUser current, IAuditLogger audit, IOptions<PaymentOptions> payments,
    IMaintenanceMode maintenance)
    : IHandler<UpdateSettingsCommand, IReadOnlyList<SettingDto>>
{
    public async Task<Result<IReadOnlyList<SettingDto>>> Handle(UpdateSettingsCommand c, CancellationToken ct)
    {
        if (c.Values is null || c.Values.Count == 0) return Errors.Validation("Нет значений для сохранения.");
        var cleaned = new Dictionary<string, string>();
        foreach (var (key, raw) in c.Values)
        {
            var def = SettingKeys.All.FirstOrDefault(d => d.Key == key);
            if (def is null) return Errors.Validation($"Неизвестная настройка: {key}.", "unknown_setting");
            var value = (raw ?? "").Trim();
            if (def.IsNumber)
            {
                if (!decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) || n < def.Min || n > def.Max)
                    return Errors.Validation($"{def.Title}: число от {def.Min} до {def.Max}.", "bad_setting_value");
                value = n.ToString(CultureInfo.InvariantCulture);
            }
            else if (def.Allowed is not null && !def.Allowed.Contains(value))
                return Errors.Validation($"{def.Title}. Допустимые значения: {string.Join(", ", def.Allowed)}.", "bad_setting_value");
            else if (value.Length > 200) return Errors.Validation($"{def.Title}: не больше 200 символов.", "bad_setting_value");
            cleaned[key] = value;
        }

        foreach (var (key, value) in cleaned) await SettingsWriter.SetAsync(db, key, value, current.UserId, ct);
        audit.Log("superadmin.update_settings", "AppSetting", "store", after: cleaned);
        await db.SaveChangesAsync(ct);
        maintenance.Invalidate();
        return Result<IReadOnlyList<SettingDto>>.Success(await SettingsView.LoadAsync(db, payments.Value, ct));
    }
}
