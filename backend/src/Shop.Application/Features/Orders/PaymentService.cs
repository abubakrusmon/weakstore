using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Domain.Common;
using Shop.Domain.Orders;
using Shop.Domain.Payments;

namespace Shop.Application.Features.Orders;

/// <summary>Платежи заказа: создание, холд, списание при вручении, снятие холда и возвраты. Все суммы в сомони.</summary>
public sealed class PaymentService(IAppDbContext db, IPaymentProvider provider, IOptions<PaymentOptions> options)
{
    public PaymentOptions Options => options.Value;
    public IPaymentProvider Provider => provider;

    /// <summary>Текущий (не завершённый) платёж заказа либо самый свежий.</summary>
    public async Task<Payment?> FindCurrentAsync(Guid orderId, CancellationToken ct)
    {
        var all = await db.Payments.Where(p => p.OrderId == orderId).ToListAsync(ct);
        return all.Where(p => !p.IsTerminal || p.State == PaymentState.Refunded).OrderByDescending(p => p.CreatedAt).FirstOrDefault()
               ?? all.OrderByDescending(p => p.CreatedAt).FirstOrDefault();
    }

    /// <summary>Открытый платёж (ожидает оплаты или держит холд). Если нет — создаётся новый.</summary>
    public async Task<Payment> EnsureOpenAsync(Order order, CancellationToken ct)
    {
        var existing = await db.Payments.Where(p => p.OrderId == order.Id).ToListAsync(ct);
        var open = existing.Where(p => p.IsOpen).OrderByDescending(p => p.CreatedAt).FirstOrDefault();
        if (open is not null) return open;
        var payment = NewFor(order);
        db.Payments.Add(payment);
        return payment;
    }

    public Payment NewFor(Order order) =>
        Payment.Create(order.Id, order.PaymentMethod == PaymentMethod.Online ? provider.Name : "cod", order.PaymentMethod, order.Total);

    /// <summary>Создаёт платёж у провайдера. Ошибка провайдера не ломает заказ: покупатель может повторить оплату.</summary>
    public async Task<ProviderPaymentResponse> StartOnlineAsync(Order order, Payment payment, CancellationToken ct)
    {
        ProviderPaymentResponse response;
        try
        {
            response = await provider.CreateAsync(new ProviderPaymentRequest(payment.Id, order.Id, order.Number, order.Total, options.Value.Currency, options.Value.TwoStage), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            response = new ProviderPaymentResponse(false, null, null, "Платёжный сервис временно недоступен.");
        }
        if (response.Success) payment.SetProviderPaymentId(response.ProviderPaymentId);
        return response;
    }

    /// <summary>Вручение: холд списывается, оплата курьеру фиксируется. amount — сколько фактически нужно списать.</summary>
    public async Task<Result<Unit>> CaptureOnDeliveryAsync(Order order, decimal amount, CancellationToken ct)
    {
        var payment = await FindCurrentAsync(order.Id, ct);
        if (order.PaymentMethod == PaymentMethod.Online)
        {
            if (payment is null || payment.State == PaymentState.Captured) return Unit.Value;
            if (payment.State != PaymentState.Authorized)
                return Errors.Conflict("Онлайн-платёж по заказу не подтверждён, вручение невозможно.", "payment_not_authorized");

            amount = Math.Min(Math.Round(amount, 2), payment.Amount);
            var result = await CallAsync(() => provider.CaptureAsync(payment.ProviderPaymentId ?? "", amount, ct));
            if (!result.Success) return Errors.Conflict($"Не удалось списать оплату: {result.Error}", "capture_failed");
            payment.Capture(amount);
            order.SetPaymentStatus(PaymentStatus.Paid);
            return Unit.Value;
        }

        // Наличные или терминал курьера: платёж создаётся и закрывается в момент вручения.
        if (payment is null || !payment.IsOpen)
        {
            if (payment is { State: PaymentState.Captured or PaymentState.PartiallyRefunded or PaymentState.Refunded }) return Unit.Value;
            payment = NewFor(order);
            db.Payments.Add(payment);
        }
        payment.Capture(Math.Min(Math.Round(amount, 2), payment.Amount));
        order.MarkPaidOnDelivery();
        return Unit.Value;
    }

    /// <summary>Отмена заказа: холд снимается, оплаченное возвращается. Если провайдер отказал, заказ отменить нельзя — деньги не должны потеряться.</summary>
    public async Task<Result<Unit>> ReleaseOnCancelAsync(Order order, Guid actorId, string actorRole, CancellationToken ct)
    {
        var payment = await FindCurrentAsync(order.Id, ct);
        if (payment is null) return Unit.Value;

        switch (payment.State)
        {
            case PaymentState.Authorized:
                var voided = await CallAsync(() => provider.VoidAsync(payment.ProviderPaymentId ?? "", ct));
                if (!voided.Success) return Errors.Conflict($"Не удалось снять холд: {voided.Error}", "void_failed");
                payment.Void();
                order.SetPaymentStatus(PaymentStatus.Voided);
                break;

            case PaymentState.Pending:
                // Деньги не поступали: закрываем платёж и, если провайдер уже создал сессию, стараемся её отменить.
                if (payment.ProviderPaymentId is not null && payment.Provider != "cod")
                    await CallAsync(() => provider.VoidAsync(payment.ProviderPaymentId, ct));
                payment.Void();
                break;

            case PaymentState.Captured or PaymentState.PartiallyRefunded:
                var refunded = await RefundAsync(order, payment, payment.Refundable, "Отмена заказа", actorId, actorRole, ct);
                if (!refunded.IsSuccess) return refunded.Error!;
                break;
        }
        return Unit.Value;
    }

    /// <summary>Возврат (полный или частичный) с записью в журнал. Для оплаты курьеру провайдер не вызывается — деньги возвращают вручную.</summary>
    public async Task<Result<PaymentRefund>> RefundAsync(Order order, Payment payment, decimal amount, string reason, Guid actorId, string actorRole, CancellationToken ct)
    {
        amount = Math.Round(amount, 2);
        if (string.IsNullOrWhiteSpace(reason)) return Errors.Validation("Укажите причину возврата.", "reason_required");
        if (amount <= 0) return Errors.Validation("Сумма возврата должна быть больше нуля.");
        if (payment.State is not (PaymentState.Captured or PaymentState.PartiallyRefunded))
            return Errors.Conflict("По заказу нет списанной оплаты для возврата.", "nothing_to_refund");
        if (amount > payment.Refundable) return Errors.Validation("Сумма возврата больше оставшейся к возврату.", "refund_too_large");

        var isFull = amount >= payment.Refundable;
        ProviderResult result = payment.Provider == "cod"
            ? new ProviderResult(true, "manual")
            : await CallAsync(() => provider.RefundAsync(payment.ProviderPaymentId ?? "", amount, reason, ct));

        var entry = PaymentRefund.Create(payment.Id, order.Id, amount, reason, isFull,
            result.Success ? RefundStatus.Succeeded : RefundStatus.Failed, result.ProviderId, result.Error, actorId, actorRole);
        db.PaymentRefunds.Add(entry);

        if (!result.Success) return Errors.Conflict("Платёжная система отклонила возврат.", "refund_failed");

        try { payment.Refund(amount); }
        catch (DomainException ex) { return Errors.Conflict(ex.Message, "refund_failed"); }
        order.MarkRefunded(amount);
        return entry;
    }

    /// <summary>Отображает состояние платежа на статус оплаты заказа (для ручной смены).</summary>
    public static PaymentStatus ToOrderPaymentStatus(PaymentState state) => state switch
    {
        PaymentState.Authorized => PaymentStatus.Authorized,
        PaymentState.Captured => PaymentStatus.Paid,
        PaymentState.Voided => PaymentStatus.Voided,
        PaymentState.PartiallyRefunded => PaymentStatus.PartiallyRefunded,
        PaymentState.Refunded => PaymentStatus.Refunded,
        _ => PaymentStatus.Pending
    };

    private static async Task<ProviderResult> CallAsync(Func<Task<ProviderResult>> call)
    {
        try { return await call(); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ProviderResult(false, null, "Платёжный сервис временно недоступен.");
        }
    }
}
