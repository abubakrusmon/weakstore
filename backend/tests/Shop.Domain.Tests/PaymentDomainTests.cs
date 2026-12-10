using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using Shop.Domain.Payments;

namespace Shop.Domain.Tests;

public class PaymentStateTests
{
    private static Payment New(decimal amount = 1000m) => Payment.Create(Guid.NewGuid(), "fake", PaymentMethod.Online, amount);

    private static Payment InState(PaymentState state)
    {
        var p = New();
        switch (state)
        {
            case PaymentState.Authorized: p.Authorize("x"); break;
            case PaymentState.Captured: p.Authorize("x"); p.Capture(); break;
            case PaymentState.Voided: p.Void(); break;
            case PaymentState.Failed: p.Fail(); break;
            case PaymentState.PartiallyRefunded: p.Authorize("x"); p.Capture(); p.Refund(100m); break;
            case PaymentState.Refunded: p.Authorize("x"); p.Capture(); p.Refund(1000m); break;
        }
        return p;
    }

    [Fact]
    public void Two_stage_flow_hold_then_capture_then_refunds()
    {
        var p = New();
        p.Authorize("prov-1");
        Assert.Equal(PaymentState.Authorized, p.State);
        Assert.Equal(0m, p.CapturedAmount);

        p.Capture();
        Assert.Equal(PaymentState.Captured, p.State);
        Assert.Equal(1000m, p.CapturedAmount);

        p.Refund(300m);
        Assert.Equal(PaymentState.PartiallyRefunded, p.State);
        Assert.Equal(700m, p.Refundable);

        p.Refund(700m);
        Assert.Equal(PaymentState.Refunded, p.State);
        Assert.Equal(0m, p.Refundable);
    }

    [Fact]
    public void Hold_can_be_voided_and_nothing_is_captured()
    {
        var p = InState(PaymentState.Authorized);
        p.Void();
        Assert.Equal(PaymentState.Voided, p.State);
        Assert.Equal(0m, p.CapturedAmount);
    }

    [Fact]
    public void Cash_payment_can_be_captured_directly_from_pending()
    {
        var p = Payment.Create(Guid.NewGuid(), "cod", PaymentMethod.CashOnDelivery, 500m);
        p.Capture();
        Assert.Equal(PaymentState.Captured, p.State);
    }

    [Theory]
    // Из каждого состояния — все запрещённые переходы.
    [InlineData(PaymentState.Pending, PaymentState.Refunded)]
    [InlineData(PaymentState.Pending, PaymentState.PartiallyRefunded)]
    [InlineData(PaymentState.Authorized, PaymentState.Pending)]
    [InlineData(PaymentState.Authorized, PaymentState.Refunded)]
    [InlineData(PaymentState.Captured, PaymentState.Voided)]
    [InlineData(PaymentState.Captured, PaymentState.Authorized)]
    [InlineData(PaymentState.Captured, PaymentState.Pending)]
    [InlineData(PaymentState.Captured, PaymentState.Failed)]
    [InlineData(PaymentState.Voided, PaymentState.Authorized)]
    [InlineData(PaymentState.Voided, PaymentState.Captured)]
    [InlineData(PaymentState.Failed, PaymentState.Captured)]
    [InlineData(PaymentState.Failed, PaymentState.Authorized)]
    [InlineData(PaymentState.Refunded, PaymentState.Captured)]
    [InlineData(PaymentState.Refunded, PaymentState.PartiallyRefunded)]
    [InlineData(PaymentState.PartiallyRefunded, PaymentState.Voided)]
    [InlineData(PaymentState.PartiallyRefunded, PaymentState.Captured)]
    public void Forbidden_transitions_are_rejected(PaymentState from, PaymentState to)
    {
        var p = InState(from);
        Assert.False(p.CanTransitionTo(to));
        Assert.Throws<DomainException>(() => p.ChangeManually(to));
        Assert.Equal(from, p.State);
    }

    [Fact]
    public void Capture_after_void_is_rejected()
    {
        var p = InState(PaymentState.Voided);
        Assert.Throws<DomainException>(() => p.Capture());
    }

    [Fact]
    public void Void_after_capture_is_rejected()
    {
        var p = InState(PaymentState.Captured);
        Assert.Throws<DomainException>(() => p.Void());
    }

    [Fact]
    public void Cannot_capture_more_than_authorized()
    {
        var p = InState(PaymentState.Authorized);
        Assert.Throws<DomainException>(() => p.Capture(1000.01m));
        Assert.Throws<DomainException>(() => p.Capture(0m));
        Assert.Equal(PaymentState.Authorized, p.State);
    }

    [Fact]
    public void Partial_capture_is_allowed_and_limits_refunds()
    {
        var p = InState(PaymentState.Authorized);
        p.Capture(400m);
        Assert.Equal(400m, p.CapturedAmount);
        Assert.Throws<DomainException>(() => p.Refund(401m));
        p.Refund(400m);
        Assert.Equal(PaymentState.Refunded, p.State);
    }

    [Fact]
    public void Refund_requires_captured_payment_and_valid_amount()
    {
        Assert.Throws<DomainException>(() => InState(PaymentState.Pending).Refund(10m));
        Assert.Throws<DomainException>(() => InState(PaymentState.Authorized).Refund(10m));
        var captured = InState(PaymentState.Captured);
        Assert.Throws<DomainException>(() => captured.Refund(0m));
        Assert.Throws<DomainException>(() => captured.Refund(-5m));
        Assert.Throws<DomainException>(() => captured.Refund(1000.01m));
    }

    [Fact]
    public void Manual_change_cannot_skip_refund_journal()
    {
        var p = InState(PaymentState.Captured);
        Assert.Throws<DomainException>(() => p.ChangeManually(PaymentState.Refunded));
        Assert.Throws<DomainException>(() => p.ChangeManually(PaymentState.PartiallyRefunded));
    }

    [Fact]
    public void Manual_change_allows_valid_transition()
    {
        var p = InState(PaymentState.Authorized);
        p.ChangeManually(PaymentState.Voided);
        Assert.Equal(PaymentState.Voided, p.State);
    }

    [Fact]
    public void Refund_journal_requires_reason_and_positive_amount()
    {
        Assert.Throws<DomainException>(() => PaymentRefund.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, " ", false, RefundStatus.Succeeded, null, null, Guid.NewGuid(), "Admin"));
        Assert.Throws<DomainException>(() => PaymentRefund.Create(Guid.NewGuid(), Guid.NewGuid(), 0m, "брак", false, RefundStatus.Succeeded, null, null, Guid.NewGuid(), "Admin"));
        var ok = PaymentRefund.Create(Guid.NewGuid(), Guid.NewGuid(), 10m, "  брак ", false, RefundStatus.Succeeded, null, null, Guid.NewGuid(), "Admin");
        Assert.Equal("брак", ok.Reason);
    }

    [Fact]
    public void Payment_rejects_negative_amount_and_empty_provider()
    {
        Assert.Throws<DomainException>(() => Payment.Create(Guid.NewGuid(), "fake", PaymentMethod.Online, -1m));
        Assert.Throws<DomainException>(() => Payment.Create(Guid.NewGuid(), " ", PaymentMethod.Online, 1m));
    }
}

public class DeliveryZoneDistrictTests
{
    [Fact]
    public void Zone_without_districts_accepts_any_address()
    {
        var z = DeliveryZone.Create("Все", 10m, null, 0m);
        Assert.True(z.ContainsAddress("Где угодно"));
        Assert.True(z.ContainsAddress(null));
    }

    [Fact]
    public void Zone_with_districts_matches_case_insensitively()
    {
        var z = DeliveryZone.Create("Центр", 10m, null, 0m, districts: ["Сино", " Шохмансур ", "сино"]);
        Assert.Equal(2, z.Districts.Count);
        Assert.True(z.ContainsAddress("Душанбе, район СИНО, ул. Рудаки 1"));
        Assert.True(z.ContainsAddress("шохмансур, 5"));
        Assert.False(z.ContainsAddress("Худжанд, ул. Ленина"));
        Assert.False(z.ContainsAddress(""));
    }

    [Fact]
    public void Negative_amounts_are_rejected()
    {
        Assert.Throws<DomainException>(() => DeliveryZone.Create("X", -1m, null, 0m));
        Assert.Throws<DomainException>(() => DeliveryZone.Create("X", 1m, null, -5m));
    }
}

public class OrderPaymentStatusTests
{
    private static Order NewOrder() =>
        Order.Create(Guid.NewGuid(), DeliveryType.Pickup, PaymentMethod.Online, "Али", "+992900123456", null, null, null, null, null, null, 1000m, 0m, 0m, null, "1234");

    [Fact]
    public void CheckTransition_does_not_change_the_order()
    {
        var o = NewOrder();
        Assert.Throws<DomainException>(() => o.CheckTransition(OrderStatus.Delivered));
        Assert.Equal(OrderStatus.Created, o.Status);
        o.CheckTransition(OrderStatus.AwaitingPayment);
        Assert.Equal(OrderStatus.Created, o.Status);
    }

    [Fact]
    public void Paid_status_keeps_authorized_hold()
    {
        var o = NewOrder();
        o.ChangeStatus(OrderStatus.AwaitingPayment, Guid.NewGuid());
        o.SetPaymentStatus(PaymentStatus.Authorized);
        o.ChangeStatus(OrderStatus.Paid, Guid.NewGuid());
        Assert.Equal(PaymentStatus.Authorized, o.PaymentStatus);
    }

    [Fact]
    public void Paid_status_marks_payment_paid_when_not_held()
    {
        var o = NewOrder();
        o.ChangeStatus(OrderStatus.AwaitingPayment, Guid.NewGuid());
        o.ChangeStatus(OrderStatus.Paid, Guid.NewGuid());
        Assert.Equal(PaymentStatus.Paid, o.PaymentStatus);
    }
}
