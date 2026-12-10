using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Notifications;

namespace Shop.Infrastructure.Services;

/// <summary>Заглушка push-уведомлений: пишет в лог. Лента в приложении и SignalR при этом работают по-настоящему.</summary>
public sealed class LoggingPushSender(ILogger<LoggingPushSender> logger) : IPushSender
{
    public Task SendAsync(Guid userId, string title, string body, CancellationToken ct = default)
    {
        logger.LogInformation("Push для {UserId}: {Title}", userId, title);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Картинки товаров на локальном диске (Storage:ProductImagesPath, по умолчанию App_Data/products).
/// Для нескольких экземпляров API нужно общее хранилище (S3) — это другая реализация того же интерфейса.
/// </summary>
public sealed class LocalFileStorage(IConfiguration config, IHostEnvironment env) : IFileStorage
{
    public const string UrlPrefix = "/api/media/products/";

    public static string Folder(IConfiguration config, string contentRoot) =>
        config["Storage:ProductImagesPath"] is { Length: > 0 } path ? path : Path.Combine(contentRoot, "App_Data", "products");

    public async Task<string> SaveProductImageAsync(byte[] content, string extension, CancellationToken ct)
    {
        var folder = Folder(config, env.ContentRootPath);
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + extension;
        await File.WriteAllBytesAsync(Path.Combine(folder, name), content, ct);
        return UrlPrefix + name;
    }

    public void DeleteProductImage(string url)
    {
        if (!url.StartsWith(UrlPrefix, StringComparison.Ordinal)) return;
        var path = Path.Combine(Folder(config, env.ContentRootPath), Path.GetFileName(url));
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Фото вручения лежат отдельно (Storage:DeliveryPhotosPath) и по прямой ссылке не отдаются.</summary>
    private string PrivateFolder() => config["Storage:DeliveryPhotosPath"] is { Length: > 0 } path
        ? path
        : Path.Combine(env.ContentRootPath, "App_Data", "delivery-photos");

    public async Task<string> SaveDeliveryPhotoAsync(byte[] content, string extension, CancellationToken ct)
    {
        var folder = PrivateFolder();
        Directory.CreateDirectory(folder);
        var name = Guid.NewGuid().ToString("N") + extension;
        await File.WriteAllBytesAsync(Path.Combine(folder, name), content, ct);
        return name;
    }

    public async Task<byte[]?> ReadDeliveryPhotoAsync(string key, CancellationToken ct)
    {
        var path = Path.Combine(PrivateFolder(), Path.GetFileName(key));
        return File.Exists(path) ? await File.ReadAllBytesAsync(path, ct) : null;
    }
}

/// <summary>
/// Фоновая отправка уведомлений: очередь — каждые 10 секунд, брошенные корзины и «снова в наличии» — раз в 5 минут.
/// Несколько экземпляров API не мешают друг другу: каждый проход идёт под общей блокировкой.
/// </summary>
public sealed class NotificationsService(IServiceScopeFactory scopes, IDistributedLock locks, ILogger<NotificationsService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        var nextJobs = DateTime.UtcNow.AddMinutes(1);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                if (DateTime.UtcNow >= nextJobs)
                {
                    nextJobs = DateTime.UtcNow.AddMinutes(5);
                    await using var jobsLock = await locks.TryAcquireAsync(LockNames.NotificationJobs, stoppingToken);
                    if (jobsLock is not null)
                    {
                        var jobs = scope.ServiceProvider.GetRequiredService<NotificationJobs>();
                        await jobs.RemindAbandonedCartsAsync(DateTime.UtcNow, stoppingToken);
                        await jobs.NotifyBackInStockAsync(stoppingToken);
                        await jobs.PurgeOldDataAsync(DateTime.UtcNow, stoppingToken);
                    }
                }
                await using var outboxLock = await locks.TryAcquireAsync(LockNames.Outbox, stoppingToken);
                if (outboxLock is null) continue;
                var result = await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchAsync(DateTime.UtcNow, stoppingToken);
                if (result.Failed > 0) logger.LogWarning("Не отправлено уведомлений: {Count}", result.Failed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ошибка отправки уведомлений");
            }
        }
    }
}

/// <summary>Автоназначение заказов курьерам раз в 30 секунд, пока оно включено в настройках.</summary>
public sealed class AutoAssignService(IServiceScopeFactory scopes, IDistributedLock locks, ILogger<AutoAssignService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                var assigner = scope.ServiceProvider.GetRequiredService<AutoAssigner>();
                if (!await assigner.EnabledAsync(stoppingToken)) continue;
                await using var handle = await locks.TryAcquireAsync(LockNames.AutoAssign, stoppingToken);
                if (handle is null) continue;
                var result = await assigner.RunAsync(stoppingToken);
                if (result.Assigned > 0) logger.LogInformation("Автоназначено заказов: {Count}", result.Assigned);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ошибка автоназначения");
            }
        }
    }
}
