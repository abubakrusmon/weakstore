using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Shop.ApiTests;

/// <summary>Задача A: каталог закрыт для гостей на уровне API. Плюс сквозные проверки оформления заказа по HTTP.</summary>
[Collection("api")]
public class StoreAccessTests(ApiFactory factory)
{
    public static IEnumerable<object[]> StoreGetEndpoints() =>
    [
        ["/api/store/categories"],
        ["/api/store/products"],
        ["/api/store/products/weakphone-x"],
        ["/api/store/products/weakphone-x/compatibility"],
        ["/api/store/categories/phones/filters"],
        ["/api/store/compare?slugs=weakphone-x,weakphone-pro"],
        ["/api/store/brands"],
        ["/api/store/banners"],
        ["/api/store/collections"],
        ["/api/store/delivery/slots"],
        ["/api/store/delivery/check?address=Душанбе"],
        ["/api/store/cart/"],
        ["/api/store/favorites/"],
        ["/api/store/favorites/ids"],
        ["/api/store/bonuses"],
        ["/api/store/orders/"],
    ];

    [Theory]
    [MemberData(nameof(StoreGetEndpoints))]
    public async Task Anonymous_gets_401_with_auth_required_code(string url)
    {
        var response = await factory.Anonymous().GetAsync(url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await ApiFactory.JsonOf(response);
        Assert.Equal("auth_required", body.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task Anonymous_cannot_write_to_store()
    {
        var anon = factory.Anonymous();
        var id = Guid.NewGuid();
        var guest = new HttpRequestMessage(HttpMethod.Post, "/api/store/cart/items") { Content = JsonContent.Create(new { variantId = id, quantity = 1 }) };
        guest.Headers.Add("X-Guest-Token", "guest-123"); // гостевой токен больше не открывает корзину

        foreach (var response in new[]
        {
            await anon.SendAsync(guest),
            await anon.PostAsJsonAsync($"/api/store/variants/{id}/notify", new { email = "a@b.c" }),
            await anon.PostAsJsonAsync("/api/store/orders", new { }),
            await anon.PostAsJsonAsync("/api/store/orders/phone-code", new { phone = "+992900123456" }),
        })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            Assert.Equal("auth_required", (await ApiFactory.JsonOf(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Garbage_or_foreign_token_gets_401_auth_required()
    {
        var client = factory.As("not-a-real-token");
        var response = await client.GetAsync("/api/store/products");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("auth_required", (await ApiFactory.JsonOf(response)).GetProperty("code").GetString());
    }

    [Theory]
    [MemberData(nameof(StoreGetEndpoints))]
    public async Task Signed_in_customer_gets_200(string url)
    {
        var client = factory.As(await factory.CustomerTokenAsync());
        var response = await client.GetAsync(url);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
    }

    [Fact]
    public async Task Admin_and_courier_still_see_the_catalog()
    {
        foreach (var token in new[] { await factory.AdminTokenAsync(), await factory.CourierTokenAsync() })
        {
            var client = factory.As(token);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/store/products")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/store/categories")).StatusCode);
        }
    }

    [Fact]
    public async Task Public_endpoints_stay_public()
    {
        var anon = factory.Anonymous();
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await anon.GetAsync("/health/ready")).StatusCode);

        // Регистрация, вход, OTP, сброс пароля: ответ может быть ошибкой данных, но не auth_required.
        foreach (var (url, body) in new (string, object)[]
        {
            ("/api/auth/login", new { login = "nobody@x.test", password = "wrong-password" }),
            ("/api/auth/otp/send", new { phone = "+992911111111" }),
            ("/api/auth/password/forgot", new { email = "nobody@x.test" }),
            ("/api/auth/password/reset", new { email = "nobody@x.test", code = "000000", newPassword = "New-Password-123" }),
            ("/api/auth/register", new { name = "", password = "x" }),
        })
        {
            var response = await anon.PostAsJsonAsync(url, body);
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("auth_required", text);
            Assert.NotEqual(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task Payment_webhook_is_not_behind_login_but_needs_secret()
    {
        var anon = factory.Anonymous();
        var noSecret = await anon.PostAsJsonAsync("/api/payments/webhook", new { orderId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.Unauthorized, noSecret.StatusCode);
        Assert.DoesNotContain("auth_required", await noSecret.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Staff_areas_stay_protected()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Anonymous().GetAsync("/api/admin/payments")).StatusCode);
        var customer = factory.As(await factory.CustomerTokenAsync());
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/admin/payments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await customer.GetAsync("/api/courier/orders")).StatusCode);
    }
}

[Collection("api")]
public class CheckoutHttpTests(ApiFactory factory)
{
    private async Task<(HttpClient Client, Guid VariantId)> CustomerWithCartAsync()
    {
        var client = factory.As(await factory.CustomerTokenAsync());
        var product = await ApiFactory.JsonOf(await client.GetAsync("/api/store/products/cable-usbc"));
        var variantId = product.GetProperty("variants")[0].GetProperty("id").GetGuid();
        var add = await client.PostAsJsonAsync("/api/store/cart/items", new { variantId, quantity = 1 });
        Assert.True(add.IsSuccessStatusCode, await add.Content.ReadAsStringAsync());
        return (client, variantId);
    }

    private static object PickupBody(string payment) => new
    {
        deliveryType = "Pickup", paymentMethod = payment, contactName = "Али", contactPhone = "+992900123456"
    };

    private static async Task<HttpResponseMessage> Checkout(HttpClient client, object body, string? key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/store/orders") { Content = JsonContent.Create(body) };
        if (key is not null) request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task Repeated_checkout_with_same_idempotency_key_returns_same_order()
    {
        var (client, _) = await CustomerWithCartAsync();
        var key = "http-" + Guid.NewGuid().ToString("N");

        var first = await Checkout(client, PickupBody("CashOnDelivery"), key);
        var firstBody = await ApiFactory.JsonOf(first);
        Assert.True(first.IsSuccessStatusCode, firstBody.ToString());
        var orderId = firstBody.GetProperty("order").GetProperty("id").GetGuid();

        var second = await Checkout(client, PickupBody("CashOnDelivery"), key);
        var secondBody = await ApiFactory.JsonOf(second);
        Assert.True(second.IsSuccessStatusCode, secondBody.ToString());
        Assert.Equal(orderId, secondBody.GetProperty("order").GetProperty("id").GetGuid());

        var list = await ApiFactory.JsonOf(await client.GetAsync("/api/store/orders/"));
        Assert.Equal(1, list.GetProperty("items").EnumerateArray().Count(o => o.GetProperty("id").GetGuid() == orderId));

        var conflict = await Checkout(client, PickupBody("CardOnDelivery"), key);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("idempotency_key_reused", (await ApiFactory.JsonOf(conflict)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Checkout_rejects_russian_phone_and_returns_receipt_for_good_order()
    {
        var (client, _) = await CustomerWithCartAsync();
        var bad = await Checkout(client, new { deliveryType = "Pickup", paymentMethod = "CashOnDelivery", contactName = "Али", contactPhone = "+79001234567" }, null);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("bad_phone", (await ApiFactory.JsonOf(bad)).GetProperty("code").GetString());

        var ok = await Checkout(client, PickupBody("CashOnDelivery"), null);
        var order = (await ApiFactory.JsonOf(ok)).GetProperty("order");
        Assert.Equal("+992900123456", order.GetProperty("contactPhone").GetString());

        var receipt = await client.GetAsync($"/api/store/orders/{order.GetProperty("id").GetGuid()}/receipt");
        Assert.Equal(HttpStatusCode.OK, receipt.StatusCode);
        var body = await ApiFactory.JsonOf(receipt);
        Assert.Equal("TJS", body.GetProperty("currency").GetString());
        Assert.StartsWith("WS-", body.GetProperty("number").GetString());
        Assert.NotEmpty(body.GetProperty("lines").EnumerateArray());
    }

    [Fact]
    public async Task Receipt_of_foreign_order_is_404()
    {
        var client = factory.As(await factory.CustomerTokenAsync());
        var response = await client.GetAsync($"/api/store/orders/{Guid.NewGuid()}/receipt");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Online_order_is_held_by_webhook_and_visible_as_authorized()
    {
        var (client, _) = await CustomerWithCartAsync();
        var created = await ApiFactory.JsonOf(await Checkout(client, PickupBody("Online"), null));
        Assert.False(string.IsNullOrEmpty(created.GetProperty("paymentUrl").GetString()));
        var orderId = created.GetProperty("order").GetProperty("id").GetGuid();

        var anon = factory.Anonymous();
        var wrong = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = JsonContent.Create(new { orderId, providerPaymentId = "p-1", @event = "Authorized" }) };
        wrong.Headers.Add("X-Webhook-Secret", "nope");
        Assert.Equal(HttpStatusCode.Unauthorized, (await anon.SendAsync(wrong)).StatusCode);

        var hook = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = JsonContent.Create(new { orderId, providerPaymentId = "p-1", @event = "Authorized" }) };
        hook.Headers.Add("X-Webhook-Secret", ApiFactory.WebhookSecret);
        var accepted = await anon.SendAsync(hook);
        Assert.True(accepted.IsSuccessStatusCode, await accepted.Content.ReadAsStringAsync());

        var order = await ApiFactory.JsonOf(await client.GetAsync($"/api/store/orders/{orderId}"));
        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
        Assert.Equal("Authorized", order.GetProperty("paymentStatus").GetString());

        // Админ видит платёж в списке и в карточке заказа.
        var admin = factory.As(await factory.AdminTokenAsync());
        var payments = await ApiFactory.JsonOf(await admin.GetAsync("/api/admin/payments?state=Authorized"));
        Assert.Contains(payments.GetProperty("items").EnumerateArray(), p => p.GetProperty("orderId").GetGuid() == orderId);
        var detail = await ApiFactory.JsonOf(await admin.GetAsync($"/api/admin/orders/{orderId}/payments"));
        Assert.Equal("Authorized", detail.GetProperty("payments")[0].GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/orders/{orderId}/receipt")).StatusCode);
    }

    [Fact]
    public async Task Refund_endpoint_needs_reason_and_staff_rights()
    {
        var customer = factory.As(await factory.CustomerTokenAsync());
        var denied = await customer.PostAsJsonAsync($"/api/admin/orders/{Guid.NewGuid()}/refund", new { amount = 10, reason = "x" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        var admin = factory.As(await factory.AdminTokenAsync());
        var noReason = await admin.PostAsJsonAsync($"/api/admin/orders/{Guid.NewGuid()}/refund", new { amount = 10 });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal("reason_required", (await ApiFactory.JsonOf(noReason)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Manual_payment_status_endpoint_is_protected_and_validates()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await factory.Anonymous().PostAsJsonAsync($"/api/admin/payments/{Guid.NewGuid()}/status", new { state = "Voided", comment = "x" })).StatusCode);

        var admin = factory.As(await factory.AdminTokenAsync());
        var noComment = await admin.PostAsJsonAsync($"/api/admin/payments/{Guid.NewGuid()}/status", new { state = "Voided" });
        Assert.Equal("comment_required", (await ApiFactory.JsonOf(noComment)).GetProperty("code").GetString());
        var missing = await admin.PostAsJsonAsync($"/api/admin/payments/{Guid.NewGuid()}/status", new { state = "Voided", comment = "нет такого" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Delivery_check_reports_zone_for_signed_in_customer()
    {
        var client = factory.As(await factory.CustomerTokenAsync());
        var response = await client.GetAsync("/api/store/delivery/check?address=Душанбе, Рудаки 1");
        var body = await ApiFactory.JsonOf(response);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("TJS", body.GetProperty("currency").GetString());
    }
}
