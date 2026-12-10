using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Orders;

/// <summary>Отменяет онлайн-заказы, не оплаченные за отведённое время: резерв склада и слота снимается, промокод и баллы возвращаются.</summary>
public sealed class UnpaidOrderCleaner(IAppDbContext db, OrderStatusService statuses, IOptions<PaymentOptions> options)
{
    public sealed record CleanupResult(int Cancelled, IReadOnlyList<(Guid OrderId, string Error)> Failed);

    public async Task<CleanupResult> CancelExpiredAsync(DateTime utcNow, CancellationToken ct)
    {
        var minutes = await db.NumberAsync(SettingKeys.UnpaidTimeoutMinutes, ct, options.Value.UnpaidTimeoutMinutes);
        var timeout = TimeSpan.FromMinutes(Math.Max(1, (double)minutes));
        var border = utcNow - timeout;
        var orders = await db.Orders.Include(o => o.Items).Include(o => o.History)
            .Where(o => o.Status == OrderStatus.AwaitingPayment && o.PaymentMethod == PaymentMethod.Online && o.CreatedAt < border)
            .OrderBy(o => o.CreatedAt).Take(100).ToListAsync(ct);

        var cancelled = 0;
        var failed = new List<(Guid, string)>();
        foreach (var order in orders)
        {
            var result = await statuses.ApplyAsync(order, OrderStatus.Cancelled, Guid.Empty, "Автоотмена: заказ не оплачен вовремя", false, ct);
            if (result.IsSuccess) cancelled++;
            else failed.Add((order.Id, result.Error!.Message));
        }
        if (cancelled > 0) await db.SaveChangesAsync(ct);
        return new CleanupResult(cancelled, failed);
    }
}
