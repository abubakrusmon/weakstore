using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Notifications;

namespace Shop.Application.Features.Notifications;

/// <summary>Отправляет накопленные в очереди уведомления. Вызывается фоновой задачей.</summary>
public sealed class OutboxDispatcher(IAppDbContext db, ISmsSender sms, IEmailSender email, IPushSender push)
{
    public sealed record DispatchResult(int Sent, int Failed);

    public async Task<DispatchResult> DispatchAsync(DateTime utcNow, CancellationToken ct)
    {
        var batch = await db.Outbox.Where(m => m.SentAt == null && m.FailedAt == null && m.SendAfter <= utcNow)
            .OrderBy(m => m.CreatedAt).Take(100).ToListAsync(ct);
        if (batch.Count == 0) return new DispatchResult(0, 0);

        var userIds = batch.Where(m => m.UserId != null).Select(m => m.UserId!.Value).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Email, u.Phone }).ToDictionaryAsync(u => u.Id, ct);
        var numbers = await OrderNumbers.LoadAsync(db, batch.Select(m => m.OrderId), ct);

        int sent = 0, failed = 0;
        foreach (var m in batch)
        {
            var user = m.UserId is { } id ? users.GetValueOrDefault(id) : null;
            var title = OrderNumbers.Apply(m.Title, m.OrderId, numbers);
            var body = OrderNumbers.Apply(m.Body, m.OrderId, numbers);
            try
            {
                switch (m.Channel)
                {
                    case NotificationChannel.Sms:
                        var phone = m.Address ?? user?.Phone;
                        if (phone is null) { m.Skip("нет телефона", utcNow); continue; }
                        await sms.SendAsync(phone, body, ct);
                        break;
                    case NotificationChannel.Email:
                        var address = m.Address ?? user?.Email;
                        if (address is null) { m.Skip("нет email", utcNow); continue; }
                        await email.SendAsync(address, title, body, ct);
                        break;
                    default:
                        if (m.UserId is not { } to) { m.Skip("нет получателя", utcNow); continue; }
                        await push.SendAsync(to, title, body, ct);
                        break;
                }
                m.MarkSent(utcNow);
                sent++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                m.MarkAttemptFailed(ex.Message, utcNow);
                failed++;
            }
        }
        await db.SaveChangesAsync(ct);
        return new DispatchResult(sent, failed);
    }
}

internal static class OrderNumbers
{
    public static async Task<Dictionary<Guid, long>> LoadAsync(IAppDbContext db, IEnumerable<Guid?> ids, CancellationToken ct)
    {
        var list = ids.Where(i => i != null).Select(i => i!.Value).Distinct().ToList();
        return await db.Orders.AsNoTracking().Where(o => list.Contains(o.Id))
            .Select(o => new { o.Id, o.Number }).ToDictionaryAsync(o => o.Id, o => o.Number, ct);
    }

    public static string Apply(string text, Guid? orderId, IReadOnlyDictionary<Guid, long> numbers) =>
        orderId is { } id && numbers.TryGetValue(id, out var n) ? text.Replace("{number}", n.ToString()) : text;
}

/// <summary>Периодические рассылки: брошенные корзины и «товар снова в наличии».</summary>
public sealed class NotificationJobs(IAppDbContext db)
{
    /// <summary>Трек курьеров храним 30 дней, журнал автоназначения — 90: дальше они не нужны, а персональные данные копить незачем.</summary>
    public async Task<int> PurgeOldDataAsync(DateTime utcNow, CancellationToken ct)
    {
        var points = utcNow.AddDays(-30);
        db.CourierLocations.RemoveRange(await db.CourierLocations.Where(p => p.At < points).Take(2000).ToListAsync(ct));
        var decisions = utcNow.AddDays(-90);
        db.AssignmentDecisions.RemoveRange(await db.AssignmentDecisions.Where(d => d.CreatedAt < decisions).Take(2000).ToListAsync(ct));
        return await db.SaveChangesAsync(ct);
    }

    /// <summary>Напоминание о корзине, не менявшейся сутки (настраивается), — только тем, кто дал согласие.</summary>
    public async Task<int> RemindAbandonedCartsAsync(DateTime utcNow, CancellationToken ct)
    {
        var hours = (double)await db.NumberAsync(SettingKeys.AbandonedCartHours, ct);
        var border = utcNow.AddHours(-hours);
        var oldest = utcNow.AddDays(-30);

        var carts = await db.Carts.Include(c => c.Items)
            .Where(c => c.UserId != null && c.Items.Any() && c.UpdatedAt <= border && c.UpdatedAt > oldest
                        && (c.ReminderSentAt == null || c.ReminderSentAt < c.UpdatedAt))
            .Where(c => db.Users.Any(u => u.Id == c.UserId && u.MarketingConsent && !u.IsBlocked && u.DeletedAt == null))
            .Take(200).ToListAsync(ct);

        foreach (var cart in carts)
        {
            db.Outbox.Add(NotificationCatalog.Create(NotificationChannel.Email, "abandoned_cart", cart.UserId, null, null, ("link", "/cart")));
            db.Outbox.Add(NotificationCatalog.Create(NotificationChannel.Push, "abandoned_cart", cart.UserId, null, null, ("link", "/cart")));
            cart.MarkReminded(utcNow);
        }
        if (carts.Count > 0) await db.SaveChangesAsync(ct);
        return carts.Count;
    }

    /// <summary>
    /// Подписки, по которым товар появился в наличии любым путём (приход, отмена заказа, инвентаризация).
    /// Приход на склад уведомляет сразу; здесь подбираются все остальные случаи.
    /// </summary>
    public async Task<int> NotifyBackInStockAsync(CancellationToken ct)
    {
        var subs = await db.StockSubscriptions
            .Where(s => s.NotifiedAt == null && db.Stocks.Any(x => x.VariantId == s.VariantId && x.Quantity - x.Reserved > 0))
            .Take(200).ToListAsync(ct);
        if (subs.Count == 0) return 0;

        var ids = subs.Select(s => s.VariantId).Distinct().ToList();
        var info = await (from v in db.ProductVariants.AsNoTracking()
                          join p in db.Products.AsNoTracking() on v.ProductId equals p.Id
                          where ids.Contains(v.Id)
                          select new { v.Id, p.Name, p.Slug, Variant = v.Name }).ToDictionaryAsync(x => x.Id, ct);
        foreach (var s in subs)
        {
            if (!info.TryGetValue(s.VariantId, out var i)) continue;
            db.Outbox.Add(NotificationCatalog.Create(NotificationChannel.Email, "back_in_stock", s.UserId, s.Email, null,
                ("product", $"{i.Name} ({i.Variant})"), ("link", $"/product/{i.Slug}")));
            if (s.UserId is { } uid) new Notifier(db).BackInStockPush(uid, i.Name);
            s.MarkNotified();
        }
        await db.SaveChangesAsync(ct);
        return subs.Count;
    }
}
