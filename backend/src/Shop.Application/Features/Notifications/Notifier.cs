using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Notifications;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Notifications;

/// <summary>
/// Таблица событий из ТЗ (раздел 7): кому и каким каналом сообщать. Только кладёт сообщения в очередь —
/// сохраняются они тем же SaveChanges, что и само событие.
/// </summary>
internal sealed class Notifier(IAppDbContext db)
{
    private static (string, string) Link(Order o) => ("link", $"/account/orders/{o.Id}");
    private static (string, string) Amount(Order o) => ("amount", o.Total.ToString("0.##"));

    private void Sms(Order o, string kind, params (string, string)[] values) =>
        db.Outbox.Add(NotificationCatalog.Create(NotificationChannel.Sms, kind, o.UserId, o.ContactPhone, o.Id, values));

    private void Email(Order o, string kind, params (string, string)[] values) =>
        db.Outbox.Add(NotificationCatalog.Create(NotificationChannel.Email, kind, o.UserId, null, o.Id, values));

    private void Templated(Guid userId, Guid? orderId, string kind, params (string, string)[] values) =>
        db.Outbox.Add(NotificationCatalog.Create(NotificationChannel.Push, kind, userId, null, orderId, values));

    private void Push(Guid userId, Guid? orderId, string kind, string title, string text) =>
        db.Outbox.Add(OutboxMessage.Create(NotificationChannel.Push, userId, null, kind, title, text, orderId));

    public async Task OrderPlacedAsync(Order o, CancellationToken ct)
    {
        Sms(o, "order_placed", Amount(o));
        Email(o, "order_placed", Amount(o), Link(o));
        Templated(o.UserId, o.Id, "order_placed", Amount(o));
        await StaffAsync(o, "order_placed", "Новый заказ", $"Заказ №{o.Number} на {o.Total:0.##} сомони.", push: false, ct);
    }

    public async Task OrderStatusChangedAsync(Order o, OrderStatus status, CancellationToken ct)
    {
        switch (status)
        {
            case OrderStatus.Paid:
                Email(o, "order_paid", Amount(o), Link(o));
                break;

            case OrderStatus.ReadyForDelivery:
                Templated(o.UserId, o.Id, "order_assembled");
                break;

            case OrderStatus.OnTheWay:
                Sms(o, "courier_on_the_way", Link(o), ("code", o.DeliveryCode));
                // Код получения дублируется на e-mail клиента (пока SMS-провайдер не подключён это основной путь).
                Email(o, "courier_on_the_way", Link(o), ("code", o.DeliveryCode));
                Templated(o.UserId, o.Id, "courier_on_the_way", Link(o), ("code", o.DeliveryCode));
                break;

            case OrderStatus.Delivered:
            case OrderStatus.PartiallyDelivered:
                Templated(o.UserId, o.Id, "order_delivered");
                Email(o, "order_delivered", Link(o));
                break;

            case OrderStatus.NotDelivered:
                Sms(o, "order_not_delivered");
                await StaffAsync(o, "order_not_delivered", "Заказ не доставлен", $"Заказ №{o.Number} не доставлен курьером.", push: true, ct);
                break;

            case OrderStatus.Cancelled:
                Sms(o, "order_cancelled");
                Email(o, "order_cancelled");
                if (o.CourierId is { } courier) Templated(courier, o.Id, "order_cancelled");
                await StaffAsync(o, "order_cancelled", "Заказ отменён", $"Заказ №{o.Number} отменён.", push: false, ct);
                break;
        }
    }

    public void CourierAssigned(Order o, Guid courierId) =>
        Templated(courierId, o.Id, "courier_assigned", ("address", o.AddressText ?? ""));

    public void CourierUnassigned(Order o, Guid courierId) => Templated(courierId, o.Id, "courier_unassigned");

    public void CourierArrived(Order o)
    {
        Templated(o.UserId, o.Id, "courier_arrived");
        Sms(o, "courier_arrived");
    }

    public void BackInStockPush(Guid userId, string product) => Templated(userId, null, "back_in_stock", ("product", product));

    public void ApprovalRequested(string action)
    {
        var superAdmins = db.Users.Where(u => u.Type == UserType.SuperAdmin && u.DeletedAt == null && !u.IsBlocked).Select(u => u.Id).ToList();
        foreach (var id in superAdmins)
        {
            var text = $"Админ запросил подтверждение действия ({action}).";
            db.AdminNotifications.Add(AdminNotification.Create(id, "approval_requested", "Нужно подтверждение", text));
            Push(id, null, "approval_requested", "Нужно подтверждение", text);
        }
    }

    /// <summary>Уведомление сотрудникам, которые видят заказы (с учётом ограничения по зонам).</summary>
    private async Task StaffAsync(Order o, string kind, string title, string text, bool push, CancellationToken ct)
    {
        var staff = await db.Users.AsNoTracking()
            .Include(u => u.Restriction)
            .Include(u => u.PermissionOverrides)
            .Include(u => u.RoleTemplates).ThenInclude(r => r.RoleTemplate)
            .Where(u => (u.Type == UserType.Admin || u.Type == UserType.SuperAdmin) && u.DeletedAt == null && !u.IsBlocked)
            .ToListAsync(ct);

        foreach (var user in staff)
        {
            if (user.Type != UserType.SuperAdmin)
            {
                var rights = PermissionRules.Effective(
                    user.RoleTemplates.Select(r => (IEnumerable<string>)(r.RoleTemplate?.Permissions ?? [])),
                    user.PermissionOverrides.Where(x => x.Effect == PermissionEffect.Allow).Select(x => x.PermissionCode),
                    user.PermissionOverrides.Where(x => x.Effect == PermissionEffect.Deny).Select(x => x.PermissionCode));
                if (!rights.Contains(Permissions.Orders.View)) continue;
                if (user.Restriction is { ZoneIds.Count: > 0 } r && (o.DeliveryZoneId is not { } zone || !r.ZoneIds.Contains(zone))) continue;
            }
            db.AdminNotifications.Add(AdminNotification.Create(user.Id, kind, title, text));
            if (push) Push(user.Id, o.Id, kind, title, text);
        }
    }
}
