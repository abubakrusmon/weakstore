using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Marketing;
using Shop.Domain.Orders;

namespace Shop.Domain.Tests;

public class OrderTests
{
    private static Order NewOrder(DeliveryType type = DeliveryType.Courier) =>
        Order.Create(Guid.NewGuid(), type, PaymentMethod.CashOnDelivery, "Иван", "+79990000000",
            type == DeliveryType.Courier ? "Москва, Тверская 1" : null, null, null, null, null, null, 1000m, 100m, 300m, null, "1234");

    [Fact]
    public void Total_is_subtotal_minus_discount_plus_delivery()
    {
        Assert.Equal(1200m, NewOrder().Total);
    }

    [Fact]
    public void Courier_order_requires_address()
    {
        Assert.Throws<DomainException>(() =>
            Order.Create(Guid.NewGuid(), DeliveryType.Courier, PaymentMethod.Online, "Иван", "+7999", "", null, null, null, null, null, 100, 0, 0, null, "1111"));
    }

    [Fact]
    public void Full_delivery_flow_is_allowed()
    {
        var order = NewOrder();
        var admin = Guid.NewGuid();
        order.ChangeStatus(OrderStatus.Confirmed, admin);
        order.ChangeStatus(OrderStatus.Assembling, admin);
        order.ChangeStatus(OrderStatus.ReadyForDelivery, admin);
        order.AssignCourier(Guid.NewGuid(), admin);
        order.ChangeStatus(OrderStatus.PickedUp, admin);
        order.ChangeStatus(OrderStatus.OnTheWay, admin);
        order.ChangeStatus(OrderStatus.Delivered, admin);

        Assert.True(order.IsFinal);
        Assert.NotNull(order.DeliveredAt);
        Assert.Equal(8, order.History.Count);
    }

    [Fact]
    public void Cannot_skip_statuses()
    {
        var order = NewOrder();
        Assert.Throws<DomainException>(() => order.ChangeStatus(OrderStatus.Delivered, Guid.NewGuid()));
    }

    [Fact]
    public void Cannot_assign_courier_before_order_is_ready()
    {
        var order = NewOrder();
        Assert.Throws<DomainException>(() => order.AssignCourier(Guid.NewGuid(), Guid.NewGuid()));
    }

    [Fact]
    public void Customer_cannot_cancel_after_courier_assigned()
    {
        var order = NewOrder();
        var u = Guid.NewGuid();
        order.ChangeStatus(OrderStatus.Confirmed, u);
        order.ChangeStatus(OrderStatus.Assembling, u);
        order.ChangeStatus(OrderStatus.ReadyForDelivery, u);
        Assert.True(order.CanBeCancelledByCustomer);
        order.AssignCourier(Guid.NewGuid(), u);
        Assert.False(order.CanBeCancelledByCustomer);
    }

    [Fact]
    public void Final_order_cannot_be_forced_into_another_status()
    {
        var order = NewOrder();
        order.ChangeStatus(OrderStatus.Cancelled, Guid.NewGuid());
        Assert.Throws<DomainException>(() => order.ChangeStatus(OrderStatus.Confirmed, Guid.NewGuid(), "x", force: true));
    }

    [Fact]
    public void Pickup_order_can_be_handed_over_without_courier()
    {
        var order = NewOrder(DeliveryType.Pickup);
        var u = Guid.NewGuid();
        order.ChangeStatus(OrderStatus.Confirmed, u);
        order.ChangeStatus(OrderStatus.Assembling, u);
        order.ChangeStatus(OrderStatus.ReadyForDelivery, u);
        order.ChangeStatus(OrderStatus.Delivered, u);
        Assert.Equal(OrderStatus.Delivered, order.Status);
    }
}

public class StockTests
{
    [Fact]
    public void Reserve_reduces_available_but_not_quantity()
    {
        var s = Stock.Create(Guid.NewGuid(), Guid.NewGuid(), 10);
        s.Reserve(4);
        Assert.Equal(6, s.Available);
        Assert.Equal(10, s.Quantity);
    }

    [Fact]
    public void Cannot_reserve_more_than_available()
    {
        var s = Stock.Create(Guid.NewGuid(), Guid.NewGuid(), 3);
        Assert.Throws<DomainException>(() => s.Reserve(4));
    }

    [Fact]
    public void Commit_reduces_quantity_and_reserve()
    {
        var s = Stock.Create(Guid.NewGuid(), Guid.NewGuid(), 10);
        s.Reserve(4);
        s.CommitReserved(4);
        Assert.Equal(6, s.Quantity);
        Assert.Equal(0, s.Reserved);
    }

    [Fact]
    public void Write_off_cannot_touch_reserved_goods()
    {
        var s = Stock.Create(Guid.NewGuid(), Guid.NewGuid(), 5);
        s.Reserve(4);
        Assert.Throws<DomainException>(() => s.WriteOff(2));
    }
}

public class PermissionTests
{
    [Fact]
    public void All_permission_codes_are_unique_and_well_formed()
    {
        var codes = Permissions.All.Select(p => p.Code).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Contains('.', c));
    }

    [Fact]
    public void Role_template_rejects_unknown_permission()
    {
        Assert.Throws<DomainException>(() => RoleTemplate.Create("Тест", null, ["nonexistent.permission"]));
    }

    [Fact]
    public void Role_template_accepts_known_permissions()
    {
        var t = RoleTemplate.Create("Тест", null, [Permissions.Orders.View, Permissions.Orders.View]);
        Assert.Single(t.Permissions);
    }

    [Fact]
    public void Approval_can_be_decided_only_once()
    {
        var r = ApprovalRequest.Create(Guid.NewGuid(), "orders.refund", "{}");
        r.Approve(Guid.NewGuid(), null);
        Assert.Throws<DomainException>(() => r.Reject(Guid.NewGuid(), null));
    }

    [Fact]
    public void Approval_is_single_use()
    {
        var r = ApprovalRequest.Create(Guid.NewGuid(), "orders.refund", "{}");
        r.Approve(Guid.NewGuid(), null);
        r.Consume();
        Assert.Throws<DomainException>(() => r.Consume());
    }
}

public class RestrictionTests
{
    [Fact]
    public void Hours_window_works_across_midnight()
    {
        var r = new AdminRestriction { AllowedHourFromUtc = 22, AllowedHourToUtc = 6 };
        Assert.True(r.IsHourAllowed(new DateTime(2026, 1, 1, 23, 0, 0)));
        Assert.True(r.IsHourAllowed(new DateTime(2026, 1, 1, 3, 0, 0)));
        Assert.False(r.IsHourAllowed(new DateTime(2026, 1, 1, 12, 0, 0)));
    }

    [Fact]
    public void No_ip_list_means_any_ip()
    {
        Assert.True(new AdminRestriction().IsIpAllowed("1.2.3.4"));
        Assert.False(new AdminRestriction { AllowedIps = ["10.0.0.1"] }.IsIpAllowed("1.2.3.4"));
    }

    [Fact]
    public void Expired_access_is_detected()
    {
        var r = new AdminRestriction { AccessExpiresAt = DateTime.UtcNow.AddDays(-1) };
        Assert.True(r.IsExpired(DateTime.UtcNow));
    }
}

public class PromoAndZoneTests
{
    [Fact]
    public void Percent_promo_discounts_subtotal()
    {
        var p = PromoCode.Create("sale10", PromoType.Percent, 10, 0, null, null, null, Guid.NewGuid());
        Assert.Equal("SALE10", p.Code);
        Assert.Equal(100m, p.CalculateDiscount(1000m));
    }

    [Fact]
    public void Promo_respects_min_amount_and_expiry()
    {
        var p = PromoCode.Create("A", PromoType.FixedAmount, 200, 1000, null, DateTime.UtcNow.AddDays(-1), null, Guid.NewGuid());
        Assert.NotNull(p.CheckApplicable(5000, DateTime.UtcNow)); // истёк
        var q = PromoCode.Create("B", PromoType.FixedAmount, 200, 1000, null, null, null, Guid.NewGuid());
        Assert.NotNull(q.CheckApplicable(500, DateTime.UtcNow)); // мало
        Assert.Null(q.CheckApplicable(1500, DateTime.UtcNow));
    }

    [Fact]
    public void Free_delivery_above_threshold()
    {
        var z = DeliveryZone.Create("Центр", 300, 3000, 500);
        Assert.Equal(300m, z.CalculatePrice(1000));
        Assert.Equal(0m, z.CalculatePrice(3000));
    }

    [Fact]
    public void Slot_cannot_be_overbooked()
    {
        var s = DeliverySlot.Create(Guid.NewGuid(), DateOnly.FromDateTime(DateTime.UtcNow), new TimeOnly(10, 0), new TimeOnly(12, 0), 1);
        s.Book();
        Assert.Throws<DomainException>(() => s.Book());
    }
}
