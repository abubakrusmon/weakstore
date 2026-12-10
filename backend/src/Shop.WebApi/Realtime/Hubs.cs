using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Orders;
using Shop.Infrastructure.Persistence;

namespace Shop.WebApi.Realtime;

internal static class HubGroups
{
    public const string Dispatch = "dispatch";
    public const string Chat = "chat";
    public const string StaffOrders = "staff-orders";
    public static string User(Guid id) => $"user:{id}";
    public static string Order(Guid id) => $"order:{id}";
    public static string Zone(Guid id) => $"staff-orders-zone:{id}";

    /// <summary>
    /// События о курьерах: «all» — сотрудники без ограничения по зонам, «restricted» — все ограниченные
    /// (для курьеров без зон), «zone:{id}» — ограниченные конкретной зоной.
    /// </summary>
    public static string Couriers(string topic, string scope) => $"{topic}:{scope}";

    public static async Task JoinCourierTopicAsync(HubCallerContext context, IGroupManager groups, PermissionSnapshot snapshot, string topic)
    {
        if (snapshot is { IsSuperAdmin: false, Restriction: { ZoneIds.Count: > 0 } r })
        {
            await groups.AddToGroupAsync(context.ConnectionId, Couriers(topic, "restricted"));
            foreach (var zone in r.ZoneIds) await groups.AddToGroupAsync(context.ConnectionId, Couriers(topic, $"zone:{zone}"));
        }
        else await groups.AddToGroupAsync(context.ConnectionId, Couriers(topic, "all"));
    }

    public static List<string> CourierAudience(string topic, IReadOnlyList<Guid> courierZones) =>
        courierZones.Count == 0
            ? [Couriers(topic, "all"), Couriers(topic, "restricted")]
            : [Couriers(topic, "all"), .. courierZones.Select(z => Couriers(topic, $"zone:{z}"))];

    public static Guid? UserId(HubCallerContext context) =>
        Guid.TryParse(context.User?.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;
}

/// <summary>Статусы заказов: событие «orderChanged» для покупателя, курьера и сотрудников с правом orders.view.</summary>
public sealed class OrdersHub(IPermissionService permissions) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (HubGroups.UserId(Context) is not { } id) { Context.Abort(); return; }
        await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.User(id));

        var snapshot = await permissions.GetAsync(id);
        if (snapshot is { Type: UserType.Admin or UserType.SuperAdmin } && snapshot.Has(Permissions.Orders.View))
        {
            // Админ с ограничением по зонам получает события только своих зон.
            if (snapshot is { IsSuperAdmin: false, Restriction: { ZoneIds.Count: > 0 } r })
                foreach (var zone in r.ZoneIds) await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.Zone(zone));
            else await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.StaffOrders);
        }
        await base.OnConnectedAsync();
    }
}

/// <summary>
/// Геопозиция курьеров: событие «courierLocation». Покупатель вызывает Subscribe(orderId) и получает точки,
/// пока его заказ «В пути»; диспетчеры с правом couriers.view получают всех курьеров сразу.
/// </summary>
public sealed class TrackingHub(IPermissionService permissions, AppDbContext db) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (HubGroups.UserId(Context) is not { } id) { Context.Abort(); return; }
        var snapshot = await permissions.GetAsync(id);
        if (snapshot is { Type: UserType.Admin or UserType.SuperAdmin } && snapshot.Has(Permissions.Couriers.View))
            await HubGroups.JoinCourierTopicAsync(Context, Groups, snapshot, HubGroups.Dispatch);
        await base.OnConnectedAsync();
    }

    public async Task<bool> Subscribe(Guid orderId)
    {
        var id = HubGroups.UserId(Context);
        if (!await db.Orders.AsNoTracking().AnyAsync(o => o.Id == orderId && o.UserId == id)) return false;
        await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.Order(orderId));
        return true;
    }

    public Task Unsubscribe(Guid orderId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, HubGroups.Order(orderId));
}

/// <summary>
/// Уведомления в панелях и приложениях: событие «notification». Сюда же приходит «chatMessage» —
/// курьеру из своего разговора и сотрудникам с правом couriers.chat.
/// </summary>
public sealed class NotificationsHub(IPermissionService permissions) : Hub
{
    public override async Task OnConnectedAsync()
    {
        if (HubGroups.UserId(Context) is not { } id) { Context.Abort(); return; }
        await Groups.AddToGroupAsync(Context.ConnectionId, HubGroups.User(id));
        var snapshot = await permissions.GetAsync(id);
        if (snapshot is { Type: UserType.Admin or UserType.SuperAdmin } && snapshot.Has(Permissions.Couriers.Chat))
            await HubGroups.JoinCourierTopicAsync(Context, Groups, snapshot, HubGroups.Chat);
        await base.OnConnectedAsync();
    }
}

public sealed class SignalRPublisher(
    IHubContext<OrdersHub> orders, IHubContext<TrackingHub> tracking, IHubContext<NotificationsHub> notifications,
    IServiceScopeFactory scopes) : IRealtimePublisher
{
    public async Task PublishAsync(RealtimeBatch batch, CancellationToken ct)
    {
        foreach (var o in batch.Orders)
        {
            var groups = new List<string> { HubGroups.User(o.UserId), HubGroups.StaffOrders };
            if (o.CourierId is { } courier) groups.Add(HubGroups.User(courier));
            if (o.PreviousCourierId is { } previous && previous != o.CourierId) groups.Add(HubGroups.User(previous));
            if (o.ZoneId is { } zone) groups.Add(HubGroups.Zone(zone));
            await orders.Clients.Groups(groups).SendAsync("orderChanged",
                new { orderId = o.OrderId, number = o.Number, status = o.Status, paymentStatus = o.PaymentStatus, arrivedAt = o.ArrivedAt }, ct);
        }

        if (batch.Couriers.Count > 0)
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var c in batch.Couriers)
            {
                await tracking.Clients.Groups(HubGroups.CourierAudience(HubGroups.Dispatch, c.ZoneIds)).SendAsync("courierLocation",
                    new { courierId = c.CourierId, lat = c.Lat, lng = c.Lng, at = c.At, suspicious = c.Suspicious }, ct);

                var onTheWay = await db.Orders.AsNoTracking()
                    .Where(o => o.CourierId == c.CourierId && o.Status == OrderStatus.OnTheWay).Select(o => o.Id).ToListAsync(ct);
                foreach (var orderId in onTheWay)
                    await tracking.Clients.Group(HubGroups.Order(orderId)).SendAsync("courierLocation",
                        new { orderId, lat = c.Lat, lng = c.Lng, at = c.At }, ct);
            }
        }

        foreach (var m in batch.Chat)
        {
            var groups = HubGroups.CourierAudience(HubGroups.Chat, m.ZoneIds);
            groups.Add(HubGroups.User(m.CourierId));
            await notifications.Clients.Groups(groups).SendAsync("chatMessage",
                new { id = m.Id, courierId = m.CourierId, fromStaff = m.FromStaff, text = m.Text, at = m.At }, ct);
        }

        foreach (var n in batch.Notifications)
            await notifications.Clients.Group(HubGroups.User(n.UserId)).SendAsync("notification",
                new { kind = n.Kind, title = n.Title, text = n.Text, orderId = n.OrderId }, ct);
    }
}
