using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Shop.Application.Common;
using Shop.Infrastructure.Persistence;

namespace Shop.Infrastructure.Services;

/// <summary>Кэш на 5 секунд: другие экземпляры API увидят переключение не позже чем через это время.</summary>
public sealed class MaintenanceMode(AppDbContext db, IMemoryCache cache) : IMaintenanceMode
{
    private const string CacheKey = "maintenance";

    public async ValueTask<MaintenanceStatus> GetAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out MaintenanceStatus? cached)) return cached!;
        var values = await db.Settings.AsNoTracking()
            .Where(s => s.Key == SettingKeys.Maintenance || s.Key == SettingKeys.MaintenanceMessage)
            .ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var message = values.GetValueOrDefault(SettingKeys.MaintenanceMessage);
        var status = new MaintenanceStatus(values.GetValueOrDefault(SettingKeys.Maintenance) == "1",
            string.IsNullOrWhiteSpace(message) ? SettingKeys.DefaultMaintenanceMessage : message);
        cache.Set(CacheKey, status, TimeSpan.FromSeconds(5));
        return status;
    }

    public void Invalidate() => cache.Remove(CacheKey);
}
