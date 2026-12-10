using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Couriers;

// ================= Звонки через подменный номер =================
// Настоящие номера друг другу не показываются: обе стороны получают номер сервиса.

public sealed record CallNumberDto(string Number, string? Extension, DateTime ExpiresAt);

public sealed record CourierCallNumberQuery(Guid OrderId);

/// <summary>Курьер звонит клиенту.</summary>
public sealed class CourierCallNumberHandler(IAppDbContext db, ICurrentUser current, IPhoneMasking masking)
    : IHandler<CourierCallNumberQuery, CallNumberDto>
{
    public async Task<Result<CallNumberDto>> Handle(CourierCallNumberQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == q.OrderId && o.CourierId == courier.Id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (!CourierRules.InProgress.Contains(order.Status))
            return Errors.Conflict("Позвонить можно только по активному заказу.", "call_unavailable");

        var phone = await db.Users.AsNoTracking().Where(u => u.Id == courier.Id).Select(u => u.Phone).FirstOrDefaultAsync(ct);
        if (phone is null) return Errors.Conflict("У вас не указан телефон.", "call_unavailable");
        var call = await masking.CreateSessionAsync(order.Id, phone, order.ContactPhone, ct);
        return new CallNumberDto(call.Number, call.Extension, call.ExpiresAt);
    }
}

public sealed record CustomerCallNumberQuery(Guid OrderId);

/// <summary>Клиент звонит курьеру.</summary>
public sealed class CustomerCallNumberHandler(IAppDbContext db, ICurrentUser current, IPhoneMasking masking)
    : IHandler<CustomerCallNumberQuery, CallNumberDto>
{
    public async Task<Result<CallNumberDto>> Handle(CustomerCallNumberQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == q.OrderId && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (order.CourierId is not { } courierId || order.Status is not (OrderStatus.PickedUp or OrderStatus.OnTheWay))
            return Errors.Conflict("Позвонить курьеру можно, когда он забрал заказ и ещё не вручил.", "call_unavailable");

        var phone = await db.Users.AsNoTracking().Where(u => u.Id == courierId).Select(u => u.Phone).FirstOrDefaultAsync(ct);
        if (phone is null) return Errors.Conflict("У курьера не указан телефон.", "call_unavailable");
        var call = await masking.CreateSessionAsync(order.Id, order.ContactPhone, phone, ct);
        return new CallNumberDto(call.Number, call.Extension, call.ExpiresAt);
    }
}
