using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Shop.Infrastructure.Persistence;

namespace Shop.WebApi.Infrastructure;

/// <summary>Экземпляр не готов принимать запросы, пока в базе применены не все миграции этой версии.</summary>
public sealed class MigrationsHealthCheck(AppDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!db.Database.IsRelational()) return HealthCheckResult.Healthy();
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        // Названия миграций попадают только в журнал: ответ /health/ready виден без входа.
        return pending.Count == 0
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy($"Не применено миграций: {pending.Count} ({string.Join(", ", pending)}).");
    }
}
