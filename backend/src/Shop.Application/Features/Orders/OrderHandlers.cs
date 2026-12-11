using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.SuperAdmin;
using Shop.Domain.Access;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Orders;

// ================= Покупатель =================

public sealed record ListMyOrdersQuery(int Page = 1, int PageSize = 20);

public sealed class ListMyOrdersHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListMyOrdersQuery, PagedResult<OrderDto>>
{
    public async Task<Result<PagedResult<OrderDto>>> Handle(ListMyOrdersQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 50);

        var query = db.Orders.AsNoTracking().Where(o => o.UserId == id);
        var total = await query.CountAsync(ct);
        var orders = await query.Include(o => o.Items).Include(o => o.History)
            .OrderByDescending(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<OrderDto>(orders.Select(o => OrderMapper.ToDto(o, true, false)).ToList(), total, page, pageSize);
    }
}

public sealed record GetMyOrderQuery(Guid Id);

public sealed class GetMyOrderHandler(IAppDbContext db, ICurrentUser current) : IHandler<GetMyOrderQuery, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(GetMyOrderQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == q.Id && o.UserId == id, ct);
        return order is null ? Errors.NotFound("Заказ не найден.") : OrderMapper.ToDto(order, true, false);
    }
}

public sealed record CancelMyOrderCommand(Guid Id);

public sealed class CancelMyOrderHandler(IAppDbContext db, ICurrentUser current, OrderStatusService statuses) : IHandler<CancelMyOrderCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(CancelMyOrderCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.Include(o => o.Items).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == c.Id && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (!order.CanBeCancelledByCustomer) return Errors.Conflict("Заказ уже передан курьеру, отменить его нельзя.", "cannot_cancel");

        var result = await statuses.ApplyAsync(order, OrderStatus.Cancelled, id, "Отменён покупателем", false, ct);
        if (!result.IsSuccess) return result.Error!;
        await db.SaveChangesAsync(ct);
        return OrderMapper.ToDto(order, true, false);
    }
}

// (оплата: InitPaymentHandler, ConfirmPaymentHandler — в PaymentHandlers.cs)

// ================= Админ =================

internal static class OrderScope
{
    public static async Task<(bool Mask, IReadOnlyList<Guid> Zones)> GetAsync(IPermissionService permissions, ICurrentUser current, CancellationToken ct)
    {
        if (current.UserId is not { } id) return (true, []);
        var snapshot = await permissions.GetAsync(id, ct);
        if (snapshot is null) return (true, []);
        var mask = !snapshot.Has(Permissions.Customers.ViewPersonalData);
        IReadOnlyList<Guid> zones = snapshot is { IsSuperAdmin: false, Restriction: { } r } ? r.ZoneIds : [];
        return (mask, zones);
    }
}

public sealed record AdminListOrdersQuery(OrderStatus? Status, long? Number, string? Search, DateTime? From, DateTime? To, int Page = 1, int PageSize = 30);

public sealed class AdminListOrdersHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminListOrdersQuery, PagedResult<OrderDto>>
{
    public async Task<Result<PagedResult<OrderDto>>> Handle(AdminListOrdersQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);

        var query = db.Orders.AsNoTracking().VisibleTo(db, await AdminScope.GetAsync(permissions, current, ct));
        if (q.Status is { } s) query = query.Where(o => o.Status == s);
        if (q.Number is { } n) query = query.Where(o => o.Number == n);
        if (q.From is { } f) { var fromUtc = StoreTime.Range(f, null).From; query = query.Where(o => o.CreatedAt >= fromUtc); }
        if (q.To is { } t) { var toUtc = StoreTime.Range(null, t).To; query = query.Where(o => o.CreatedAt < toUtc); }
        if (!string.IsNullOrWhiteSpace(q.Search) && !mask)
        {
            var term = q.Search.Trim();
            query = query.Where(o => o.ContactName.Contains(term) || o.ContactPhone.Contains(term));
        }

        var total = await query.CountAsync(ct);
        var orders = await query.Include(o => o.Items).Include(o => o.History)
            .OrderByDescending(o => o.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<OrderDto>(orders.Select(o => OrderMapper.ToDto(o, false, mask)).ToList(), total, page, pageSize);
    }
}

public sealed record AdminGetOrderQuery(Guid Id);

public sealed class AdminGetOrderHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current) : IHandler<AdminGetOrderQuery, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AdminGetOrderQuery q, CancellationToken ct)
    {
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, q.Id, ct, read: true);
        return order is null ? error! : OrderMapper.ToDto(order, false, mask);
    }
}

/// <summary>Загрузка заказа с проверкой области доступа админа: зоны, склады, категории.</summary>
internal static class OrderAccess
{
    /// <param name="read">
    /// true — только просмотр: достаточно одной своей позиции. По умолчанию заказ нужен для изменения
    /// или денег, и своими должны быть все позиции.
    /// </param>
    public static async Task<(Order? Order, Error? Error)> LoadAsync(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
        Guid id, CancellationToken ct, bool read = false)
    {
        var order = await db.Orders.Include(o => o.Items).Include(o => o.History).FirstOrDefaultAsync(o => o.Id == id, ct);
        if (order is null) return (null, Errors.NotFound("Заказ не найден."));
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (!scope.AllowsZone(order.DeliveryZoneId)) return (null, Errors.Forbidden("Заказ вне вашей зоны."));
        if (scope.LimitsItems())
        {
            var mine = await OrderVisibility.ItemFilterAsync(db, scope, order.Items, ct);
            if (!(read ? order.Items.Any(mine) : order.Items.All(mine))) return (null, OrderVisibility.ForeignItems);
        }
        return (order, null);
    }
}

public sealed record AdminChangeStatusCommand(Guid OrderId, OrderStatus Status, string? Comment, bool Force);

public sealed class AdminChangeStatusHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, OrderStatusService statuses, IAuditLogger audit)
    : IHandler<AdminChangeStatusCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AdminChangeStatusCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, c.OrderId, ct);
        if (order is null) return error!;

        if (c.Force)
        {
            var snapshot = await permissions.GetAsync(actorId, ct);
            if (snapshot is null || !snapshot.Has(Permissions.Orders.ChangeStatusManual)) return Errors.Forbidden("Нет права на ручную смену статуса.");
            if (string.IsNullOrWhiteSpace(c.Comment)) return Errors.Validation("При ручной смене статуса комментарий обязателен.");
        }

        var before = order.Status;
        var result = await statuses.ApplyAsync(order, c.Status, actorId, c.Comment, c.Force, ct);
        if (!result.IsSuccess) return result.Error!;

        audit.Log("orders.change_status", "Order", order.Id.ToString(), new { Status = before }, new { Status = c.Status, c.Force, c.Comment });
        await db.SaveChangesAsync(ct);
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        return OrderMapper.ToDto(order, false, mask);
    }
}

public sealed record AdminAssignCourierCommand(Guid OrderId, Guid CourierId);

public sealed class AdminAssignCourierHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<AdminAssignCourierCommand, OrderDto>
{
    public Task<Result<OrderDto>> Handle(AdminAssignCourierCommand c, CancellationToken ct) =>
        Assignment.RunAsync(db, permissions, current, audit, c.OrderId, c.CourierId, false, null, ct);
}

/// <summary>Передать заказ другому курьеру, в том числе уже забранный (тогда новый курьер заново отмечает «забрал»).</summary>
public sealed record AdminReassignCourierCommand(Guid OrderId, Guid CourierId, string? Reason);

public sealed class AdminReassignCourierHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<AdminReassignCourierCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AdminReassignCourierCommand c, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(c.Reason)) return Errors.Validation("Укажите причину переназначения.", "reason_required");
        if (c.Reason.Length > 300) return Errors.Validation("Слишком длинная причина.");
        return await Assignment.RunAsync(db, permissions, current, audit, c.OrderId, c.CourierId, true, c.Reason.Trim(), ct);
    }
}

internal static class Assignment
{
    public static async Task<Result<OrderDto>> RunAsync(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
        IAuditLogger audit, Guid orderId, Guid courierId, bool handover, string? reason, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, orderId, ct);
        if (order is null) return error!;

        var courier = await db.Couriers.FirstOrDefaultAsync(x => x.Id == courierId, ct);
        var courierUser = courier is null ? null : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == courier.Id, ct);
        if (courier is null || courierUser is null || courierUser.IsBlocked) return Errors.NotFound("Курьер не найден.");
        if (courier.Status is CourierStatus.OffShift) return Errors.Conflict("Курьер не на смене.", "courier_off_shift");
        if (courier.Status is CourierStatus.Break) return Errors.Conflict("Курьер на перерыве.", "courier_on_break");
        if (order.DeliveryZoneId is { } zone && courier.ZoneIds.Count > 0 && !courier.ZoneIds.Contains(zone))
            return Errors.Conflict("Курьер не обслуживает зону этого заказа.", "courier_wrong_zone");

        var previousCourier = order.CourierId;
        if (handover && order.CollectedAt != null && previousCourier != courierId)
            return Errors.Conflict("Курьер уже принял оплату по этому заказу.", "payment_already_collected");

        var unchanged = previousCourier == courierId && order.Status == OrderStatus.AssignedToCourier;
        try { order.AssignCourier(courierId, actorId, handover, reason); }
        catch (Domain.Common.DomainException ex) { return Errors.Conflict(ex.Message, "bad_status_transition"); }

        courier.Status = CourierStatus.Busy;
        var notifier = new Notifications.Notifier(db);
        if (!unchanged) notifier.CourierAssigned(order, courierId);

        if (previousCourier is { } prev && prev != courierId)
        {
            notifier.CourierUnassigned(order, prev);
            var hasOther = await db.Orders.AnyAsync(o => o.Id != order.Id && o.CourierId == prev
                && (o.Status == OrderStatus.AssignedToCourier || o.Status == OrderStatus.PickedUp || o.Status == OrderStatus.OnTheWay), ct);
            var old = await db.Couriers.FirstOrDefaultAsync(x => x.Id == prev, ct);
            if (old is { Status: CourierStatus.Busy } && !hasOther) old.Status = CourierStatus.Free;
        }

        audit.Log("orders.assign_courier", "Order", order.Id.ToString(), new { CourierId = previousCourier }, new { CourierId = courierId, reason });
        await db.SaveChangesAsync(ct);
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        return OrderMapper.ToDto(order, false, mask);
    }
}
