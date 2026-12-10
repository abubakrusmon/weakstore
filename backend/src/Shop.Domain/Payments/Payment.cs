using Shop.Domain.Common;
using Shop.Domain.Orders;

namespace Shop.Domain.Payments;

/// <summary>
/// Состояние платежа. Двухстадийная оплата: Pending → Authorized (холд) → Captured (списание при вручении)
/// или Voided (холд снят). После списания возможны частичные и полный возвраты.
/// </summary>
public enum PaymentState
{
    Pending = 0,
    Authorized = 1,
    Captured = 2,
    Voided = 3,
    Failed = 4,
    PartiallyRefunded = 5,
    Refunded = 6
}

public class Payment : Entity
{
    private Payment() { }

    public Guid OrderId { get; private set; }
    /// <summary>Имя платёжного провайдера; «cod» — оплата курьеру (наличные или терминал).</summary>
    public string Provider { get; private set; } = default!;
    public string? ProviderPaymentId { get; private set; }
    public PaymentMethod Method { get; private set; }
    /// <summary>Сумма платежа (холда) в сомони.</summary>
    public decimal Amount { get; private set; }
    public decimal CapturedAmount { get; private set; }
    public decimal RefundedAmount { get; private set; }
    public PaymentState State { get; private set; }
    public string? ReceiptUrl { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;

    private static readonly Dictionary<PaymentState, PaymentState[]> Transitions = new()
    {
        [PaymentState.Pending] = [PaymentState.Authorized, PaymentState.Captured, PaymentState.Voided, PaymentState.Failed],
        [PaymentState.Authorized] = [PaymentState.Captured, PaymentState.Voided, PaymentState.Failed],
        [PaymentState.Captured] = [PaymentState.PartiallyRefunded, PaymentState.Refunded],
        [PaymentState.PartiallyRefunded] = [PaymentState.PartiallyRefunded, PaymentState.Refunded],
        [PaymentState.Voided] = [],
        [PaymentState.Failed] = [],
        [PaymentState.Refunded] = [],
    };

    public static Payment Create(Guid orderId, string provider, PaymentMethod method, decimal amount)
    {
        if (string.IsNullOrWhiteSpace(provider)) throw new DomainException("Не указан провайдер платежа.");
        if (amount < 0) throw new DomainException("Сумма платежа не может быть отрицательной.");
        return new Payment { OrderId = orderId, Provider = provider, Method = method, Amount = amount };
    }

    public bool CanTransitionTo(PaymentState next) => Transitions[State].Contains(next);

    /// <summary>Платёж завершён (дальнейших переходов нет, кроме возвратов).</summary>
    public bool IsTerminal => State is PaymentState.Voided or PaymentState.Failed or PaymentState.Refunded;

    /// <summary>Платёж ещё может принять деньги или держит холд.</summary>
    public bool IsOpen => State is PaymentState.Pending or PaymentState.Authorized;

    /// <summary>Сколько ещё можно вернуть клиенту.</summary>
    public decimal Refundable => State is PaymentState.Captured or PaymentState.PartiallyRefunded ? CapturedAmount - RefundedAmount : 0m;

    public void SetProviderPaymentId(string? providerPaymentId)
    {
        ProviderPaymentId = providerPaymentId;
        Touch();
    }

    /// <summary>Холдирование: деньги заблокированы на карте, но ещё не списаны.</summary>
    public void Authorize(string? providerPaymentId)
    {
        Move(PaymentState.Authorized);
        if (providerPaymentId is not null) ProviderPaymentId = providerPaymentId;
    }

    /// <summary>Списание. Без суммы — вся сумма платежа. Нельзя списать больше, чем сумма платежа.</summary>
    public void Capture(decimal? amount = null)
    {
        var value = amount ?? Amount;
        if (value <= 0 && Amount > 0) throw new DomainException("Сумма списания должна быть больше нуля.");
        if (value > Amount) throw new DomainException("Нельзя списать больше суммы платежа.");
        Move(PaymentState.Captured);
        CapturedAmount = value;
    }

    /// <summary>Отмена холда (или платежа, по которому деньги не поступали).</summary>
    public void Void() => Move(PaymentState.Voided);

    public void Fail() => Move(PaymentState.Failed);

    public void Refund(decimal amount)
    {
        if (amount <= 0) throw new DomainException("Сумма возврата должна быть больше нуля.");
        if (State is not (PaymentState.Captured or PaymentState.PartiallyRefunded))
            throw new DomainException($"Вернуть деньги можно только по списанному платежу (сейчас: {State}).");
        if (amount > Refundable) throw new DomainException("Сумма возврата больше оставшейся к возврату.");

        RefundedAmount += amount;
        Move(RefundedAmount >= CapturedAmount ? PaymentState.Refunded : PaymentState.PartiallyRefunded);
    }

    /// <summary>Ручная смена состояния администратором (провайдеру не отправляется). Запрещённые переходы остаются запрещёнными.</summary>
    public void ChangeManually(PaymentState next)
    {
        switch (next)
        {
            case PaymentState.Captured: Capture(); break;
            case PaymentState.PartiallyRefunded or PaymentState.Refunded:
                throw new DomainException("Возвраты оформляются отдельной операцией с суммой и причиной.");
            default: Move(next); break;
        }
    }

    private void Move(PaymentState next)
    {
        if (!CanTransitionTo(next))
            throw new DomainException($"Нельзя перевести платёж из состояния «{State}» в «{next}».");
        State = next;
        Touch();
    }

    private void Touch() => UpdatedAt = DateTime.UtcNow;
}

public enum RefundStatus
{
    Succeeded = 0,
    Failed = 1
}

/// <summary>Журнал возвратов: кто, когда, сколько и почему вернул деньги.</summary>
public class PaymentRefund : Entity
{
    private PaymentRefund() { }

    public Guid PaymentId { get; private set; }
    public Guid OrderId { get; private set; }
    public decimal Amount { get; private set; }
    public string Reason { get; private set; } = default!;
    /// <summary>Возврат закрыл всю оплаченную сумму.</summary>
    public bool IsFull { get; private set; }
    public RefundStatus Status { get; private set; }
    public string? ProviderRefundId { get; private set; }
    public string? Error { get; private set; }
    /// <summary>Кто оформил: пользователь или Guid.Empty для системных возвратов (отмена заказа).</summary>
    public Guid ActorId { get; private set; }
    /// <summary>Роль оформившего: Admin, SuperAdmin, Customer или System.</summary>
    public string ActorRole { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static PaymentRefund Create(Guid paymentId, Guid orderId, decimal amount, string reason, bool isFull,
        RefundStatus status, string? providerRefundId, string? error, Guid actorId, string actorRole)
    {
        if (amount <= 0) throw new DomainException("Сумма возврата должна быть больше нуля.");
        if (string.IsNullOrWhiteSpace(reason)) throw new DomainException("Укажите причину возврата.");
        return new PaymentRefund
        {
            PaymentId = paymentId, OrderId = orderId, Amount = amount, Reason = reason.Trim(), IsFull = isFull, Status = status,
            ProviderRefundId = providerRefundId, Error = error, ActorId = actorId, ActorRole = actorRole
        };
    }
}
