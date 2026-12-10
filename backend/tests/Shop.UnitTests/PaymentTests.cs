using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Orders;
using Shop.Application.Features.SuperAdmin;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Delivery;
using Shop.Domain.Marketing;
using Shop.Domain.Orders;
using Shop.Domain.Payments;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;

namespace Shop.UnitTests;

/// <summary>Часть 7: оформление заказа, оплата (холд/списание/отмена), возвраты, чеки, идемпотентность.</summary>
public class PaymentTests
{
    private const string Phone = "+992900123456";

    private sealed class Ctx : IDisposable
    {
        public Env E { get; } = new();
        public AppDbContext Db => E.Db;
        public Guid UserId { get; }
        public ProductVariant Variant { get; }
        public DeliveryZone Zone { get; }
        public FakeProvider Provider => E.Provider;

        public Ctx()
        {
            var user = E.AddUser(UserType.Customer, "buyer@example.com").GetAwaiter().GetResult();
            UserId = user.Id;
            E.Current.UserId = UserId;
            E.Current.Type = UserType.Customer;

            var cat = Category.Create("Аксессуары", "acc");
            Db.Categories.Add(cat);
            var product = Product.Create(cat.Id, null, "Кабель", "cable", null);
            Variant = product.AddVariant("CB-1", "1 м", 1000m, null);
            Db.Products.Add(product);
            product.SetStatus(ProductStatus.Published);

            var wh = Warehouse.Create("Основной", null);
            Db.Warehouses.Add(wh);
            Db.Stocks.Add(Stock.Create(Variant.Id, wh.Id, 10));
            Zone = DeliveryZone.Create("Центр", 15m, null, 0m);
            Db.DeliveryZones.Add(Zone);
            Db.SaveChanges();
        }

        public CartService Carts => new(Db, E.Current);
        public Task AddToCart(int qty = 1) => new AddToCartHandler(Carts, Db).Handle(new AddToCartCommand(null, Variant.Id, qty), default);

        public static CheckoutCommand Cmd(PaymentMethod method, DeliveryType type = DeliveryType.Pickup, string phone = Phone, string? address = null,
            Guid? addressId = null, string? code = null, string? key = null) =>
            new(type, method, "Али", phone, address, null, null, null, null, null, addressId, code, key);

        public async Task<Result<CheckoutResult>> Checkout(CheckoutCommand cmd, int qty = 1)
        {
            await AddToCart(qty);
            return await E.Checkout.Handle(cmd, default);
        }

        public async Task<Order> Place(PaymentMethod method, int qty = 1)
        {
            var r = await Checkout(Cmd(method), qty);
            Assert.True(r.IsSuccess, r.Error?.Message);
            return await LoadOrder(r.Value!.Order.Id);
        }

        public Task<Order> LoadOrder(Guid id) => Db.Orders.Include(o => o.Items).Include(o => o.History).FirstAsync(o => o.Id == id);

        public Task<Result<Unit>> Webhook(Guid orderId, PaymentEvent ev = PaymentEvent.Authorized) =>
            new ConfirmPaymentHandler(Db, E.Statuses, E.Payments).Handle(new ConfirmPaymentCommand(orderId, "prov-1", ev), default);

        public Payment PaymentOf(Guid orderId) => Db.Payments.AsNoTracking().Single(p => p.OrderId == orderId);

        public async Task<Guid> AdminWith(params string[] permissions)
        {
            var admin = await E.AddUser(UserType.Admin, $"adm{Guid.NewGuid():N}@x.ru");
            foreach (var p in permissions)
                Db.PermissionOverrides.Add(new UserPermissionOverride { UserId = admin.Id, PermissionCode = p, Effect = PermissionEffect.Allow });
            await Db.SaveChangesAsync();
            return admin.Id;
        }

        public void ActAs(Guid id, UserType type) { E.Current.UserId = id; E.Current.Type = type; }

        public async Task GiveBonus(int amount, int spend)
        {
            Db.BonusTransactions.Add(BonusTransaction.Credit(UserId, BonusType.Adjust, amount, DateTime.UtcNow.AddDays(30), null, "тест"));
            await Db.SaveChangesAsync();
            await new SetCartBonusHandler(Carts, E.Current).Handle(new SetCartBonusCommand(null, spend), default);
        }

        public Task<int> Balance() => new BonusService(Db).GetBalanceAsync(UserId, default);

        public AdminRefundHandler RefundHandler => new(Db, E.RealPermissions, E.Current, E.Payments, new ApprovalService(Db), E.AuditLog);
        public AdminChangePaymentStateHandler ManualHandler => new(Db, E.RealPermissions, E.Current, E.AuditLog);
        public UnpaidOrderCleaner Cleaner => new(Db, E.Statuses, Microsoft.Extensions.Options.Options.Create(E.PayOptions));

        public void Dispose() => E.Dispose();
    }

    private static readonly string[] RefundPerms = [Permissions.Payments.Refund, Permissions.Payments.View, Permissions.Orders.View];

    /// <summary>Оплаченный (списанный) онлайн-заказ на qty штук по 1000 и админ с указанными правами.</summary>
    private static async Task<(Ctx C, Order Order, Guid AdminId)> CapturedOrder(string[]? perms = null, int qty = 3)
    {
        var c = new Ctx();
        c.E.PayOptions.TwoStage = false;
        var order = await c.Place(PaymentMethod.Online, qty);
        await c.Webhook(order.Id);
        var adminId = await c.AdminWith(perms ?? RefundPerms);
        c.ActAs(adminId, UserType.Admin);
        return (c, await c.LoadOrder(order.Id), adminId);
    }

    // ---------------------------------------------------------------- Оформление

    [Fact]
    public async Task Checkout_online_creates_awaiting_order_payment_and_returns_url_and_reserves_stock()
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.Online));

        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(OrderStatus.AwaitingPayment, r.Value!.Order.Status);
        Assert.NotNull(r.Value.PaymentUrl);
        Assert.Null(r.Value.PaymentError);
        var pay = c.PaymentOf(r.Value.Order.Id);
        Assert.Equal(PaymentState.Pending, pay.State);
        Assert.Equal("fake", pay.Provider);
        Assert.NotNull(pay.ProviderPaymentId);
        Assert.Equal(1000m, pay.Amount);
        Assert.Equal(1, c.Db.Stocks.Single().Reserved);
    }

    [Fact]
    public async Task Checkout_cash_confirms_immediately_with_pending_cod_payment()
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery));

        Assert.Equal(OrderStatus.Confirmed, r.Value!.Order.Status);
        Assert.Null(r.Value.PaymentUrl);
        var pay = c.PaymentOf(r.Value.Order.Id);
        Assert.Equal("cod", pay.Provider);
        Assert.Equal(PaymentState.Pending, pay.State);
        Assert.DoesNotContain("create", c.Provider.Calls);
    }

    [Fact]
    public async Task Checkout_card_on_delivery_works_like_cash()
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CardOnDelivery));
        Assert.Equal(OrderStatus.Confirmed, r.Value!.Order.Status);
        Assert.Equal(PaymentMethod.CardOnDelivery, c.PaymentOf(r.Value.Order.Id).Method);
    }

    [Fact]
    public async Task Checkout_requires_login()
    {
        using var c = new Ctx();
        c.E.Current.UserId = null;
        var r = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery), default);
        Assert.Equal(ErrorType.Unauthorized, r.Error!.Type);
    }

    [Theory]
    [InlineData("+79001234567")]
    [InlineData("12345")]
    [InlineData("")]
    public async Task Checkout_rejects_non_tajik_phone(string phone)
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, phone: phone));
        Assert.Equal("bad_phone", r.Error!.Code);
        Assert.Empty(c.Db.Orders);
    }

    [Fact]
    public async Task Checkout_normalizes_phone_without_country_code()
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, phone: "900 12 34 56"));
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal("+992900123456", r.Value!.Order.ContactPhone);
    }

    [Fact]
    public async Task Checkout_rejects_empty_cart_blank_name_and_unknown_method()
    {
        using var c = new Ctx();
        var empty = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery), default);
        Assert.Equal("cart_empty", empty.Error!.Code);

        await c.AddToCart();
        var noName = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery) with { ContactName = " " }, default);
        Assert.Equal("contact_name_required", noName.Error!.Code);

        var badMethod = await c.E.Checkout.Handle(Ctx.Cmd((PaymentMethod)99), default);
        Assert.Equal("bad_payment_method", badMethod.Error!.Code);
        Assert.Empty(c.Db.Orders);
    }

    [Fact]
    public async Task Checkout_does_not_sell_more_than_is_in_stock()
    {
        using var c = new Ctx();
        await c.AddToCart(3);
        c.Db.Stocks.Single().Reserve(8); // остальное разобрали другие покупатели: свободно 2 шт.
        await c.Db.SaveChangesAsync();
        var tooMany = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery), default);
        Assert.Equal("not_enough_stock", tooMany.Error!.Code);
    }

    // ---------------------------------------------------------------- Адрес и зона

    [Fact]
    public async Task Courier_checkout_uses_saved_address_and_zone_price()
    {
        using var c = new Ctx();
        var address = Address.Create(c.UserId, "Душанбе, Сино, Рудаки 1", null, null, null, null, null, null, null, true);
        c.Db.Addresses.Add(address);
        await c.Db.SaveChangesAsync();

        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier, addressId: address.Id));
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal("Душанбе, Сино, Рудаки 1", r.Value!.Order.AddressText);
        Assert.Equal(15m, r.Value.Order.DeliveryPrice);
        Assert.Equal(1015m, r.Value.Order.Total);
    }

    [Fact]
    public async Task Courier_checkout_rejects_someone_elses_address()
    {
        using var c = new Ctx();
        var other = await c.E.AddUser(UserType.Customer, "other@example.com");
        var foreign = Address.Create(other.Id, "Чужой адрес", null, null, null, null, null, null, null, true);
        c.Db.Addresses.Add(foreign);
        await c.Db.SaveChangesAsync();

        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier, addressId: foreign.Id));
        Assert.Equal("address_not_found", r.Error!.Code);
        Assert.Empty(c.Db.Orders);
    }

    [Fact]
    public async Task Courier_checkout_requires_address()
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier));
        Assert.Equal("address_required", r.Error!.Code);
    }

    [Fact]
    public async Task Address_outside_zone_districts_is_rejected_with_clear_error()
    {
        using var c = new Ctx();
        c.Db.DeliveryZones.RemoveRange(c.Db.DeliveryZones);
        c.Db.DeliveryZones.Add(DeliveryZone.Create("Центр", 15m, null, 0m, null, ["Сино", "Шохмансур"]));
        await c.Db.SaveChangesAsync();

        var outside = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier, address: "Худжанд, Ленина 5"));
        Assert.Equal("out_of_zone", outside.Error!.Code);
        Assert.Contains("вне зоны", outside.Error.Message);
        Assert.Empty(c.Db.Orders);
        Assert.Equal(0, c.Db.Stocks.Single().Reserved);

        var inside = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier, address: "Душанбе, Сино, Рудаки 1"), default);
        Assert.True(inside.IsSuccess, inside.Error?.Message);
    }

    [Fact]
    public async Task Pickup_does_not_need_zone_or_address()
    {
        using var c = new Ctx();
        c.Db.DeliveryZones.RemoveRange(c.Db.DeliveryZones);
        await c.Db.SaveChangesAsync();
        Assert.True((await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery))).IsSuccess);
    }

    [Fact]
    public async Task No_active_zones_means_delivery_unavailable()
    {
        using var c = new Ctx();
        c.Db.DeliveryZones.RemoveRange(c.Db.DeliveryZones);
        await c.Db.SaveChangesAsync();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier, address: "Душанбе"));
        Assert.Equal("zone_not_found", r.Error!.Code);
    }

    [Fact]
    public async Task Zone_checker_prefers_matching_district_zone_over_open_zone()
    {
        using var c = new Ctx();
        var sino = DeliveryZone.Create("Сино", 25m, null, 0m, null, ["Сино"]);
        c.Db.DeliveryZones.Add(sino);
        await c.Db.SaveChangesAsync();

        var hit = await c.E.ZoneChecker.CheckAsync(new ZoneCheckRequest("Душанбе, Сино", null, null, null), default);
        Assert.Equal(sino.Id, hit.Value!.Id);
        var open = await c.E.ZoneChecker.CheckAsync(new ZoneCheckRequest("Где-то ещё", null, null, null), default);
        Assert.Equal(c.Zone.Id, open.Value!.Id);
        var wrongExplicit = await c.E.ZoneChecker.CheckAsync(new ZoneCheckRequest("Не оно", null, null, sino.Id), default);
        Assert.Equal("out_of_zone", wrongExplicit.Error!.Code);
        var unknown = await c.E.ZoneChecker.CheckAsync(new ZoneCheckRequest("Сино", null, null, Guid.NewGuid()), default);
        Assert.Equal("zone_not_found", unknown.Error!.Code);
    }

    [Fact]
    public async Task CheckDelivery_handler_reports_zone_or_error()
    {
        using var c = new Ctx();
        var h = new CheckDeliveryHandler(c.E.ZoneChecker);
        var ok = await h.Handle(new CheckDeliveryQuery("Душанбе", null, null, null), default);
        Assert.Equal("Центр", ok.Value!.ZoneName);
        Assert.Equal("TJS", ok.Value.Currency);
        var empty = await h.Handle(new CheckDeliveryQuery(" ", null, null, null), default);
        Assert.Equal("address_required", empty.Error!.Code);
    }

    // ---------------------------------------------------------------- Дорогие заказы

    private static async Task<string> RequestCode(Ctx c)
    {
        var h = new SendOrderPhoneCodeHandler(c.Db, c.E.Tokens, c.E.Sms, c.E.Current, c.E.Opts);
        var r = await h.Handle(new SendOrderPhoneCodeCommand(Phone), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        return c.E.Sms.LastCode();
    }

    [Theory]
    [InlineData(PaymentMethod.CashOnDelivery)]
    [InlineData(PaymentMethod.CardOnDelivery)]
    public async Task Expensive_order_paid_to_courier_requires_phone_code(PaymentMethod method)
    {
        using var c = new Ctx();
        c.E.PayOptions.HighValueThreshold = 500m;

        var r = await c.Checkout(Ctx.Cmd(method));
        Assert.Equal("phone_verification_required", r.Error!.Code);
        Assert.Empty(c.Db.Orders);
        Assert.Equal(0, c.Db.Stocks.Single().Reserved);
    }

    [Fact]
    public async Task Expensive_order_with_wrong_code_is_rejected_and_attempt_is_counted()
    {
        using var c = new Ctx();
        c.E.PayOptions.HighValueThreshold = 500m;
        await RequestCode(c);

        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, code: "000000"));
        Assert.Equal("phone_code_invalid", r.Error!.Code);
        Assert.Equal(1, c.Db.OtpCodes.Single().Attempts);
        Assert.Empty(c.Db.Orders);
    }

    [Fact]
    public async Task Expensive_order_with_valid_code_succeeds_and_code_is_single_use()
    {
        using var c = new Ctx();
        c.E.PayOptions.HighValueThreshold = 500m;
        var code = await RequestCode(c);

        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, code: code));
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.NotNull(c.Db.OtpCodes.Single().UsedAt);

        var again = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, code: code));
        Assert.Equal("phone_code_invalid", again.Error!.Code);
    }

    [Fact]
    public async Task Expensive_order_paid_online_needs_no_code()
    {
        using var c = new Ctx();
        c.E.PayOptions.HighValueThreshold = 500m;
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.Online));
        Assert.True(r.IsSuccess, r.Error?.Message);
    }

    [Fact]
    public async Task Order_exactly_at_threshold_is_not_expensive()
    {
        using var c = new Ctx();
        c.E.PayOptions.HighValueThreshold = 1000m;
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery));
        Assert.True(r.IsSuccess, r.Error?.Message);
    }

    [Fact]
    public async Task Login_code_cannot_confirm_an_order()
    {
        using var c = new Ctx();
        c.E.PayOptions.HighValueThreshold = 500m;
        c.Db.OtpCodes.Add(OtpCode.Create(Phone, c.E.Tokens.HashToken($"{Phone}:123456"), DateTime.UtcNow.AddMinutes(5), null));
        await c.Db.SaveChangesAsync();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, code: "123456"));
        Assert.Equal("phone_code_invalid", r.Error!.Code);
    }

    [Fact]
    public async Task Phone_code_sending_validates_phone_cooldown_and_login()
    {
        using var c = new Ctx();
        var h = new SendOrderPhoneCodeHandler(c.Db, c.E.Tokens, c.E.Sms, c.E.Current, c.E.Opts);

        Assert.Equal("bad_phone", (await h.Handle(new SendOrderPhoneCodeCommand("+79001234567"), default)).Error!.Code);
        Assert.True((await h.Handle(new SendOrderPhoneCodeCommand(Phone), default)).IsSuccess);
        Assert.Single(c.E.Sms.Sent);
        Assert.Equal("otp_cooldown", (await h.Handle(new SendOrderPhoneCodeCommand(Phone), default)).Error!.Code);

        c.E.Current.UserId = null;
        Assert.Equal(ErrorType.Unauthorized, (await h.Handle(new SendOrderPhoneCodeCommand(Phone), default)).Error!.Type);
    }

    [Fact]
    public async Task Phone_code_sending_is_rate_limited_per_hour()
    {
        using var c = new Ctx();
        c.E.Options.OtpResendSeconds = 0;
        var h = new SendOrderPhoneCodeHandler(c.Db, c.E.Tokens, c.E.Sms, c.E.Current, c.E.Opts);
        for (var i = 0; i < c.E.Options.OtpMaxPerHour; i++) Assert.True((await h.Handle(new SendOrderPhoneCodeCommand(Phone), default)).IsSuccess);
        Assert.Equal("otp_rate_limited", (await h.Handle(new SendOrderPhoneCodeCommand(Phone), default)).Error!.Code);
    }

    // ---------------------------------------------------------------- Идемпотентность

    [Fact]
    public async Task Same_idempotency_key_returns_same_order_and_does_not_charge_twice()
    {
        using var c = new Ctx();
        var first = await c.Checkout(Ctx.Cmd(PaymentMethod.Online, key: "key-1"));
        var second = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.Online, key: "key-1"), default);

        Assert.True(second.IsSuccess, second.Error?.Message);
        Assert.Equal(first.Value!.Order.Id, second.Value!.Order.Id);
        Assert.Single(c.Db.Orders);
        Assert.Single(c.Db.Payments);
        Assert.Single(c.Db.IdempotencyRecords);
        Assert.Equal(1, c.Db.Stocks.Single().Reserved);
        Assert.Single(c.Provider.Calls, x => x == "create");
    }

    [Fact]
    public async Task Same_key_with_different_data_is_a_conflict()
    {
        using var c = new Ctx();
        await c.Checkout(Ctx.Cmd(PaymentMethod.Online, key: "key-2"));
        var other = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery, key: "key-2"), default);
        Assert.Equal("idempotency_key_reused", other.Error!.Code);
        Assert.Single(c.Db.Orders);
    }

    [Fact]
    public async Task Different_keys_create_different_orders()
    {
        using var c = new Ctx();
        var a = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, key: "a"));
        var b = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, key: "b"));
        Assert.NotEqual(a.Value!.Order.Id, b.Value!.Order.Id);
        Assert.Equal(2, c.Db.Orders.Count());
    }

    [Fact]
    public async Task Idempotency_key_of_another_user_is_independent()
    {
        using var c = new Ctx();
        var mine = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, key: "shared"));
        var other = await c.E.AddUser(UserType.Customer, "other@example.com");
        c.E.Current.UserId = other.Id;
        await c.AddToCart();
        var theirs = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery, key: "shared"), default);
        Assert.True(theirs.IsSuccess, theirs.Error?.Message);
        Assert.NotEqual(mine.Value!.Order.Id, theirs.Value!.Order.Id);
    }

    [Fact]
    public async Task Too_long_idempotency_key_is_rejected()
    {
        using var c = new Ctx();
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.CashOnDelivery, key: new string('k', 101)));
        Assert.Equal("bad_idempotency_key", r.Error!.Code);
    }

    // ---------------------------------------------------------------- Провайдер недоступен

    [Fact]
    public async Task Provider_failure_keeps_order_reports_error_and_payment_can_be_retried()
    {
        using var c = new Ctx();
        c.Provider.FailCreate = true;
        var r = await c.Checkout(Ctx.Cmd(PaymentMethod.Online));

        Assert.True(r.IsSuccess);
        Assert.Null(r.Value!.PaymentUrl);
        Assert.NotNull(r.Value.PaymentError);
        Assert.Equal(OrderStatus.AwaitingPayment, r.Value.Order.Status);

        c.Provider.FailCreate = false;
        var retry = await new InitPaymentHandler(c.Db, c.E.Current, c.E.Payments).Handle(new InitPaymentCommand(r.Value.Order.Id), default);
        Assert.True(retry.IsSuccess, retry.Error?.Message);
        Assert.Single(c.Db.Payments);
    }

    [Fact]
    public async Task InitPayment_checks_owner_and_state()
    {
        using var c = new Ctx();
        var cod = await c.Place(PaymentMethod.CashOnDelivery);
        var h = new InitPaymentHandler(c.Db, c.E.Current, c.E.Payments);
        Assert.Equal("not_awaiting_payment", (await h.Handle(new InitPaymentCommand(cod.Id), default)).Error!.Code);

        var online = await c.Place(PaymentMethod.Online);
        c.E.Current.UserId = Guid.NewGuid();
        Assert.Equal(ErrorType.NotFound, (await h.Handle(new InitPaymentCommand(online.Id), default)).Error!.Type);
        c.E.Current.UserId = null;
        Assert.Equal(ErrorType.Unauthorized, (await h.Handle(new InitPaymentCommand(online.Id), default)).Error!.Type);
    }

    // ---------------------------------------------------------------- Холд и вебхук

    [Fact]
    public async Task Webhook_authorizes_payment_holds_money_and_confirms_order()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        var r = await c.Webhook(order.Id);

        Assert.True(r.IsSuccess, r.Error?.Message);
        var fresh = await c.LoadOrder(order.Id);
        Assert.Equal(OrderStatus.Confirmed, fresh.Status);
        Assert.Equal(PaymentStatus.Authorized, fresh.PaymentStatus);
        var pay = c.PaymentOf(order.Id);
        Assert.Equal(PaymentState.Authorized, pay.State);
        Assert.Equal(0m, pay.CapturedAmount);
        Assert.DoesNotContain(c.Provider.Calls, x => x.StartsWith("capture"));
    }

    [Fact]
    public async Task Repeated_webhook_is_idempotent()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);
        var again = await c.Webhook(order.Id);
        Assert.True(again.IsSuccess);
        Assert.Single(c.Db.Payments);
        Assert.Equal(OrderStatus.Confirmed, (await c.LoadOrder(order.Id)).Status);
    }

    [Fact]
    public async Task Webhook_for_unknown_order_is_not_found()
    {
        using var c = new Ctx();
        Assert.Equal(ErrorType.NotFound, (await c.Webhook(Guid.NewGuid())).Error!.Type);
    }

    [Fact]
    public async Task One_stage_mode_captures_right_after_payment()
    {
        using var c = new Ctx();
        c.E.PayOptions.TwoStage = false;
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);

        var pay = c.PaymentOf(order.Id);
        Assert.Equal(PaymentState.Captured, pay.State);
        Assert.Equal(1000m, pay.CapturedAmount);
        Assert.Equal(PaymentStatus.Paid, (await c.LoadOrder(order.Id)).PaymentStatus);
        Assert.Contains("capture:1000", c.Provider.Calls);
    }

    [Fact]
    public async Task One_stage_capture_failure_does_not_confirm_order()
    {
        using var c = new Ctx();
        c.E.PayOptions.TwoStage = false;
        c.Provider.FailCapture = true;
        var order = await c.Place(PaymentMethod.Online);
        var r = await c.Webhook(order.Id);
        Assert.Equal("capture_failed", r.Error!.Code);
        Assert.Equal(OrderStatus.AwaitingPayment, (await c.LoadOrder(order.Id)).Status);
    }

    [Fact]
    public async Task Failed_event_marks_payment_failed_and_order_stays_awaiting()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        Assert.True((await c.Webhook(order.Id, PaymentEvent.Failed)).IsSuccess);
        Assert.Equal(PaymentState.Failed, c.PaymentOf(order.Id).State);
        Assert.Equal(OrderStatus.AwaitingPayment, (await c.LoadOrder(order.Id)).Status);
    }

    [Fact]
    public async Task Late_payment_after_cancel_releases_the_hold_and_keeps_order_cancelled()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.E.Statuses.ApplyAsync(order, OrderStatus.Cancelled, Guid.Empty, "тест", false, default);
        await c.Db.SaveChangesAsync();

        var r = await c.Webhook(order.Id);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(OrderStatus.Cancelled, (await c.LoadOrder(order.Id)).Status);
        Assert.Contains("void", c.Provider.Calls);
    }

    // ---------------------------------------------------------------- Списание при вручении

    [Fact]
    public async Task Delivery_captures_the_held_amount()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online, qty: 2);
        await c.Webhook(order.Id);
        order = await c.LoadOrder(order.Id);

        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Delivered, c.UserId, null, true, default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        await c.Db.SaveChangesAsync();

        var pay = c.PaymentOf(order.Id);
        Assert.Equal(PaymentState.Captured, pay.State);
        Assert.Equal(2000m, pay.CapturedAmount);
        Assert.Contains("capture:2000", c.Provider.Calls);
        Assert.Equal(PaymentStatus.Paid, (await c.LoadOrder(order.Id)).PaymentStatus);
    }

    [Fact]
    public async Task Failed_capture_blocks_delivery_and_leaves_order_untouched()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);
        order = await c.LoadOrder(order.Id);
        c.Provider.FailCapture = true;

        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Delivered, c.UserId, null, true, default);
        Assert.Equal("capture_failed", r.Error!.Code);
        Assert.Equal(OrderStatus.Confirmed, order.Status);
        Assert.Equal(PaymentState.Authorized, c.PaymentOf(order.Id).State);
    }

    [Fact]
    public async Task Cash_order_is_captured_on_delivery_without_provider()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.CashOnDelivery);
        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Delivered, c.UserId, null, true, default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        await c.Db.SaveChangesAsync();

        Assert.Equal(PaymentState.Captured, c.PaymentOf(order.Id).State);
        Assert.Equal(PaymentStatus.Paid, (await c.LoadOrder(order.Id)).PaymentStatus);
        Assert.DoesNotContain(c.Provider.Calls, x => x.StartsWith("capture"));
    }

    [Fact]
    public async Task Partial_delivery_captures_only_delivered_items()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online, qty: 4);
        await c.Webhook(order.Id);
        order = await c.LoadOrder(order.Id);
        order.Items[0].DeliveredQuantity = 3;

        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.PartiallyDelivered, c.UserId, null, true, default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        await c.Db.SaveChangesAsync();
        Assert.Equal(3000m, c.PaymentOf(order.Id).CapturedAmount);
    }

    [Fact]
    public async Task Online_order_without_authorized_payment_cannot_be_delivered()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Delivered, c.UserId, null, true, default);
        Assert.Equal("payment_not_authorized", r.Error!.Code);
        Assert.Equal(OrderStatus.AwaitingPayment, order.Status);
    }

    // ---------------------------------------------------------------- Отмена: холд и резерв

    [Fact]
    public async Task Cancel_voids_hold_releases_stock_and_marks_payment_voided()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);
        order = await c.LoadOrder(order.Id);
        Assert.Equal(1, c.Db.Stocks.Single().Reserved);

        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Cancelled, c.UserId, "передумал", false, default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        await c.Db.SaveChangesAsync();

        Assert.Equal(PaymentState.Voided, c.PaymentOf(order.Id).State);
        Assert.Equal(PaymentStatus.Voided, (await c.LoadOrder(order.Id)).PaymentStatus);
        Assert.Equal(0, c.Db.Stocks.Single().Reserved);
        Assert.Contains("void", c.Provider.Calls);
        Assert.Empty(c.Db.PaymentRefunds);
    }

    [Fact]
    public async Task Failed_void_blocks_cancellation_so_money_is_not_lost()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);
        order = await c.LoadOrder(order.Id);
        c.Provider.FailVoid = true;

        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Cancelled, c.UserId, null, false, default);
        Assert.Equal("void_failed", r.Error!.Code);
        Assert.Equal(OrderStatus.Confirmed, order.Status);
        Assert.Equal(1, c.Db.Stocks.Single().Reserved);
        Assert.Equal(PaymentState.Authorized, c.PaymentOf(order.Id).State);
    }

    [Fact]
    public async Task Cancel_of_unpaid_order_closes_payment_and_releases_reserve()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        Assert.True((await c.E.Statuses.ApplyAsync(order, OrderStatus.Cancelled, c.UserId, null, false, default)).IsSuccess);
        await c.Db.SaveChangesAsync();
        Assert.Equal(PaymentState.Voided, c.PaymentOf(order.Id).State);
        Assert.Equal(0, c.Db.Stocks.Single().Reserved);
    }

    [Fact]
    public async Task Cancel_of_captured_online_order_refunds_everything_and_returns_bonus()
    {
        using var c = new Ctx();
        c.E.PayOptions.TwoStage = false;
        await c.AddToCart();
        await c.GiveBonus(200, 200);
        var placed = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.Online), default);
        Assert.True(placed.IsSuccess, placed.Error?.Message);
        var order = await c.LoadOrder(placed.Value!.Order.Id);
        Assert.Equal(200, order.BonusSpent);
        Assert.Equal(800m, order.Total);
        await c.Webhook(order.Id);
        order = await c.LoadOrder(order.Id);

        var r = await c.E.Statuses.ApplyAsync(order, OrderStatus.Cancelled, c.UserId, "отмена", false, default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        await c.Db.SaveChangesAsync();

        var refund = Assert.Single(c.Db.PaymentRefunds);
        Assert.Equal(800m, refund.Amount);
        Assert.True(refund.IsFull);
        Assert.Equal("Customer", refund.ActorRole);
        Assert.Equal(PaymentState.Refunded, c.PaymentOf(order.Id).State);
        Assert.Equal(PaymentStatus.Refunded, (await c.LoadOrder(order.Id)).PaymentStatus);
        Assert.Equal(200, await c.Balance());
    }

    [Fact]
    public async Task Customer_cancel_handler_voids_hold_for_paid_order()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);
        var r = await new CancelMyOrderHandler(c.Db, c.E.Current, c.E.Statuses).Handle(new CancelMyOrderCommand(order.Id), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(PaymentState.Voided, c.PaymentOf(order.Id).State);
    }

    // ---------------------------------------------------------------- Автоотмена

    [Fact]
    public async Task Cleaner_cancels_only_expired_online_orders_and_releases_reserve()
    {
        using var c = new Ctx();
        var online = await c.Place(PaymentMethod.Online);
        var cash = await c.Place(PaymentMethod.CashOnDelivery);
        Assert.Equal(2, c.Db.Stocks.Single().Reserved);

        Assert.Equal(0, (await c.Cleaner.CancelExpiredAsync(DateTime.UtcNow.AddMinutes(10), default)).Cancelled);

        var later = await c.Cleaner.CancelExpiredAsync(DateTime.UtcNow.AddMinutes(31), default);
        Assert.Equal(1, later.Cancelled);
        Assert.Equal(OrderStatus.Cancelled, (await c.LoadOrder(online.Id)).Status);
        Assert.Equal(OrderStatus.Confirmed, (await c.LoadOrder(cash.Id)).Status);
        Assert.Equal(1, c.Db.Stocks.Single().Reserved);
        Assert.Equal(PaymentState.Voided, c.PaymentOf(online.Id).State);
    }

    [Fact]
    public async Task Cleaner_respects_configured_timeout_and_ignores_paid_orders()
    {
        using var c = new Ctx();
        c.E.PayOptions.UnpaidTimeoutMinutes = 120;
        var paid = await c.Place(PaymentMethod.Online);
        await c.Webhook(paid.Id);
        var unpaid = await c.Place(PaymentMethod.Online);

        Assert.Equal(0, (await c.Cleaner.CancelExpiredAsync(DateTime.UtcNow.AddMinutes(60), default)).Cancelled);
        Assert.Equal(1, (await c.Cleaner.CancelExpiredAsync(DateTime.UtcNow.AddMinutes(121), default)).Cancelled);
        Assert.Equal(OrderStatus.Cancelled, (await c.LoadOrder(unpaid.Id)).Status);
        Assert.Equal(OrderStatus.Confirmed, (await c.LoadOrder(paid.Id)).Status);
    }

    [Fact]
    public async Task Cleaner_returns_bonus_of_expired_order()
    {
        using var c = new Ctx();
        await c.AddToCart();
        await c.GiveBonus(100, 100);
        var placed = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.Online), default);
        Assert.True(placed.IsSuccess, placed.Error?.Message);
        Assert.Equal(0, await c.Balance());

        await c.Cleaner.CancelExpiredAsync(DateTime.UtcNow.AddHours(1), default);
        Assert.Equal(100, await c.Balance());
    }

    // ---------------------------------------------------------------- Возвраты

    [Fact]
    public async Task Partial_refund_is_journaled_with_reason_and_role()
    {
        var (c, order, adminId) = await CapturedOrder();
        using var _ = c;

        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 500m, "Царапина на корпусе"), default);
        Assert.True(r.IsSuccess, r.Error?.Message);

        var entry = Assert.Single(c.Db.PaymentRefunds);
        Assert.Equal(500m, entry.Amount);
        Assert.False(entry.IsFull);
        Assert.Equal("Царапина на корпусе", entry.Reason);
        Assert.Equal(adminId, entry.ActorId);
        Assert.Equal("Admin", entry.ActorRole);
        Assert.Equal(RefundStatus.Succeeded, entry.Status);
        Assert.Equal(PaymentState.PartiallyRefunded, c.PaymentOf(order.Id).State);
        Assert.Equal(PaymentStatus.PartiallyRefunded, (await c.LoadOrder(order.Id)).PaymentStatus);
        Assert.Contains("refund:500", c.Provider.Calls);
        Assert.Contains(c.Db.AuditLogs, a => a.Action == "payments.refund");
    }

    [Fact]
    public async Task Full_refund_without_amount_returns_remaining_and_gives_bonuses_back()
    {
        using var c = new Ctx();
        c.E.PayOptions.TwoStage = false;
        await c.AddToCart(3);
        await c.GiveBonus(300, 300);
        var placed = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.Online), default);
        var orderId = placed.Value!.Order.Id;
        await c.Webhook(orderId);
        c.ActAs(await c.AdminWith(RefundPerms), UserType.Admin);

        Assert.True((await c.RefundHandler.Handle(new AdminRefundCommand(orderId, 700m, "часть"), default)).IsSuccess);
        var rest = await c.RefundHandler.Handle(new AdminRefundCommand(orderId, null, "остаток"), default);
        Assert.True(rest.IsSuccess, rest.Error?.Message);

        Assert.Equal(2, c.Db.PaymentRefunds.Count());
        Assert.Contains(c.Db.PaymentRefunds, x => x.IsFull && x.Amount == 2000m); // 3000 − 300 баллов − 700
        Assert.Equal(PaymentState.Refunded, c.PaymentOf(orderId).State);
        Assert.Equal(PaymentStatus.Refunded, (await c.LoadOrder(orderId)).PaymentStatus);
        Assert.Equal(300, await c.Balance());
    }

    [Fact]
    public async Task Refund_cannot_exceed_remaining_amount()
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 3000.01m, "много"), default);
        Assert.Equal("refund_too_large", r.Error!.Code);
        Assert.Empty(c.Db.PaymentRefunds);

        await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 2500m, "ок"), default);
        var over = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 501m, "ещё"), default);
        Assert.Equal("refund_too_large", over.Error!.Code);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Refund_requires_reason(string? reason)
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, reason), default);
        Assert.Equal("reason_required", r.Error!.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-10)]
    public async Task Refund_requires_positive_amount(int amount)
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, amount, "причина"), default);
        Assert.Equal(ErrorType.Validation, r.Error!.Type);
    }

    [Fact]
    public async Task Refund_requires_permission()
    {
        var (c, order, _) = await CapturedOrder([Permissions.Payments.View, Permissions.Orders.View]);
        using var _ = c;
        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "причина"), default);
        Assert.Equal(ErrorType.Forbidden, r.Error!.Type);
        Assert.Empty(c.Db.PaymentRefunds);
    }

    [Fact]
    public async Task Refund_is_forbidden_for_customer_and_anonymous()
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        c.ActAs(c.UserId, UserType.Customer);
        Assert.Equal(ErrorType.Forbidden, (await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "х"), default)).Error!.Type);
        c.E.Current.UserId = null;
        Assert.Equal(ErrorType.Unauthorized, (await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "х"), default)).Error!.Type);
    }

    [Fact]
    public async Task Refund_needs_captured_payment()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id); // холд, деньги ещё не списаны
        c.ActAs(await c.AdminWith(RefundPerms), UserType.Admin);
        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "причина"), default);
        Assert.Equal("nothing_to_refund", r.Error!.Code);
    }

    [Fact]
    public async Task Provider_refusal_keeps_payment_but_logs_failed_attempt()
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        c.Provider.FailRefund = true;
        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "причина"), default);
        Assert.Equal("refund_failed", r.Error!.Code);

        Assert.Equal(RefundStatus.Failed, Assert.Single(c.Db.PaymentRefunds).Status);
        Assert.Equal(PaymentState.Captured, c.PaymentOf(order.Id).State);
        Assert.Equal(0m, c.PaymentOf(order.Id).RefundedAmount);
    }

    [Fact]
    public async Task Refund_above_admin_limit_needs_superadmin_approval()
    {
        var (c, order, adminId) = await CapturedOrder();
        using var _ = c;
        var admin = await c.Db.Users.Include(u => u.Restriction).FirstAsync(u => u.Id == adminId);
        admin.Restriction = new AdminRestriction { UserId = adminId, MaxRefundAmount = 100m };
        await c.Db.SaveChangesAsync();

        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 500m, "причина"), default);
        Assert.Equal("approval_required", r.Error!.Code);
        Assert.Contains("сомони", r.Error.Message);
        Assert.Empty(c.Db.PaymentRefunds);
        Assert.Single(c.Db.ApprovalRequests);

        var small = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "в пределах"), default);
        Assert.True(small.IsSuccess, small.Error?.Message);
    }

    [Fact]
    public async Task Cash_refund_does_not_call_provider()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.CashOnDelivery);
        await c.E.Statuses.ApplyAsync(order, OrderStatus.Delivered, c.UserId, null, true, default);
        await c.Db.SaveChangesAsync();
        c.ActAs(await c.AdminWith(RefundPerms), UserType.Admin);

        var r = await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 200m, "возврат наличными"), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.DoesNotContain(c.Provider.Calls, x => x.StartsWith("refund"));
        Assert.Equal("manual", c.Db.PaymentRefunds.Single().ProviderRefundId);
    }

    // ---------------------------------------------------------------- Ручная смена статуса оплаты

    [Fact]
    public async Task Manual_payment_status_change_needs_its_own_permission()
    {
        var (c, order, _) = await CapturedOrder(RefundPerms);
        using var _ = c;
        var r = await c.ManualHandler.Handle(new AdminChangePaymentStateCommand(c.PaymentOf(order.Id).Id, PaymentState.Voided, "комментарий"), default);
        Assert.Equal(ErrorType.Forbidden, r.Error!.Type);
    }

    [Fact]
    public async Task Manual_change_requires_comment_and_writes_audit()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.Online);
        await c.Webhook(order.Id);
        var adminId = await c.AdminWith(Permissions.Payments.ChangeStatusManual, Permissions.Payments.View, Permissions.Orders.View);
        c.ActAs(adminId, UserType.Admin);
        var paymentId = c.PaymentOf(order.Id).Id;

        var noComment = await c.ManualHandler.Handle(new AdminChangePaymentStateCommand(paymentId, PaymentState.Captured, " "), default);
        Assert.Equal("comment_required", noComment.Error!.Code);

        var ok = await c.ManualHandler.Handle(new AdminChangePaymentStateCommand(paymentId, PaymentState.Captured, "Деньги получены на счёт"), default);
        Assert.True(ok.IsSuccess, ok.Error?.Message);
        Assert.Equal(PaymentState.Captured, ok.Value!.State);
        Assert.Equal(PaymentStatus.Paid, (await c.LoadOrder(order.Id)).PaymentStatus);
        var log = Assert.Single(c.Db.AuditLogs, a => a.Action == "payments.change_status");
        Assert.Equal(adminId, log.UserId);
    }

    [Fact]
    public async Task Manual_change_rejects_forbidden_transitions_and_unknown_payment()
    {
        var (c, order, _) = await CapturedOrder([Permissions.Payments.ChangeStatusManual, Permissions.Payments.View, Permissions.Orders.View]);
        using var _ = c;
        var id = c.PaymentOf(order.Id).Id;

        Assert.Equal("bad_payment_transition", (await c.ManualHandler.Handle(new AdminChangePaymentStateCommand(id, PaymentState.Voided, "нельзя"), default)).Error!.Code);
        Assert.Equal("bad_payment_transition", (await c.ManualHandler.Handle(new AdminChangePaymentStateCommand(id, PaymentState.Refunded, "в обход журнала"), default)).Error!.Code);
        Assert.Equal(PaymentState.Captured, c.PaymentOf(order.Id).State);

        var missing = await c.ManualHandler.Handle(new AdminChangePaymentStateCommand(Guid.NewGuid(), PaymentState.Voided, "нет такого"), default);
        Assert.Equal(ErrorType.NotFound, missing.Error!.Type);
    }

    // ---------------------------------------------------------------- Просмотр платежей

    [Fact]
    public async Task Payment_list_requires_view_permission_and_filters()
    {
        using var c = new Ctx();
        var online = await c.Place(PaymentMethod.Online);
        await c.Webhook(online.Id);
        await c.Place(PaymentMethod.CashOnDelivery);

        var list = new AdminListPaymentsHandler(c.Db, c.E.RealPermissions, c.E.Current);
        c.ActAs(c.UserId, UserType.Customer);
        Assert.Equal(ErrorType.Forbidden, (await list.Handle(new AdminListPaymentsQuery(null, null, null, null, null), default)).Error!.Type);

        c.ActAs(await c.AdminWith(Permissions.Payments.View), UserType.Admin);
        Assert.Equal(2, (await list.Handle(new AdminListPaymentsQuery(null, null, null, null, null), default)).Value!.Total);
        var held = await list.Handle(new AdminListPaymentsQuery(PaymentState.Authorized, null, null, null, null), default);
        Assert.Equal(online.Id, Assert.Single(held.Value!.Items).OrderId);
        Assert.Single((await list.Handle(new AdminListPaymentsQuery(null, PaymentMethod.CashOnDelivery, null, null, null), default)).Value!.Items);
        var paged = await list.Handle(new AdminListPaymentsQuery(null, null, null, null, null, 1, 1), default);
        Assert.Single(paged.Value!.Items);
        Assert.Equal(2, paged.Value.Total);
    }

    [Fact]
    public async Task Order_payments_show_refund_journal()
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 100m, "первый"), default);
        await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 200m, "второй"), default);

        var h = new AdminOrderPaymentsHandler(c.Db, c.E.RealPermissions, c.E.Current);
        var r = await h.Handle(new AdminOrderPaymentsQuery(order.Id), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Single(r.Value!.Payments);
        Assert.Equal(300m, r.Value.Payments[0].RefundedAmount);
        Assert.Equal(new[] { "первый", "второй" }, r.Value.Refunds.Select(x => x.Reason).ToArray());

        Assert.Equal(ErrorType.NotFound, (await h.Handle(new AdminOrderPaymentsQuery(Guid.NewGuid()), default)).Error!.Type);
    }

    // ---------------------------------------------------------------- Чек

    [Fact]
    public async Task Receipt_lists_items_discounts_bonus_and_total_in_tjs()
    {
        using var c = new Ctx();
        await c.AddToCart(2);
        await c.GiveBonus(100, 100);
        var placed = await c.E.Checkout.Handle(Ctx.Cmd(PaymentMethod.CashOnDelivery, DeliveryType.Courier, address: "Душанбе"), default);
        Assert.True(placed.IsSuccess, placed.Error?.Message);

        var r = await new GetMyReceiptHandler(c.Db, c.E.Current, c.E.Payments).Handle(new GetMyReceiptQuery(placed.Value!.Order.Id), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        var receipt = r.Value!;
        Assert.StartsWith("WS-", receipt.Number);
        Assert.Equal("TJS", receipt.Currency);
        Assert.Equal(2000m, receipt.Subtotal);
        Assert.Equal(0m, receipt.PromoDiscount);
        Assert.Equal(100m, receipt.BonusDiscount);
        Assert.Equal(15m, receipt.DeliveryPrice);
        Assert.Equal(1915m, receipt.Total);
        var line = Assert.Single(receipt.Lines);
        Assert.Equal(("CB-1", 1000m, 2, 2000m), (line.Sku, line.UnitPrice, line.Quantity, line.LineTotal));
        Assert.Equal(PaymentMethod.CashOnDelivery, receipt.PaymentMethod);
    }

    [Fact]
    public async Task Receipt_shows_paid_and_refunded_amounts()
    {
        var (c, order, _) = await CapturedOrder();
        using var _ = c;
        await c.RefundHandler.Handle(new AdminRefundCommand(order.Id, 400m, "тест"), default);
        var r = await new AdminGetReceiptHandler(c.Db, c.E.RealPermissions, c.E.Current, c.E.Payments).Handle(new AdminGetReceiptQuery(order.Id), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(3000m, r.Value!.PaidAmount);
        Assert.Equal(400m, r.Value.RefundedAmount);
        Assert.Equal(PaymentStatus.PartiallyRefunded, r.Value.PaymentStatus);
    }

    [Fact]
    public async Task Receipt_is_private_to_owner_and_admin_needs_permission()
    {
        using var c = new Ctx();
        var order = await c.Place(PaymentMethod.CashOnDelivery);
        var my = new GetMyReceiptHandler(c.Db, c.E.Current, c.E.Payments);

        c.E.Current.UserId = Guid.NewGuid();
        Assert.Equal(ErrorType.NotFound, (await my.Handle(new GetMyReceiptQuery(order.Id), default)).Error!.Type);
        c.E.Current.UserId = null;
        Assert.Equal(ErrorType.Unauthorized, (await my.Handle(new GetMyReceiptQuery(order.Id), default)).Error!.Type);

        var admin = new AdminGetReceiptHandler(c.Db, c.E.RealPermissions, c.E.Current, c.E.Payments);
        c.ActAs(await c.AdminWith(Permissions.Orders.View), UserType.Admin);
        Assert.Equal(ErrorType.Forbidden, (await admin.Handle(new AdminGetReceiptQuery(order.Id), default)).Error!.Type);

        c.ActAs(await c.AdminWith(Permissions.Payments.View, Permissions.Orders.View), UserType.Admin);
        Assert.True((await admin.Handle(new AdminGetReceiptQuery(order.Id), default)).IsSuccess);
    }

    // ---------------------------------------------------------------- Права

    [Fact]
    public void New_permission_is_registered_and_requires_view()
    {
        Assert.True(Permissions.IsValid(Permissions.Payments.ChangeStatusManual));
        var missing = PermissionRules.FindMissing(new HashSet<string> { Permissions.Payments.ChangeStatusManual });
        Assert.Contains(missing, m => m.Missing == Permissions.Payments.View);
        Assert.Contains(missing, m => m.Missing == Permissions.Orders.View);
    }
}
