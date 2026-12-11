using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Notifications;
using Shop.Application.Features.Orders;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Couriers;

// ================= Панель курьера =================
// Все действия идемпотентны: повтор после потери связи возвращает текущее состояние и ничего не меняет второй раз.

/// <param name="UnitPrice">Цена за штуку с учётом скидок на позицию.</param>
/// <param name="LineTotal">UnitPrice × Quantity. Скидка на весь заказ и баллы — отдельно, в <c>Discount</c> заказа.</param>
public sealed record CourierOrderItemDto(Guid VariantId, string Sku, string Name, int Quantity, int DeliveredQuantity, IReadOnlyList<string> Serials,
    decimal UnitPrice, decimal LineTotal);

public sealed record CourierOrderDto(
    Guid Id, long Number, OrderStatus Status, string ContactName, string ContactPhone, string? AddressText, string? Comment,
    double? Lat, double? Lng, PaymentMethod PaymentMethod, PaymentStatus PaymentStatus, decimal Total, decimal AmountToCollect,
    PaymentMethod? CollectedMethod, decimal? CollectedAmount,
    DateOnly? SlotDate, TimeOnly? SlotFrom, TimeOnly? SlotTo, DateTime? DueAt,
    DateTime? AcceptedAt, DateTime? PickedUpAt, DateTime? ArrivedAt, DateTime? DeliveredAt,
    int? DistanceMeters, int CodeAttemptsLeft, int ItemsCount, IReadOnlyList<CourierOrderItemDto> Items, int PhotoCount,
    decimal Discount, decimal DeliveryPrice, bool PhotoRequired, IReadOnlyList<string> PhotoRequiredFor,
    /// <summary>Сколько цифр в коде этого заказа: у оформленных раньше — 4, у новых — 6. Сам код курьеру не отдаётся.</summary>
    int CodeLength);

internal static class CourierRules
{
    public static readonly OrderStatus[] InProgress = [OrderStatus.AssignedToCourier, OrderStatus.PickedUp, OrderStatus.OnTheWay];

    public static async Task<Courier?> MeAsync(IAppDbContext db, ICurrentUser current, CancellationToken ct) =>
        current.UserId is { } id ? await db.Couriers.FirstOrDefaultAsync(x => x.Id == id, ct) : null;

    public static Task<CourierShift?> OpenShiftAsync(IAppDbContext db, Guid courierId, CancellationToken ct) =>
        db.CourierShifts.FirstOrDefaultAsync(s => s.CourierId == courierId && s.EndedAt == null, ct);

    public static async Task<decimal> CashToHandOverAsync(IAppDbContext db, Guid courierId, CancellationToken ct) =>
        (await db.CourierShifts.AsNoTracking().Where(s => s.CourierId == courierId)
            .Select(s => new { s.CashCollected, s.CashHandedOver }).ToListAsync(ct))
        .Sum(s => s.CashCollected - s.CashHandedOver);

    private static int? Distance(double? lat1, double? lng1, double? lat2, double? lng2) =>
        lat1 is null || lng1 is null || lat2 is null || lng2 is null
            ? null
            : (int)Math.Round(Geo.DistanceMeters(lat1.Value, lng1.Value, lat2.Value, lng2.Value));

    public static async Task<List<CourierOrderDto>> ToDtosAsync(IAppDbContext db, Courier? courier, IReadOnlyList<Order> orders, CancellationToken ct)
    {
        var ids = orders.Select(o => o.Id).ToList();
        var slotIds = orders.Where(o => o.SlotId != null).Select(o => o.SlotId!.Value).ToList();
        var slots = await db.DeliverySlots.AsNoTracking().Where(s => slotIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var serials = await db.SerialUnits.AsNoTracking().Where(u => u.OrderId != null && ids.Contains(u.OrderId.Value))
            .Select(u => new { u.OrderItemId, u.Number }).ToListAsync(ct);
        var photos = await DeliveryPhotoRules.CurrentAttemptCountsAsync(db, orders, ct);
        var photoMode = await DeliveryPhotoRules.ModeAsync(db, ct);

        return orders.Select(o =>
        {
            var slot = o.SlotId is { } sid ? slots.GetValueOrDefault(sid) : null;
            var finished = !InProgress.Contains(o.Status);
            var toCollect = o.PaymentMethod == PaymentMethod.Online || o.PaymentStatus == PaymentStatus.Paid || o.CollectedAt != null || finished
                ? 0m : o.Total;
            return new CourierOrderDto(
                // Настоящий номер клиента курьеру не отдаётся: звонок идёт через подменный номер (call-number).
                o.Id, o.Number, o.Status, o.ContactName, PersonalData.MaskPhone(o.ContactPhone),
                o.AddressText, o.Comment, o.Lat, o.Lng, o.PaymentMethod, o.PaymentStatus, o.Total, toCollect,
                o.CollectedMethod, o.CollectedAmount, slot?.Date, slot?.From, slot?.To, o.DueAt,
                o.CourierAcceptedAt, o.PickedUpAt, o.ArrivedAt, o.DeliveredAt,
                Distance(courier?.CurrentLat, courier?.CurrentLng, o.Lat, o.Lng),
                Math.Max(0, Order.MaxCodeAttempts - o.CodeAttempts),
                o.Items.Sum(i => i.Quantity),
                o.Items.Select(i => new CourierOrderItemDto(i.VariantId, i.Sku, i.NameSnapshot, i.Quantity, i.DeliveredQuantity,
                    serials.Where(s => s.OrderItemId == i.Id).Select(s => s.Number).ToList(), i.UnitPrice, i.LineTotal)).ToList(),
                photos.GetValueOrDefault(o.Id), o.Discount, o.DeliveryPrice,
                !finished && photoMode == DeliveryPhotoRules.Always && photos.GetValueOrDefault(o.Id) == 0, finished ? [] : DeliveryPhotoRules.RequiredFor(photoMode),
                o.DeliveryCode.Length);
        }).ToList();
    }
}

// ---------- Смена ----------

public sealed record ShiftDto(Guid? ShiftId, CourierStatus Status, TransportType? Transport, DateTime? StartedAt, DateTime? EndedAt,
    decimal CashCollected, decimal CardCollected, decimal CashToHandOver);

internal static class Shifts
{
    public static async Task<ShiftDto> ToDtoAsync(IAppDbContext db, Courier courier, CourierShift? shift, CancellationToken ct) =>
        new(shift?.Id, courier.Status, shift?.Transport, shift?.StartedAt, shift?.EndedAt,
            shift?.CashCollected ?? 0, shift?.CardCollected ?? 0, await CourierRules.CashToHandOverAsync(db, courier.Id, ct));
}

public sealed record GetShiftQuery;

public sealed class GetShiftHandler(IAppDbContext db, ICurrentUser current) : IHandler<GetShiftQuery, ShiftDto>
{
    public async Task<Result<ShiftDto>> Handle(GetShiftQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        return await Shifts.ToDtoAsync(db, courier, await CourierRules.OpenShiftAsync(db, courier.Id, ct), ct);
    }
}

public sealed record StartShiftCommand(TransportType? Transport = null);

public sealed class StartShiftHandler(IAppDbContext db, ICurrentUser current) : IHandler<StartShiftCommand, ShiftDto>
{
    public async Task<Result<ShiftDto>> Handle(StartShiftCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        if (c.Transport is { } t && !Enum.IsDefined(t)) return Errors.Validation("Неизвестный тип транспорта.", "bad_transport");

        var shift = await CourierRules.OpenShiftAsync(db, courier.Id, ct);
        if (shift is null)
        {
            if (c.Transport is { } transport) courier.Transport = transport;
            shift = CourierShift.Start(courier.Id, courier.Transport);
            db.CourierShifts.Add(shift);
        }
        if (courier.Status == CourierStatus.OffShift)
            courier.Status = await db.Orders.AnyAsync(o => o.CourierId == courier.Id && CourierRules.InProgress.Contains(o.Status), ct)
                ? CourierStatus.Busy : CourierStatus.Free;

        await db.SaveChangesAsync(ct);
        return await Shifts.ToDtoAsync(db, courier, shift, ct);
    }
}

public sealed record EndShiftCommand;

public sealed class EndShiftHandler(IAppDbContext db, ICurrentUser current) : IHandler<EndShiftCommand, ShiftDto>
{
    public async Task<Result<ShiftDto>> Handle(EndShiftCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");

        if (await db.Orders.AnyAsync(o => o.CourierId == courier.Id && CourierRules.InProgress.Contains(o.Status), ct))
            return Errors.Conflict("Нельзя завершить смену: есть незавершённые заказы.", "active_orders");

        var shift = await CourierRules.OpenShiftAsync(db, courier.Id, ct);
        shift?.End();
        courier.Status = CourierStatus.OffShift;
        await db.SaveChangesAsync(ct);
        return await Shifts.ToDtoAsync(db, courier, shift, ct);
    }
}

public sealed record SetBreakCommand(bool OnBreak);

public sealed class SetBreakHandler(IAppDbContext db, ICurrentUser current) : IHandler<SetBreakCommand, ShiftDto>
{
    public async Task<Result<ShiftDto>> Handle(SetBreakCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        if (courier.Status == CourierStatus.OffShift) return Errors.Conflict("Смена не начата.", "off_shift");

        var inProgress = await db.Orders.Where(o => o.CourierId == courier.Id && CourierRules.InProgress.Contains(o.Status))
            .Select(o => o.Status).ToListAsync(ct);
        if (c.OnBreak)
        {
            if (inProgress.Any(s => s != OrderStatus.AssignedToCourier))
                return Errors.Conflict("Сначала завершите заказы, которые уже везёте.", "active_orders");
            courier.Status = CourierStatus.Break;
        }
        else if (courier.Status == CourierStatus.Break)
            courier.Status = inProgress.Count > 0 ? CourierStatus.Busy : CourierStatus.Free;

        await db.SaveChangesAsync(ct);
        return await Shifts.ToDtoAsync(db, courier, await CourierRules.OpenShiftAsync(db, courier.Id, ct), ct);
    }
}

public sealed record UpdateLocationCommand(double Lat, double Lng, double? Accuracy = null);

public sealed class UpdateLocationHandler(IAppDbContext db, ICurrentUser current) : IHandler<UpdateLocationCommand, Unit>
{
    public async Task<Result<Unit>> Handle(UpdateLocationCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        if (courier.Status == CourierStatus.OffShift) return Errors.Conflict("Смена не начата.", "off_shift");

        if (c.Accuracy is { } a && (double.IsNaN(a) || a < 0 || a > 1_000_000))
            return Errors.Validation("accuracy — точность в метрах, неотрицательное число.", "bad_coordinates");

        var now = DateTime.UtcNow;
        // Сравниваем с последней достоверной точкой: после выброса обратный «прыжок» не считается подозрительным.
        var previous = await db.CourierLocations.AsNoTracking().Where(p => p.CourierId == courier.Id && !p.IsSuspicious)
            .OrderByDescending(p => p.At).FirstOrDefaultAsync(ct);
        var reason = LocationRules.Check(courier.Transport, c.Lat, c.Lng, c.Accuracy, now, previous?.Lat, previous?.Lng, previous?.At);
        try { courier.UpdateLocation(c.Lat, c.Lng, c.Accuracy, reason is not null); }
        catch (DomainException ex) { return Errors.Validation(ex.Message, "bad_coordinates"); }
        db.CourierLocations.Add(CourierLocationPoint.Create(courier.Id, c.Lat, c.Lng, c.Accuracy, now, reason));
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Заказы ----------

public sealed record ListCourierOrdersQuery(string? Tab);

public sealed class ListCourierOrdersHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListCourierOrdersQuery, IReadOnlyList<CourierOrderDto>>
{
    public async Task<Result<IReadOnlyList<CourierOrderDto>>> Handle(ListCourierOrdersQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");

        var query = db.Orders.AsNoTracking().Include(o => o.Items).Where(o => o.CourierId == courier.Id);
        switch (q.Tab?.ToLowerInvariant())
        {
            case "new":
                query = query.Where(o => o.Status == OrderStatus.AssignedToCourier && o.CourierAcceptedAt == null);
                break;
            case "active":
                query = query.Where(o => (o.Status == OrderStatus.AssignedToCourier && o.CourierAcceptedAt != null)
                                         || o.Status == OrderStatus.PickedUp || o.Status == OrderStatus.OnTheWay);
                break;
            case "done":
                var today = StoreTime.StartOfDayUtc(StoreTime.Today);
                query = query.Where(o =>
                    ((o.Status == OrderStatus.Delivered || o.Status == OrderStatus.PartiallyDelivered) && o.DeliveredAt >= today)
                    || (o.Status == OrderStatus.NotDelivered
                        && db.DeliveryAttempts.Any(a => a.OrderId == o.Id && a.CourierId == courier.Id && a.CreatedAt >= today)));
                break;
            case null or "" or "all":
                query = query.Where(o => CourierRules.InProgress.Contains(o.Status));
                break;
            default:
                return Errors.Validation("tab: new, active или done.", "bad_tab");
        }

        var orders = await query.OrderBy(o => o.DueAt ?? o.CreatedAt).ToListAsync(ct);
        return await CourierRules.ToDtosAsync(db, courier, orders, ct);
    }
}

public sealed record GetCourierOrderQuery(Guid Id);

public sealed class GetCourierOrderHandler(IAppDbContext db, ICurrentUser current) : IHandler<GetCourierOrderQuery, CourierOrderDto>
{
    public async Task<Result<CourierOrderDto>> Handle(GetCourierOrderQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        // Чужой заказ неотличим от несуществующего.
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == q.Id && o.CourierId == courier.Id, ct);
        return order is null ? Errors.NotFound("Заказ не найден.") : (await CourierRules.ToDtosAsync(db, courier, [order], ct))[0];
    }
}

public sealed record AcceptOrderCommand(Guid Id);

public sealed class AcceptOrderHandler(IAppDbContext db, ICurrentUser current) : IHandler<AcceptOrderCommand, CourierOrderDto>
{
    public async Task<Result<CourierOrderDto>> Handle(AcceptOrderCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == c.Id && o.CourierId == courier.Id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (order.Status == OrderStatus.Cancelled) return Errors.Conflict("Заказ отменён.", "order_cancelled");
        if (courier.Status == CourierStatus.OffShift) return Errors.Conflict("Смена не начата.", "off_shift");

        if (order.Status == OrderStatus.AssignedToCourier)
        {
            order.Accept();
            await db.SaveChangesAsync(ct);
        }
        return (await CourierRules.ToDtosAsync(db, courier, [order], ct))[0];
    }
}

public enum CourierAction
{
    PickedUp = 0,
    OnTheWay = 1,
    Delivered = 2,
    Partial = 3,
    Failed = 4,
    Arrived = 5
}

public sealed record PartialItem(Guid VariantId, int DeliveredQuantity);

/// <param name="Status">picked_up, on_the_way, arrived, delivered, partial или failed.</param>
/// <param name="Serials">IMEI/серийные номера при получении на складе, если они закреплены за заказом.</param>
public sealed record CourierStatusCommand(
    Guid OrderId, string? Status, string? Code, string? Reason, string? Comment, string? PhotoUrl,
    IReadOnlyList<PartialItem>? DeliveredItems, IReadOnlyList<string>? Serials, bool LeftWithoutHandover = false);

public sealed class CourierStatusHandler(IAppDbContext db, ICurrentUser current, OrderStatusService statuses)
    : IHandler<CourierStatusCommand, CourierOrderDto>
{
    public async Task<Result<CourierOrderDto>> Handle(CourierStatusCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");

        var name = (c.Status ?? "").Replace("_", "");
        if (name.Length == 0 || char.IsDigit(name[0]) || !Enum.TryParse<CourierAction>(name, true, out var action) || !Enum.IsDefined(action))
            return Errors.Validation("status: picked_up, on_the_way, arrived, delivered, partial или failed.", "bad_status");

        var order = await db.Orders.Include(o => o.Items).Include(o => o.History)
            .FirstOrDefaultAsync(o => o.Id == c.OrderId && o.CourierId == courier.Id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (action == CourierAction.Failed && string.IsNullOrWhiteSpace(c.Reason))
            return Errors.Validation("Укажите причину недоставки.", "reason_required");
        if (c.Reason is { Length: > 300 } || c.Comment is { Length: > 1000 } || c.PhotoUrl is { Length: > 1000 })
            return Errors.Validation("Слишком длинный текст.");

        async Task<CourierOrderDto> View() => (await CourierRules.ToDtosAsync(db, courier, [order], ct))[0];

        // Повтор уже выполненного действия (ответ потерялся из-за связи) — успех без изменений.
        var handedOver = order.Status is OrderStatus.Delivered or OrderStatus.PartiallyDelivered;
        var alreadyDone = action switch
        {
            CourierAction.PickedUp => order.Status is OrderStatus.PickedUp or OrderStatus.OnTheWay || handedOver,
            CourierAction.OnTheWay => order.Status == OrderStatus.OnTheWay || handedOver,
            CourierAction.Arrived => handedOver || (order.Status == OrderStatus.OnTheWay && order.ArrivedAt != null),
            CourierAction.Delivered => order.Status == OrderStatus.Delivered,
            CourierAction.Partial => order.Status == OrderStatus.PartiallyDelivered,
            CourierAction.Failed => order.Status == OrderStatus.NotDelivered,
            _ => false
        };
        if (alreadyDone) return await View();

        if (order.Status == OrderStatus.Cancelled) return Errors.Conflict("Заказ отменён.", "order_cancelled");

        var required = action switch
        {
            CourierAction.PickedUp => OrderStatus.AssignedToCourier,
            CourierAction.OnTheWay => OrderStatus.PickedUp,
            _ => OrderStatus.OnTheWay
        };
        if (order.Status != required)
            return Errors.Conflict($"Действие недоступно: заказ в статусе «{order.Status}».", "bad_status_transition");

        var leftAtDoor = c.LeftWithoutHandover && action is CourierAction.Delivered or CourierAction.Partial;
        if (action is CourierAction.Delivered or CourierAction.Partial or CourierAction.Failed)
        {
            // До проверки кода: без фото действие всё равно не пройдёт.
            var outcome = action == CourierAction.Failed ? OrderStatus.NotDelivered
                : action == CourierAction.Partial ? OrderStatus.PartiallyDelivered : OrderStatus.Delivered;
            if (DeliveryPhotoRules.Required(await DeliveryPhotoRules.ModeAsync(db, ct), outcome, leftAtDoor)
                && await DeliveryPhotoRules.CurrentAttemptCountAsync(db, order, ct) == 0)
                return Errors.Conflict("Сначала сделайте фото вручения.", "delivery_photo_required");
        }

        switch (action)
        {
            case CourierAction.Arrived:
                order.MarkArrived();
                new Notifier(db).CourierArrived(order);
                await db.SaveChangesAsync(ct);
                return await View();

            case CourierAction.PickedUp:
                var serialError = await CheckSerialsAsync(order, c.Serials, ct);
                if (serialError is not null) return serialError;
                order.Accept();
                break;

            case CourierAction.Delivered:
            case CourierAction.Partial:
                var codeError = await CheckCodeAsync(order, c.Code, ct);
                if (codeError is not null) return codeError;
                break;
        }

        var next = action switch
        {
            CourierAction.PickedUp => OrderStatus.PickedUp,
            CourierAction.OnTheWay => OrderStatus.OnTheWay,
            CourierAction.Delivered => OrderStatus.Delivered,
            CourierAction.Partial => OrderStatus.PartiallyDelivered,
            _ => OrderStatus.NotDelivered
        };

        if (action == CourierAction.Partial)
        {
            var given = PartialItems.Distribute(order, c.DeliveredItems);
            if (!given.IsSuccess) return given.Error!;
            foreach (var item in order.Items) item.DeliveredQuantity = given.Value![item.Id];
            if (order.Items.All(i => i.DeliveredQuantity == i.Quantity)) next = OrderStatus.Delivered;
        }

        var comment = c.Comment ?? c.Reason;
        if (leftAtDoor) comment = string.IsNullOrWhiteSpace(comment) ? "Оставлен без передачи в руки" : $"Оставлен без передачи в руки. {comment}";
        var moved = await statuses.ApplyAsync(order, next, courier.Id, comment, false, ct);
        if (!moved.IsSuccess) return moved.Error!;

        var shift = await CourierRules.OpenShiftAsync(db, courier.Id, ct);
        if (next is OrderStatus.Delivered or OrderStatus.PartiallyDelivered)
        {
            if (order.PaymentMethod != PaymentMethod.Online)
            {
                var amount = next == OrderStatus.Delivered ? order.Total : order.AmountFor(i => i.DeliveredQuantity);
                Collection.Replace(order, shift, order.CollectedMethod ?? order.PaymentMethod, amount);
            }
            var rate = await db.NumberAsync(SettingKeys.CourierRatePerOrder, ct);
            var result = next == OrderStatus.Delivered ? DeliveryResult.Delivered : DeliveryResult.Partial;
            db.DeliveryAttempts.Add(DeliveryAttempt.Create(order.Id, courier.Id, result, c.Reason, c.Comment, c.PhotoUrl, rate));
        }
        else if (next == OrderStatus.NotDelivered)
        {
            // Деньги, принятые до отказа, вернулись клиенту.
            Collection.Cancel(order, shift);
            var rate = await db.NumberAsync(SettingKeys.CourierRatePerFailed, ct);
            db.DeliveryAttempts.Add(DeliveryAttempt.Create(order.Id, courier.Id, DeliveryResult.Failed, c.Reason, c.Comment, c.PhotoUrl, rate));
        }
        else if (next == OrderStatus.OnTheWay) courier.Status = CourierStatus.Busy;

        await db.SaveChangesAsync(ct);
        return await View();
    }

    private async Task<Error?> CheckSerialsAsync(Order order, IReadOnlyList<string>? scanned, CancellationToken ct)
    {
        var expected = await db.SerialUnits.AsNoTracking().Where(u => u.OrderId == order.Id).Select(u => u.Number).ToListAsync(ct);
        if (expected.Count == 0) return null;
        var given = (scanned ?? []).Where(s => !string.IsNullOrWhiteSpace(s)).Select(SerialUnit.Normalize).ToHashSet();
        return given.SetEquals(expected)
            ? null
            : Errors.Conflict("Отсканированные IMEI/серийные номера не совпадают с заказом.", "serial_mismatch");
    }

    private async Task<Error?> CheckCodeAsync(Order order, string? code, CancellationToken ct)
    {
        if (order.CodeAttempts >= Order.MaxCodeAttempts)
            return Errors.Conflict("Слишком много неверных кодов. Свяжитесь с администратором.", "code_locked");
        if (string.IsNullOrWhiteSpace(code)) return Errors.Validation("Введите код получения.", "bad_delivery_code");
        if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(order.DeliveryCode), Encoding.UTF8.GetBytes(code.Trim()))) return null;

        order.RegisterWrongCode();
        await db.SaveChangesAsync(ct);
        return Errors.Validation("Неверный код получения.", "bad_delivery_code");
    }
}

/// <summary>Разбор списка вручённого при частичной доставке.</summary>
internal static class PartialItems
{
    /// <summary>Количество по каждой строке заказа. Один вариант может лежать несколькими строками (с разных складов).</summary>
    public static Result<Dictionary<Guid, int>> Distribute(Order order, IReadOnlyList<PartialItem>? delivered)
    {
        const string code = "bad_delivered_items";
        if (delivered is null || delivered.Count == 0) return Errors.Validation("Укажите, какие позиции вручены.", code);
        var result = new Dictionary<Guid, int>();
        foreach (var group in order.Items.GroupBy(i => i.VariantId))
        {
            var given = delivered.Where(d => d.VariantId == group.Key).Sum(d => (long)d.DeliveredQuantity);
            if (given < 0 || given > group.Sum(i => i.Quantity)) return Errors.Validation("Количество вручённого указано неверно.", code);
            foreach (var item in group)
            {
                result[item.Id] = (int)Math.Min(given, item.Quantity);
                given -= result[item.Id];
            }
        }
        return result.Values.All(q => q == 0) ? Errors.Validation("Ничего не вручено — используйте «Не доставлен».", code) : result;
    }
}

// ---------- Расчёт частичной доставки заранее ----------

public sealed record PartialPreviewCommand(Guid OrderId, IReadOnlyList<PartialItem>? DeliveredItems);

/// <param name="Total">Сколько клиент платит за вручённое (с доставкой).</param>
/// <param name="RefundAmount">Сколько уже удержанных или принятых денег вернётся клиенту.</param>
/// <param name="AmountToCollect">Сколько ещё получить на месте.</param>
public sealed record PartialPreviewDto(decimal Total, decimal RefundAmount, decimal AmountToCollect);

public sealed class PartialPreviewHandler(IAppDbContext db, ICurrentUser current) : IHandler<PartialPreviewCommand, PartialPreviewDto>
{
    public async Task<Result<PartialPreviewDto>> Handle(PartialPreviewCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == c.OrderId && o.CourierId == courier.Id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (!CourierRules.InProgress.Contains(order.Status)) return Errors.Conflict("Заказ уже не в работе.", "bad_status_transition");

        var given = PartialItems.Distribute(order, c.DeliveredItems);
        if (!given.IsSuccess) return given.Error!;
        var total = order.AmountFor(i => given.Value![i.Id]);
        var alreadyPaid = order.PaymentMethod == PaymentMethod.Online ? order.Total - order.RefundedAmount : order.CollectedAmount ?? 0;
        var toCollect = order.PaymentMethod == PaymentMethod.Online || order.CollectedAt != null || order.PaymentStatus == PaymentStatus.Paid ? 0 : total;
        return new PartialPreviewDto(total, Math.Max(0, alreadyPaid - total), toCollect);
    }
}

/// <summary>Учёт денег, принятых курьером, в его смене.</summary>
internal static class Collection
{
    public static void Replace(Order order, CourierShift? shift, PaymentMethod method, decimal amount)
    {
        Cancel(order, shift);
        if (method == PaymentMethod.CashOnDelivery) shift?.AddCash(amount);
        else shift?.AddCard(amount);
        order.RecordCollection(method, amount);
    }

    public static void Cancel(Order order, CourierShift? shift)
    {
        if (order.CollectedAmount is not { } previous) return;
        if (order.CollectedMethod == PaymentMethod.CashOnDelivery) shift?.AddCash(-previous);
        else shift?.AddCard(-previous);
        order.ClearCollection();
    }
}

/// <param name="Method">cash или card.</param>
public sealed record CourierPaymentCommand(Guid OrderId, string? Method);

public sealed class CourierPaymentHandler(IAppDbContext db, ICurrentUser current) : IHandler<CourierPaymentCommand, CourierOrderDto>
{
    public async Task<Result<CourierOrderDto>> Handle(CourierPaymentCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");

        PaymentMethod method;
        switch (c.Method?.ToLowerInvariant())
        {
            case "cash": method = PaymentMethod.CashOnDelivery; break;
            case "card": method = PaymentMethod.CardOnDelivery; break;
            default: return Errors.Validation("method: cash или card.", "bad_payment_method");
        }

        var order = await db.Orders.Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == c.OrderId && o.CourierId == courier.Id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (order.PaymentMethod == PaymentMethod.Online) return Errors.Conflict("Заказ оплачен онлайн, деньги брать не нужно.", "paid_online");

        async Task<CourierOrderDto> View() => (await CourierRules.ToDtosAsync(db, courier, [order], ct))[0];

        if (order.CollectedMethod is { } existing)
            return existing == method ? await View() : Errors.Conflict("Оплата уже отмечена другим способом.", "payment_already_recorded");
        if (order.Status != OrderStatus.OnTheWay)
            return Errors.Conflict("Отметить оплату можно по заказу в пути.", "bad_status_transition");

        Collection.Replace(order, await CourierRules.OpenShiftAsync(db, courier.Id, ct), method, order.Total);
        await db.SaveChangesAsync(ct);
        return await View();
    }
}

// ---------- Статистика ----------

public sealed record CourierStatsQuery(DateTime? From, DateTime? To);

public sealed record CourierStatsDto(DateTime From, DateTime To, int Delivered, int Failed, decimal Earnings,
    decimal CashCollected, decimal CardCollected, decimal CashHandedOver, decimal CashToHandOver,
    int Shifts, int MinutesOnShift, decimal Rating);

internal static class CourierStatistics
{
    public static async Task<CourierStatsDto> BuildAsync(IAppDbContext db, Courier courier, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var (start, end) = StoreTime.Range(from, to);
        var attempts = await db.DeliveryAttempts.AsNoTracking()
            .Where(a => a.CourierId == courier.Id && a.CreatedAt >= start && a.CreatedAt < end).ToListAsync(ct);
        // Смена относится к периоду, если пересекается с ним.
        var shifts = await db.CourierShifts.AsNoTracking()
            .Where(s => s.CourierId == courier.Id && s.StartedAt < end && (s.EndedAt == null || s.EndedAt >= start)).ToListAsync(ct);

        var now = DateTime.UtcNow;
        var minutes = shifts.Sum(s => Math.Max(0, ((s.EndedAt ?? now) < end ? s.EndedAt ?? now : end)
            .Subtract(s.StartedAt > start ? s.StartedAt : start).TotalMinutes));

        return new CourierStatsDto(start, end,
            attempts.Count(a => a.Result != DeliveryResult.Failed), attempts.Count(a => a.Result == DeliveryResult.Failed),
            attempts.Sum(a => a.Earning),
            shifts.Sum(s => s.CashCollected), shifts.Sum(s => s.CardCollected), shifts.Sum(s => s.CashHandedOver),
            await CourierRules.CashToHandOverAsync(db, courier.Id, ct), shifts.Count, (int)minutes, courier.Rating);
    }
}

public sealed class CourierStatsHandler(IAppDbContext db, ICurrentUser current) : IHandler<CourierStatsQuery, CourierStatsDto>
{
    public async Task<Result<CourierStatsDto>> Handle(CourierStatsQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        return await CourierStatistics.BuildAsync(db, courier, q.From, q.To, ct);
    }
}
