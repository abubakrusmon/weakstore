using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Shop.Domain.Access;

namespace Shop.ApiTests;

[Collection("api")]
public class FeatureApiTests(ApiFactory factory)
{
    private async Task<HttpClient> AdminAsync() => factory.As(await factory.AdminTokenAsync());

    private static bool Has(JsonElement array, Guid id) => array.EnumerateArray().Any(x => x.GetProperty("id").GetGuid() == id);

    [Fact]
    public async Task Review_only_after_delivery_then_moderation_and_delivery_rating()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        const string url = "/api/store/products/weakbuds/reviews";
        await HttpAssert.Fails(order.Customer.PostAsJsonAsync(url, new { rating = 5, text = "Отлично" }), HttpStatusCode.Forbidden, "not_purchased");
        await HttpAssert.Fails(order.Customer.PostAsJsonAsync($"/api/store/orders/{order.Id}/rate-delivery", new { score = 5 }), HttpStatusCode.Conflict, "not_delivered");

        await Scenario.DeliverAsync(factory, order);

        Assert.True((await HttpAssert.Ok(order.Customer.GetAsync(url))).GetProperty("canReview").GetBoolean());
        var review = await HttpAssert.Ok(order.Customer.PostAsJsonAsync(url, new { rating = 5, text = "Отлично" }));
        var reviewId = review.GetProperty("id").GetGuid();
        await HttpAssert.Fails(order.Customer.PostAsJsonAsync(url, new { rating = 1 }), HttpStatusCode.Conflict, "already_reviewed");
        Assert.False(Has((await HttpAssert.Ok(order.Customer.GetAsync(url))).GetProperty("items"), reviewId));

        var admin = await AdminAsync();
        var queue = await HttpAssert.Ok(admin.GetAsync("/api/admin/reviews?status=Pending"));
        Assert.True(Has(queue.GetProperty("items"), reviewId));
        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/reviews/{reviewId}/moderate", new { approve = true }));
        Assert.True(Has((await HttpAssert.Ok(order.Customer.GetAsync(url))).GetProperty("items"), reviewId));

        await HttpAssert.Ok(order.Customer.PostAsJsonAsync($"/api/store/orders/{order.Id}/rate-delivery", new { score = 4, comment = "Быстро" }));
        await HttpAssert.Fails(order.Customer.PostAsJsonAsync($"/api/store/orders/{order.Id}/rate-delivery", new { score = 4 }), HttpStatusCode.Conflict, "already_rated");
    }

    [Fact]
    public async Task Customers_are_masked_without_personal_data_permission_and_can_be_blocked()
    {
        var (customerId, customerToken) = await factory.NewUserAsync(UserType.Customer);
        var (_, limited) = await factory.NewUserAsync(UserType.Admin, Permissions.Customers.View);
        var phone = await factory.WithDbAsync(async db => (await db.Users.FindAsync(customerId))!.Phone!);

        var masked = await HttpAssert.Ok(factory.As(limited).GetAsync($"/api/admin/customers/{customerId}"));
        Assert.True(masked.GetProperty("masked").GetBoolean());
        Assert.NotEqual(phone, masked.GetProperty("customer").GetProperty("phone").GetString());
        await HttpAssert.Fails(factory.As(limited).PostAsJsonAsync($"/api/admin/customers/{customerId}/block", new { block = true }), HttpStatusCode.Forbidden);

        var admin = await AdminAsync();
        var full = await HttpAssert.Ok(admin.GetAsync($"/api/admin/customers/{customerId}"));
        Assert.Equal(phone, full.GetProperty("customer").GetProperty("phone").GetString());

        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/customers/{customerId}/block", new { block = true }));
        await HttpAssert.Fails(factory.As(customerToken).GetAsync("/api/store/orders/"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Dashboard_hides_money_without_finance_permission()
    {
        await Scenario.OrderAsync(factory);
        var full = await HttpAssert.Ok((await AdminAsync()).GetAsync("/api/admin/dashboard"));
        Assert.True(full.GetProperty("orders").GetInt32() > 0);
        Assert.Equal(JsonValueKind.Number, full.GetProperty("revenue").ValueKind);
        Assert.NotEmpty(full.GetProperty("days").EnumerateArray());
        Assert.Equal(JsonValueKind.Array, full.GetProperty("couriersOnShift").ValueKind);

        var (_, token) = await factory.NewUserAsync(UserType.Admin, Permissions.Orders.View);
        var limited = await HttpAssert.Ok(factory.As(token).GetAsync("/api/admin/dashboard"));
        foreach (var field in new[] { "revenue", "averageCheck", "couriersOnShift", "lowStock", "pendingReviews" })
            Assert.Equal(JsonValueKind.Null, limited.GetProperty(field).ValueKind);

        await HttpAssert.Fails((await AdminAsync()).GetAsync("/api/admin/dashboard?from=2026-05-10&to=2026-05-01"), HttpStatusCode.BadRequest, "bad_period");
    }

    private static MultipartFormDataContent Photo(byte[] bytes)
    {
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        return new MultipartFormDataContent { { file, "file", "photo.png" } };
    }

    [Fact]
    public async Task Product_is_created_edited_with_photo_and_attributes()
    {
        var admin = await AdminAsync();
        var category = (await HttpAssert.Ok(admin.GetAsync("/api/store/categories"))).EnumerateArray()
            .First(c => c.GetProperty("slug").GetString() == "phones").GetProperty("id").GetGuid();
        var slug = "test-phone-" + Guid.NewGuid().ToString("N")[..8];

        var created = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/products", new
        {
            categoryId = category, name = "Тестовый телефон", slug, publish = false, warrantyMonths = 24,
            packageContents = new[] { "Телефон" }, attributes = new Dictionary<string, string> { ["ram"] = "8" },
            variants = new[] { new { sku = slug + "-1", name = "128 ГБ", price = 1000, weightGrams = 180, initialQuantity = 5 } }
        }));
        var id = created.GetProperty("id").GetGuid();
        Assert.Equal(24, created.GetProperty("warrantyMonths").GetInt32());
        var variantId = created.GetProperty("variants")[0].GetProperty("id").GetGuid();

        var updated = await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/products/{id}", new
        {
            categoryId = category, name = "Новое имя", status = "Published",
            variants = new object[]
            {
                new { id = variantId, sku = slug + "-1", name = "128 ГБ", price = 1100 },
                new { sku = slug + "-2", name = "256 ГБ", price = 1500 }
            }
        }));
        Assert.Equal("Новое имя", updated.GetProperty("name").GetString());
        Assert.Equal(2, updated.GetProperty("variants").GetArrayLength());

        // Фото: тип проверяется по содержимому.
        await HttpAssert.Fails(admin.PostAsync($"/api/admin/products/{id}/images", Photo(Encoding.UTF8.GetBytes("<script>alert(1)</script>"))),
            HttpStatusCode.BadRequest, "image_bad_format");
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 73, 72, 68, 82];
        var withImage = await HttpAssert.Ok(admin.PostAsync($"/api/admin/products/{id}/images", Photo(png)));
        var imageUrl = withImage.GetProperty("images")[0].GetString()!;
        var image = await factory.Anonymous().GetAsync(imageUrl);
        Assert.Equal(HttpStatusCode.OK, image.StatusCode);
        Assert.Equal(png, await image.Content.ReadAsByteArrayAsync());
        Assert.NotEqual(HttpStatusCode.OK, (await factory.Anonymous().GetAsync("/api/media/products/..%2Fappsettings.json")).StatusCode);

        var removed = await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/products/{id}/images?url={Uri.EscapeDataString(imageUrl)}"));
        Assert.Equal(0, removed.GetProperty("images").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await factory.Anonymous().GetAsync(imageUrl)).StatusCode);

        // Без права на цены изменить цену через редактирование товара нельзя.
        var (_, editor) = await factory.NewUserAsync(UserType.Admin, Permissions.Products.View, Permissions.Products.Edit);
        await HttpAssert.Fails(factory.As(editor).PutAsJsonAsync($"/api/admin/products/{id}", new
        {
            categoryId = category, name = "Новое имя", status = "Published",
            variants = new[] { new { id = variantId, sku = slug + "-1", name = "128 ГБ", price = 1 } }
        }), HttpStatusCode.Forbidden, "prices_forbidden");

        await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/products/{id}"));
    }

    [Fact]
    public async Task Zones_and_slots_can_be_managed_and_polygon_is_checked()
    {
        var admin = await AdminAsync();
        const string polygon = """{"type":"Polygon","coordinates":[[[10,10],[11,10],[11,11],[10,11],[10,10]]]}""";
        object Zone(decimal price) => new { name = "Полигон-тест", price, minOrderAmount = 0, polygonGeoJson = polygon, expressEnabled = true, isActive = true };
        var zone = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/zones", Zone(50)));
        var zoneId = zone.GetProperty("id").GetGuid();
        await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/zones/{zoneId}", Zone(60)));

        var (_, token) = await factory.NewUserAsync(UserType.Customer);
        var customer = factory.As(token);
        var inside = await HttpAssert.Ok(customer.GetAsync($"/api/store/delivery/check?address=Test&lat=10.5&lng=10.5&zoneId={zoneId}"));
        Assert.Contains(zoneId.ToString(), inside.ToString());
        var outside = await customer.GetAsync($"/api/store/delivery/check?address=Test&lat=20&lng=20&zoneId={zoneId}");
        Assert.DoesNotContain(zoneId.ToString(), await outside.Content.ReadAsStringAsync());

        var date = DateTime.UtcNow.AddDays(20).ToString("yyyy-MM-dd");
        var slotBody = new { zoneId, date, from = "10:00", to = "12:00", capacity = 3 };
        var slot = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/slots", slotBody));
        var slotId = slot.GetProperty("id").GetGuid();
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/slots", slotBody), HttpStatusCode.Conflict, "slot_exists");
        await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/slots/{slotId}", new { from = "10:00", to = "12:00", capacity = 5 }));
        var slots = await HttpAssert.Ok(admin.GetAsync($"/api/admin/slots?zoneId={zoneId}&from={date}&to={date}"));
        Assert.Equal(5, slots[0].GetProperty("capacity").GetInt32());
        await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/slots/{slotId}"));
        await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/zones/{zoneId}"));
    }

    [Fact]
    public async Task Settings_and_tariffs_are_saved_and_validated()
    {
        var admin = await AdminAsync();
        await HttpAssert.Fails(admin.PutAsJsonAsync("/api/superadmin/settings", new { values = new Dictionary<string, string> { ["nope"] = "1" } }),
            HttpStatusCode.BadRequest, "unknown_setting");
        await HttpAssert.Ok(admin.PutAsJsonAsync("/api/superadmin/settings", new { values = new Dictionary<string, string> { ["store.company_name"] = "WeakStore TJ" } }));
        var (_, token) = await factory.NewUserAsync(UserType.Customer);
        Assert.Equal("WeakStore TJ", (await HttpAssert.Ok(factory.As(token).GetAsync("/api/store/info"))).GetProperty("companyName").GetString());

        var tariffs = await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers/tariffs"));
        var rate = tariffs.GetProperty("ratePerOrder").GetDecimal();
        var saved = await HttpAssert.Ok(admin.PutAsJsonAsync("/api/admin/couriers/tariffs", new { ratePerOrder = rate, ratePerFailed = 0 }));
        Assert.Equal(rate, saved.GetProperty("ratePerOrder").GetDecimal());
        await HttpAssert.Fails(admin.PutAsJsonAsync("/api/admin/couriers/tariffs", new { ratePerOrder = -1, ratePerFailed = 0 }), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Signed_webhook_checks_signature_amount_and_failure()
    {
        var order = await Scenario.OrderAsync(factory, payment: "Online");
        var status = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}/payment-status"));
        Assert.True(status.GetProperty("canPay").GetBoolean());

        Task<HttpResponseMessage> Hook(object body, string secret)
        {
            var json = JsonSerializer.Serialize(body);
            var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            request.Headers.Add("X-Signature", "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(json))));
            return factory.Anonymous().SendAsync(request);
        }

        var good = new { orderId = order.Id, providerPaymentId = "p-sign", @event = "Authorized", amount = order.Total };
        await HttpAssert.Fails(Hook(good, "wrong-secret"), HttpStatusCode.Unauthorized);
        await HttpAssert.Fails(Hook(new { orderId = order.Id, @event = "Authorized", amount = 1 }, ApiFactory.WebhookSecret), HttpStatusCode.Conflict, "amount_mismatch");
        await HttpAssert.Ok(Hook(good, ApiFactory.WebhookSecret));
        await HttpAssert.Ok(Hook(good, ApiFactory.WebhookSecret));
        var after = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}/payment-status"));
        Assert.Equal("Authorized", after.GetProperty("paymentStatus").GetString());
    }

    [Fact]
    public async Task Customer_feed_and_marketing_consent()
    {
        var order = await Scenario.OrderAsync(factory);
        var feed = await HttpAssert.Ok(order.Customer.GetAsync("/api/store/notifications"));
        Assert.Contains("order_placed", feed.ToString());
        await HttpAssert.Ok(order.Customer.PostAsJsonAsync("/api/store/notifications/read", new { }));
        var read = await HttpAssert.Ok(order.Customer.GetAsync("/api/store/notifications?unreadOnly=true"));
        Assert.Equal(0, read.GetProperty("items").GetArrayLength());

        var settings = await HttpAssert.Ok(order.Customer.PutAsJsonAsync("/api/store/notification-settings", new { marketingConsent = true }));
        Assert.True(settings.GetProperty("marketingConsent").GetBoolean());
    }

    private HubConnection Connect(string hub, string token) => new HubConnectionBuilder()
        .WithUrl(new Uri(factory.Server.BaseAddress, hub), o =>
        {
            o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();

    [Fact]
    public async Task SignalR_delivers_order_status_and_courier_location_only_to_the_owner()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, order.Id, courierId);

        var customerToken = order.Customer.DefaultRequestHeaders.Authorization!.Parameter!;
        var (_, strangerToken) = await factory.NewUserAsync(UserType.Customer);

        await using var orders = Connect("/hubs/orders", customerToken);
        await using var tracking = Connect("/hubs/tracking", customerToken);
        await using var stranger = Connect("/hubs/tracking", strangerToken);
        var changed = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var location = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        orders.On<JsonElement>("orderChanged", e => { if (e.GetProperty("status").GetString() == "OnTheWay") changed.TrySetResult(e); });
        tracking.On<JsonElement>("courierLocation", e => location.TrySetResult(e));
        await orders.StartAsync();
        await tracking.StartAsync();
        await stranger.StartAsync();
        Assert.True(await tracking.InvokeAsync<bool>("Subscribe", order.Id));
        Assert.False(await stranger.InvokeAsync<bool>("Subscribe", order.Id));

        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));
        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/location", new { lat = 38.55, lng = 68.76 }));

        Assert.Equal(order.Id, (await changed.Task.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("orderId").GetGuid());
        Assert.Equal(38.55, (await location.Task.WaitAsync(TimeSpan.FromSeconds(10))).GetProperty("lat").GetDouble(), 3);
    }
}
