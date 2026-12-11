using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Application.Features.Auth;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.SuperAdmin;
using Shop.Domain.Access;
using Shop.Domain.Common;
using Shop.Domain.Orders;
using Shop.Domain.Payments;

namespace Shop.Application.Features.Orders;

// ================= Оплата онлайн =================

public sealed record InitPaymentCommand(Guid OrderId);
public sealed record PaymentUrlDto(string Url);

/// <summary>Повторное создание онлайн-платежа (например, если платёжный сервис был недоступен при оформлении).</summary>
public sealed class InitPaymentHandler(IAppDbContext db, ICurrentUser current, PaymentService payments) : IHandler<InitPaymentCommand, PaymentUrlDto>
{
    public async Task<Result<PaymentUrlDto>> Handle(InitPaymentCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.FirstOrDefaultAsync(o => o.Id == c.OrderId && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        if (order.PaymentMethod != PaymentMethod.Online || order.Status != OrderStatus.AwaitingPayment)
            return Errors.Conflict("Заказ не ожидает оплаты.", "not_awaiting_payment");

        var payment = await payments.EnsureOpenAsync(order, ct);
        var started = await payments.StartOnlineAsync(order, payment, ct);
        await db.SaveChangesAsync(ct);
        if (!started.Success || string.IsNullOrEmpty(started.PaymentUrl))
            return Errors.Conflict(started.Error ?? "Платёжный сервис недоступен. Повторите позже.", "payment_provider_unavailable");
        return new PaymentUrlDto(started.PaymentUrl);
    }
}

public enum PaymentEvent
{
    /// <summary>Деньги заблокированы на карте (холд).</summary>
    Authorized = 0,
    /// <summary>Провайдер уже списал деньги (одностадийная оплата).</summary>
    Captured = 1,
    /// <summary>Оплата не прошла.</summary>
    Failed = 2
}

/// <summary>Вызывается вебхуком платёжной системы. Повторный вызов безопасен.</summary>
public sealed record ConfirmPaymentCommand(Guid OrderId, string? ProviderPaymentId, PaymentEvent Event = PaymentEvent.Authorized, decimal? Amount = null);

public sealed record PaymentStatusDto(Guid OrderId, PaymentMethod Method, PaymentStatus PaymentStatus, OrderStatus OrderStatus,
    PaymentState? State, decimal Amount, string Currency, bool CanPay);

/// <summary>Покупатель опрашивает состояние оплаты после возврата с платёжной страницы.</summary>
public sealed record GetPaymentStatusQuery(Guid OrderId);

public sealed class GetPaymentStatusHandler(IAppDbContext db, ICurrentUser current, PaymentService payments)
    : IHandler<GetPaymentStatusQuery, PaymentStatusDto>
{
    public async Task<Result<PaymentStatusDto>> Handle(GetPaymentStatusQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == q.OrderId && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        var payment = await payments.FindCurrentAsync(order.Id, ct);
        return new PaymentStatusDto(order.Id, order.PaymentMethod, order.PaymentStatus, order.Status, payment?.State, order.Total, Money.Currency,
            order.PaymentMethod == PaymentMethod.Online && order.Status == OrderStatus.AwaitingPayment);
    }
}

public sealed class ConfirmPaymentHandler(IAppDbContext db, OrderStatusService statuses, PaymentService payments) : IHandler<ConfirmPaymentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ConfirmPaymentCommand c, CancellationToken ct)
    {
        var order = await db.Orders.Include(o => o.Items).Include(o => o.History).FirstOrDefaultAsync(o => o.Id == c.OrderId, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        var payment = await payments.FindCurrentAsync(order.Id, ct);
        if (c.Amount is { } amount && amount != order.Total)
            return Errors.Conflict("Сумма платежа не совпадает с суммой заказа.", "amount_mismatch");

        if (c.Event == PaymentEvent.Failed)
        {
            if (payment is { State: PaymentState.Pending }) { payment.Fail(); await db.SaveChangesAsync(ct); }
            return Unit.Value;
        }

        // Повторный вебхук: платёж уже подтверждён.
        if (payment is { State: PaymentState.Authorized or PaymentState.Captured or PaymentState.PartiallyRefunded or PaymentState.Refunded }) return Unit.Value;

        // Деньги пришли уже после автоотмены: холд снимаем, заказ не оживляем.
        if (order.Status == OrderStatus.Cancelled)
        {
            var providerId = c.ProviderPaymentId ?? payment?.ProviderPaymentId;
            if (providerId is not null)
            {
                try { await payments.Provider.VoidAsync(providerId, ct); } catch (Exception ex) when (ex is not OperationCanceledException) { /* повторит вебхук/админ */ }
            }
            if (payment is { IsOpen: true }) { payment.Void(); order.SetPaymentStatus(PaymentStatus.Voided); }
            await db.SaveChangesAsync(ct);
            return Unit.Value;
        }

        payment = payment is { IsOpen: true } ? payment : await payments.EnsureOpenAsync(order, ct);
        try
        {
            payment.Authorize(c.ProviderPaymentId);
            order.SetPaymentStatus(PaymentStatus.Authorized);

            if (c.Event == PaymentEvent.Captured || !payments.Options.TwoStage)
            {
                if (c.Event == PaymentEvent.Authorized)
                {
                    var captured = await payments.Provider.CaptureAsync(payment.ProviderPaymentId ?? "", payment.Amount, ct);
                    if (!captured.Success) return Errors.Conflict($"Не удалось списать оплату: {captured.Error}", "capture_failed");
                }
                payment.Capture();
                order.SetPaymentStatus(PaymentStatus.Paid);
            }
        }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "bad_payment_transition"); }

        var paid = await statuses.ApplyAsync(order, OrderStatus.Paid, order.UserId, "Оплата получена", false, ct);
        if (!paid.IsSuccess) return paid.Error!;
        var confirmed = await statuses.ApplyAsync(order, OrderStatus.Confirmed, order.UserId, null, false, ct);
        if (!confirmed.IsSuccess) return confirmed.Error!;

        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ================= Подтверждение телефона для дорогих заказов =================

public sealed record SendOrderPhoneCodeCommand(string Phone);

public sealed class SendOrderPhoneCodeHandler(IAppDbContext db, ITokenService tokens, ISmsSender sms, ICurrentUser current, IOptions<AuthOptions> options)
    : IHandler<SendOrderPhoneCodeCommand, OtpSentDto>
{
    public async Task<Result<OtpSentDto>> Handle(SendOrderPhoneCodeCommand r, CancellationToken ct)
    {
        if (current.UserId is not { } userId) return Errors.Unauthorized();
        var o = options.Value;
        var phone = PhoneNormalizer.Normalize(r.Phone);
        if (!OrderPhoneCode.IsTajik(phone)) return Errors.Validation("Укажите телефон в формате +992XXXXXXXXX.", "bad_phone");

        var now = DateTime.UtcNow;
        var recent = await db.OtpCodes.Where(c => c.Phone == phone && c.Purpose == OtpCode.OrderPurpose && c.CreatedAt > now.AddHours(-1))
            .OrderByDescending(c => c.CreatedAt).ToListAsync(ct);
        if (recent.Count >= o.OtpMaxPerHour) return Errors.Conflict("Слишком много запросов кода. Попробуйте через час.", "otp_rate_limited");
        if (recent.Count > 0 && recent[0].CreatedAt > now.AddSeconds(-o.OtpResendSeconds))
            return Errors.Conflict("Код уже отправлен. Подождите перед повторной отправкой.", "otp_cooldown");

        foreach (var c in recent.Where(c => c.IsActive(now))) c.MarkUsed();

        var code = RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();
        db.OtpCodes.Add(OtpCode.Create(phone!, OrderPhoneCode.Hash(tokens, userId, phone!, code), now.AddMinutes(o.OtpTtlMinutes), current.Ip, OtpCode.OrderPurpose));
        await db.SaveChangesAsync(ct);

        await sms.SendAsync(phone!, $"{o.Issuer}: код подтверждения заказа {code}. Никому его не сообщайте.", ct);
        return new OtpSentDto(o.OtpResendSeconds, o.OtpTtlMinutes * 60);
    }
}

// ================= Проверка адреса =================

public sealed record CheckDeliveryQuery(string? Address, double? Lat, double? Lng, Guid? ZoneId);
public sealed record DeliveryCheckDto(Guid ZoneId, string ZoneName, decimal Price, decimal? FreeFrom, decimal MinOrderAmount, string Currency);

public sealed class CheckDeliveryHandler(IDeliveryZoneChecker checker) : IHandler<CheckDeliveryQuery, DeliveryCheckDto>
{
    public async Task<Result<DeliveryCheckDto>> Handle(CheckDeliveryQuery q, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(q.Address)) return Errors.Validation("Укажите адрес.", "address_required");
        var r = await checker.CheckAsync(new ZoneCheckRequest(q.Address, q.Lat, q.Lng, q.ZoneId), ct);
        if (!r.IsSuccess) return r.Error!;
        var z = r.Value!;
        return new DeliveryCheckDto(z.Id, z.Name, z.Price, z.FreeFrom, z.MinOrderAmount, Money.Currency);
    }
}

// ================= Чек (квитанция заказа) =================

public sealed record ReceiptLineDto(string Sku, string Name, decimal UnitPrice, int Quantity, int DeliveredQuantity, decimal LineTotal);

/// <summary>Внутренняя квитанция заказа. Не фискальный документ.</summary>
public sealed record ReceiptDto(
    string Number, Guid OrderId, long OrderNumber, DateTime GeneratedAt, string Currency, string ContactName,
    IReadOnlyList<ReceiptLineDto> Lines, decimal Subtotal, decimal PromoDiscount, decimal BonusDiscount, decimal DeliveryPrice, decimal Total,
    PaymentMethod PaymentMethod, PaymentStatus PaymentStatus, decimal PaidAmount, decimal RefundedAmount);

public static class ReceiptBuilder
{
    public static ReceiptDto Build(Order o, Payment? payment, DateTime now)
    {
        var bonus = Math.Min(o.BonusSpent, o.Discount);
        return new ReceiptDto(
            $"WS-{o.Number:D8}", o.Id, o.Number, now, Money.Currency, o.ContactName,
            o.Items.Select(i => new ReceiptLineDto(i.Sku, i.NameSnapshot, i.UnitPrice, i.Quantity, i.DeliveredQuantity, i.LineTotal)).ToList(),
            o.Subtotal, o.Discount - bonus, bonus, o.DeliveryPrice, o.Total,
            o.PaymentMethod, o.PaymentStatus, payment?.CapturedAmount ?? 0m, o.RefundedAmount);
    }
}

public sealed record GetMyReceiptQuery(Guid OrderId);

public sealed class GetMyReceiptHandler(IAppDbContext db, ICurrentUser current, PaymentService payments) : IHandler<GetMyReceiptQuery, ReceiptDto>
{
    public async Task<Result<ReceiptDto>> Handle(GetMyReceiptQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var order = await db.Orders.AsNoTracking().Include(o => o.Items).FirstOrDefaultAsync(o => o.Id == q.OrderId && o.UserId == id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");
        return ReceiptBuilder.Build(order, await payments.FindCurrentAsync(order.Id, ct), DateTime.UtcNow);
    }
}

public sealed record AdminGetReceiptQuery(Guid OrderId);

public sealed class AdminGetReceiptHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, PaymentService payments)
    : IHandler<AdminGetReceiptQuery, ReceiptDto>
{
    public async Task<Result<ReceiptDto>> Handle(AdminGetReceiptQuery q, CancellationToken ct)
    {
        var (_, denied) = await PaymentAccess.RequireAsync(permissions, current, Permissions.Payments.View, ct);
        if (denied is not null) return denied;
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, q.OrderId, ct);
        if (order is null) return error!;
        return ReceiptBuilder.Build(order, await payments.FindCurrentAsync(order.Id, ct), DateTime.UtcNow);
    }
}

// ================= Админ: платежи, возвраты =================

internal static class PaymentAccess
{
    /// <summary>Нужен вошедший сотрудник с правом. Супер-админ может всё.</summary>
    public static async Task<(PermissionSnapshot? Snapshot, Error? Error)> RequireAsync(IPermissionService permissions, ICurrentUser current, string code, CancellationToken ct)
    {
        if (current.UserId is not { } id) return (null, Errors.Unauthorized());
        var snapshot = await permissions.GetAsync(id, ct);
        if (snapshot is null || !snapshot.Has(code)) return (null, Errors.Forbidden("Недостаточно прав для этой операции с платежами."));
        return (snapshot, null);
    }
}

public sealed record PaymentDto(
    Guid Id, Guid OrderId, long OrderNumber, string Provider, PaymentMethod Method, PaymentState State,
    decimal Amount, decimal CapturedAmount, decimal RefundedAmount, string Currency, DateTime CreatedAt, DateTime UpdatedAt);

public sealed record RefundDto(Guid Id, Guid PaymentId, decimal Amount, string Reason, bool IsFull, RefundStatus Status, Guid ActorId, string ActorRole, DateTime CreatedAt);

public sealed record OrderPaymentsDto(IReadOnlyList<PaymentDto> Payments, IReadOnlyList<RefundDto> Refunds);

internal static class PaymentMapper
{
    public static PaymentDto ToDto(Payment p, long orderNumber) => new(
        p.Id, p.OrderId, orderNumber, p.Provider, p.Method, p.State, p.Amount, p.CapturedAmount, p.RefundedAmount, Money.Currency, p.CreatedAt, p.UpdatedAt);

    public static RefundDto ToDto(PaymentRefund r) => new(r.Id, r.PaymentId, r.Amount, r.Reason, r.IsFull, r.Status, r.ActorId, r.ActorRole, r.CreatedAt);
}

public sealed record AdminListPaymentsQuery(PaymentState? State, PaymentMethod? Method, long? OrderNumber, DateTime? From, DateTime? To, int Page = 1, int PageSize = 30);

public sealed class AdminListPaymentsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminListPaymentsQuery, PagedResult<PaymentDto>>
{
    public async Task<Result<PagedResult<PaymentDto>>> Handle(AdminListPaymentsQuery q, CancellationToken ct)
    {
        var (_, denied) = await PaymentAccess.RequireAsync(permissions, current, Permissions.Payments.View, ct);
        if (denied is not null) return denied;

        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);
        var query = from p in db.Payments.AsNoTracking()
                    join o in db.Orders.AsNoTracking() on p.OrderId equals o.Id
                    select new { Payment = p, o.Number };
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (scope.Zones.Count > 0 || scope.LimitsItems())
        {
            var allowed = db.Orders.VisibleTo(db, scope, whole: true).Select(o => o.Id);
            query = query.Where(x => allowed.Contains(x.Payment.OrderId));
        }
        if (q.State is { } s) query = query.Where(x => x.Payment.State == s);
        if (q.Method is { } m) query = query.Where(x => x.Payment.Method == m);
        if (q.OrderNumber is { } n) query = query.Where(x => x.Number == n);
        if (q.From is { } f) query = query.Where(x => x.Payment.CreatedAt >= f);
        if (q.To is { } t) query = query.Where(x => x.Payment.CreatedAt <= t);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(x => x.Payment.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<PaymentDto>(rows.Select(x => PaymentMapper.ToDto(x.Payment, x.Number)).ToList(), total, page, pageSize);
    }
}

public sealed record AdminOrderPaymentsQuery(Guid OrderId);

public sealed class AdminOrderPaymentsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminOrderPaymentsQuery, OrderPaymentsDto>
{
    public async Task<Result<OrderPaymentsDto>> Handle(AdminOrderPaymentsQuery q, CancellationToken ct)
    {
        var (_, denied) = await PaymentAccess.RequireAsync(permissions, current, Permissions.Payments.View, ct);
        if (denied is not null) return denied;
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, q.OrderId, ct);
        if (order is null) return error!;

        var list = await db.Payments.AsNoTracking().Where(p => p.OrderId == order.Id).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        var refunds = await db.PaymentRefunds.AsNoTracking().Where(r => r.OrderId == order.Id).OrderBy(r => r.CreatedAt).ToListAsync(ct);
        return new OrderPaymentsDto(list.Select(p => PaymentMapper.ToDto(p, order.Number)).ToList(), refunds.Select(PaymentMapper.ToDto).ToList());
    }
}

/// <summary>Возврат. Amount пуст — вернуть всё, что осталось. Причина обязательна и попадает в журнал возвратов.</summary>
public sealed record AdminRefundCommand(Guid OrderId, decimal? Amount, string? Reason);

public sealed class AdminRefundHandler(
    IAppDbContext db, IPermissionService permissions, ICurrentUser current, PaymentService payments,
    ApprovalService approvals, IAuditLogger audit) : IHandler<AdminRefundCommand, OrderDto>
{
    public async Task<Result<OrderDto>> Handle(AdminRefundCommand c, CancellationToken ct)
    {
        var (snapshot, denied) = await PaymentAccess.RequireAsync(permissions, current, Permissions.Payments.Refund, ct);
        if (denied is not null) return denied;
        var actorId = current.UserId!.Value;
        if (string.IsNullOrWhiteSpace(c.Reason)) return Errors.Validation("Укажите причину возврата.", "reason_required");
        if (c.Amount is <= 0) return Errors.Validation("Сумма возврата должна быть больше нуля.");

        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, c.OrderId, ct);
        if (order is null) return error!;

        var payment = await payments.FindCurrentAsync(order.Id, ct);
        if (payment is null || payment.State is not (PaymentState.Captured or PaymentState.PartiallyRefunded))
            return Errors.Conflict("По заказу нет списанной оплаты для возврата.", "nothing_to_refund");

        var amount = Math.Round(c.Amount ?? payment.Refundable, 2);
        if (amount > payment.Refundable) return Errors.Validation("Сумма возврата больше оставшейся к возврату.", "refund_too_large");

        var limit = snapshot is { IsSuperAdmin: false, Restriction.MaxRefundAmount: { } l } ? l : (decimal?)null;
        if (limit is { } max && amount > max)
        {
            var key = $"{order.Id}:{amount:0.##}";
            var approved = await approvals.TryConsumeAsync(actorId, "orders.refund", key, ct);
            if (approved is null)
            {
                var request = approvals.Request(actorId, "orders.refund", new { OrderId = order.Id, order.Number, Amount = amount, Limit = max }, key);
                await db.SaveChangesAsync(ct);
                return Errors.Conflict($"Сумма больше вашего лимита ({max:0.##} сомони). Создан запрос {request.Id} на подтверждение супер-админом.", "approval_required");
            }
        }

        var before = new { payment.State, payment.RefundedAmount };
        var refund = await payments.RefundAsync(order, payment, amount, c.Reason!, actorId, snapshot!.Type.ToString(), ct);
        if (!refund.IsSuccess)
        {
            await db.SaveChangesAsync(ct); // неудачный возврат тоже остаётся в журнале
            return refund.Error!;
        }

        // Полный возврат: списанные баллы возвращаются, начисленные за заказ аннулируются.
        if (payment.State == PaymentState.Refunded)
        {
            var bonuses = new BonusService(db);
            await bonuses.RefundSpentAsync(order, ct);
            await bonuses.RevokeAccrualAsync(order, ct);
        }

        audit.Log("payments.refund", "Order", order.Id.ToString(), before, new { Amount = amount, c.Reason, IsFull = refund.Value!.IsFull, payment.State });
        await db.SaveChangesAsync(ct);
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        return OrderMapper.ToDto(order, false, mask);
    }
}

public sealed record AdminChangePaymentStateCommand(Guid PaymentId, PaymentState State, string? Comment);

/// <summary>Ручная смена состояния платежа (провайдеру ничего не отправляется). Нужны право, комментарий и запись в аудит.</summary>
public sealed class AdminChangePaymentStateHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<AdminChangePaymentStateCommand, PaymentDto>
{
    public async Task<Result<PaymentDto>> Handle(AdminChangePaymentStateCommand c, CancellationToken ct)
    {
        var (_, denied) = await PaymentAccess.RequireAsync(permissions, current, Permissions.Payments.ChangeStatusManual, ct);
        if (denied is not null) return denied;
        if (string.IsNullOrWhiteSpace(c.Comment)) return Errors.Validation("При ручной смене статуса оплаты комментарий обязателен.", "comment_required");

        var payment = await db.Payments.FirstOrDefaultAsync(p => p.Id == c.PaymentId, ct);
        if (payment is null) return Errors.NotFound("Платёж не найден.");
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, payment.OrderId, ct);
        if (order is null) return error!;

        var before = payment.State;
        try { payment.ChangeManually(c.State); }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "bad_payment_transition"); }
        order.SetPaymentStatus(PaymentService.ToOrderPaymentStatus(payment.State));

        audit.Log("payments.change_status", "Payment", payment.Id.ToString(), new { State = before }, new { State = payment.State, c.Comment, OrderId = order.Id });
        await db.SaveChangesAsync(ct);
        return PaymentMapper.ToDto(payment, order.Number);
    }
}
