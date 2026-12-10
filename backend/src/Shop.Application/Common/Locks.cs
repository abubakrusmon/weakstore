namespace Shop.Application.Common;

/// <summary>
/// Блокировка, общая для всех экземпляров API: фоновые задачи не должны выполняться дважды одновременно.
/// </summary>
public interface IDistributedLock
{
    /// <summary>null — задачу уже выполняет кто-то другой. Освобождается через Dispose.</summary>
    Task<IAsyncDisposable?> TryAcquireAsync(string name, CancellationToken ct);
}

public static class LockNames
{
    public const string Outbox = "outbox";
    public const string NotificationJobs = "notification-jobs";
    public const string UnpaidOrders = "unpaid-orders";
    public const string AutoAssign = "auto-assign";
}
