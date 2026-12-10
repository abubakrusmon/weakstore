using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;
using Shop.Application.Features.Orders;

namespace Shop.Infrastructure.Services;

/// <summary>
/// Заглушка платёжного провайдера для разработки (Payments:Provider = fake): всё «успешно», ссылка ведёт на dev-эндпоинт оплаты.
/// Настоящий провайдер (Корти Милли, Alif, DC Next и т. п.) подключается отдельной реализацией <see cref="IPaymentProvider"/>
/// и регистрацией в <c>DependencyInjection.AddInfrastructure</c>; ключи берутся только из конфигурации или переменных окружения.
/// </summary>
public sealed class FakePaymentProvider : IPaymentProvider
{
    public string Name => "fake";

    public Task<ProviderPaymentResponse> CreateAsync(ProviderPaymentRequest request, CancellationToken ct) =>
        Task.FromResult(new ProviderPaymentResponse(true, "fake-" + request.PaymentId.ToString("N"), $"/api/dev/payments/{request.OrderId}/succeed", null));

    public Task<ProviderResult> CaptureAsync(string providerPaymentId, decimal amount, CancellationToken ct) =>
        Task.FromResult(new ProviderResult(true, providerPaymentId));

    public Task<ProviderResult> VoidAsync(string providerPaymentId, CancellationToken ct) =>
        Task.FromResult(new ProviderResult(true, providerPaymentId));

    public Task<ProviderResult> RefundAsync(string providerPaymentId, decimal amount, string? reason, CancellationToken ct) =>
        Task.FromResult(new ProviderResult(true, "refund-" + Guid.NewGuid().ToString("N")));
}

/// <summary>Провайдер не настроен: онлайн-оплата недоступна, остальные способы оплаты работают.</summary>
public sealed class NotConfiguredPaymentProvider : IPaymentProvider
{
    private const string Message = "Онлайн-оплата не настроена: задайте Payments:Provider.";
    public string Name => "none";

    public Task<ProviderPaymentResponse> CreateAsync(ProviderPaymentRequest request, CancellationToken ct) =>
        Task.FromResult(new ProviderPaymentResponse(false, null, null, Message));
    public Task<ProviderResult> CaptureAsync(string providerPaymentId, decimal amount, CancellationToken ct) =>
        Task.FromResult(new ProviderResult(false, null, Message));
    public Task<ProviderResult> VoidAsync(string providerPaymentId, CancellationToken ct) =>
        Task.FromResult(new ProviderResult(false, null, Message));
    public Task<ProviderResult> RefundAsync(string providerPaymentId, decimal amount, string? reason, CancellationToken ct) =>
        Task.FromResult(new ProviderResult(false, null, Message));
}

/// <summary>Фоновая задача: раз в минуту отменяет неоплаченные онлайн-заказы (таймаут — Payments:UnpaidTimeoutMinutes, по умолчанию 30).</summary>
public sealed class UnpaidOrdersCleanupService(IServiceScopeFactory scopes, IDistributedLock locks, ILogger<UnpaidOrdersCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var handle = await locks.TryAcquireAsync(LockNames.UnpaidOrders, stoppingToken);
                if (handle is null) continue;
                using var scope = scopes.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<UnpaidOrderCleaner>().CancelExpiredAsync(DateTime.UtcNow, stoppingToken);
                if (result.Cancelled > 0) logger.LogInformation("Автоматически отменено неоплаченных заказов: {Count}", result.Cancelled);
                foreach (var (orderId, error) in result.Failed) logger.LogWarning("Не удалось отменить неоплаченный заказ {OrderId}: {Error}", orderId, error);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Ошибка автоотмены неоплаченных заказов");
            }
        }
    }
}
