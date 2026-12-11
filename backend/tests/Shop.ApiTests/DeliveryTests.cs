using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;

namespace Shop.ApiTests;

internal static class HttpAssert
{
    public static async Task<JsonElement> Ok(Task<HttpResponseMessage> call)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri}: {(int)response.StatusCode} {text}");
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    public static async Task Fails(Task<HttpResponseMessage> call, HttpStatusCode status, string? code = null)
    {
        var response = await call;
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri}: ждали {(int)status}, получили {(int)response.StatusCode} {text}");
        if (code is not null) Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
    }
}

/// <summary>Заказ с доставкой курьером и клиент его покупателя.</summary>
internal sealed record ReadyOrder(Guid Id, HttpClient Customer, Guid CustomerId, decimal Total);

internal static class Scenario
{
    public static async Task<ReadyOrder> OrderAsync(ApiFactory factory, string slug = "weakbuds", string payment = "CashOnDelivery")
    {
        var (customerId, token) = await factory.NewUserAsync(UserType.Customer);
        var customer = factory.As(token);
        var product = await HttpAssert.Ok(customer.GetAsync($"/api/store/products/{slug}"));
        var variantId = product.GetProperty("variants")[0].GetProperty("id").GetGuid();
        await HttpAssert.Ok(customer.PostAsJsonAsync("/api/store/cart/items", new { variantId, quantity = 1 }));
        var created = await HttpAssert.Ok(customer.PostAsJsonAsync("/api/store/orders", new
        {
            deliveryType = "Courier", paymentMethod = payment, contactName = "Али", contactPhone = "+992900123456",
            addressText = "Душанбе, Рудаки 1", lat = 38.57, lng = 68.78
        }));
        var order = created.GetProperty("order");
        return new ReadyOrder(order.GetProperty("id").GetGuid(), customer, customerId, order.GetProperty("total").GetDecimal());
    }

    /// <summary>Заказ, собранный и готовый к передаче курьеру.</summary>
    public static async Task<ReadyOrder> ReadyOrderAsync(ApiFactory factory, string slug = "weakbuds")
    {
        var order = await OrderAsync(factory, slug);
        var admin = factory.As(await factory.AdminTokenAsync());
        foreach (var status in new[] { "Assembling", "ReadyForDelivery" })
            await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/status", new { status }));
        return order;
    }

    public static async Task<(Guid Id, HttpClient Client)> CourierAsync(ApiFactory factory, bool onShift = true)
    {
        var (id, token) = await factory.NewUserAsync(UserType.Courier);
        var client = factory.As(token);
        if (onShift) await HttpAssert.Ok(client.PostAsJsonAsync("/api/courier/shift/start", new { transport = "Car" }));
        return (id, client);
    }

    public static async Task AssignAsync(ApiFactory factory, Guid orderId, Guid courierId)
    {
        var admin = factory.As(await factory.AdminTokenAsync());
        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{orderId}/assign", new { courierId }));
    }

    public static async Task<string> DeliveryCodeAsync(ReadyOrder order) =>
        (await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}"))).GetProperty("deliveryCode").GetString()!;

    public static Task<HttpResponseMessage> StatusAsync(HttpClient courier, Guid orderId, string status, string? code = null, string? reason = null) =>
        courier.PostAsJsonAsync($"/api/courier/orders/{orderId}/status", new { status, code, reason });

    /// <summary>Фото вручения: без него недоставку по умолчанию не отметить.</summary>
    public static async Task PhotoAsync(HttpClient courier, Guid orderId)
    {
        await HttpAssert.Ok(courier.PostAsync($"/api/courier/orders/{orderId}/photo", Files.Multipart(Files.Png, "p.png")));
    }

    /// <summary>Доводит заказ до вручения.</summary>
    public static async Task DeliverAsync(ApiFactory factory, ReadyOrder order)
    {
        var (courierId, courier) = await CourierAsync(factory);
        await AssignAsync(factory, order.Id, courierId);
        await HttpAssert.Ok(StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(StatusAsync(courier, order.Id, "on_the_way"));
        await HttpAssert.Ok(StatusAsync(courier, order.Id, "delivered", await DeliveryCodeAsync(order)));
    }
}

[Collection("api")]
public class CourierApiTests(ApiFactory factory)
{
    [Fact]
    public async Task Full_delivery_with_repeats_cash_and_statistics()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, order.Id, courierId);

        var fresh = await HttpAssert.Ok(courier.GetAsync("/api/courier/orders?tab=new"));
        Assert.Contains(fresh.EnumerateArray(), o => o.GetProperty("id").GetGuid() == order.Id);

        await HttpAssert.Ok(courier.PostAsync($"/api/courier/orders/{order.Id}/accept", null));
        await HttpAssert.Ok(courier.PostAsync($"/api/courier/orders/{order.Id}/accept", null));
        var active = await HttpAssert.Ok(courier.GetAsync("/api/courier/orders?tab=active"));
        Assert.Contains(active.EnumerateArray(), o => o.GetProperty("id").GetGuid() == order.Id);

        await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "delivered", "0000"), HttpStatusCode.Conflict, "bad_status_transition");
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));

        var before = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}/tracking"));
        Assert.False(before.GetProperty("isTracking").GetBoolean());

        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));
        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/location", new { lat = 38.56, lng = 68.77 }));
        var tracking = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}/tracking"));
        Assert.True(tracking.GetProperty("isTracking").GetBoolean());
        Assert.Equal(38.56, tracking.GetProperty("lat").GetDouble(), 3);
        Assert.False(string.IsNullOrEmpty(tracking.GetProperty("courierName").GetString()));

        var arrived = await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "arrived"));
        Assert.Equal("OnTheWay", arrived.GetProperty("status").GetString());
        Assert.NotEqual(JsonValueKind.Null, arrived.GetProperty("arrivedAt").ValueKind);

        await HttpAssert.Fails(courier.PostAsync("/api/courier/shift/end", null), HttpStatusCode.Conflict, "active_orders");

        var code = await Scenario.DeliveryCodeAsync(order);
        await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "delivered", code == "1000" ? "1001" : "1000"), HttpStatusCode.BadRequest, "bad_delivery_code");

        var paid = await HttpAssert.Ok(courier.PostAsJsonAsync($"/api/courier/orders/{order.Id}/payment", new { method = "cash" }));
        Assert.Equal(0m, paid.GetProperty("amountToCollect").GetDecimal());
        await HttpAssert.Ok(courier.PostAsJsonAsync($"/api/courier/orders/{order.Id}/payment", new { method = "cash" }));
        await HttpAssert.Fails(courier.PostAsJsonAsync($"/api/courier/orders/{order.Id}/payment", new { method = "card" }), HttpStatusCode.Conflict, "payment_already_recorded");

        var done = await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "delivered", code));
        Assert.Equal("Delivered", done.GetProperty("status").GetString());
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "delivered", code));

        var today = DateTime.UtcNow.AddHours(5).ToString("yyyy-MM-dd");
        var stats = await HttpAssert.Ok(courier.GetAsync($"/api/courier/stats?from={today}&to={today}"));
        Assert.Equal(1, stats.GetProperty("delivered").GetInt32());
        Assert.Equal(20m, stats.GetProperty("earnings").GetDecimal());
        Assert.Equal(order.Total, stats.GetProperty("cashCollected").GetDecimal());
        Assert.Equal(order.Total, stats.GetProperty("cashToHandOver").GetDecimal());

        var admin = factory.As(await factory.AdminTokenAsync());
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/couriers/{courierId}/cash-handover", new { amount = order.Total + 1 }),
            HttpStatusCode.Conflict, "amount_too_large");
        var handover = await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/couriers/{courierId}/cash-handover", new { amount = order.Total }));
        Assert.Equal(0m, handover.GetProperty("cashToHandOver").GetDecimal());

        var ended = await HttpAssert.Ok(courier.PostAsync("/api/courier/shift/end", null));
        Assert.Equal("OffShift", ended.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Courier_cannot_see_or_change_foreign_order()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (ownerId, _) = await Scenario.CourierAsync(factory);
        var (_, stranger) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, order.Id, ownerId);

        await HttpAssert.Fails(stranger.GetAsync($"/api/courier/orders/{order.Id}"), HttpStatusCode.NotFound);
        await HttpAssert.Fails(stranger.PostAsync($"/api/courier/orders/{order.Id}/accept", null), HttpStatusCode.NotFound);
        await HttpAssert.Fails(Scenario.StatusAsync(stranger, order.Id, "picked_up"), HttpStatusCode.NotFound);
        await HttpAssert.Fails(stranger.PostAsJsonAsync($"/api/courier/orders/{order.Id}/payment", new { method = "cash" }), HttpStatusCode.NotFound);
        var list = await HttpAssert.Ok(stranger.GetAsync("/api/courier/orders"));
        Assert.DoesNotContain(list.EnumerateArray(), o => o.GetProperty("id").GetGuid() == order.Id);
    }

    [Fact]
    public async Task Courier_area_is_closed_for_other_roles()
    {
        var (_, customer) = await factory.NewUserAsync(UserType.Customer);
        var (_, admin) = await factory.NewUserAsync(UserType.Admin);
        foreach (var client in new[] { factory.As(customer), factory.As(admin) })
        {
            await HttpAssert.Fails(client.GetAsync("/api/courier/orders"), HttpStatusCode.Forbidden);
            await HttpAssert.Fails(client.PostAsync("/api/courier/shift/start", null), HttpStatusCode.Forbidden);
            await HttpAssert.Fails(client.GetAsync("/api/courier/stats"), HttpStatusCode.Forbidden);
        }
        await HttpAssert.Fails(factory.Anonymous().GetAsync("/api/courier/orders"), HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tracking_of_foreign_order_is_404()
    {
        var order = await Scenario.OrderAsync(factory);
        var (_, token) = await factory.NewUserAsync(UserType.Customer);
        await HttpAssert.Fails(factory.As(token).GetAsync($"/api/store/orders/{order.Id}/tracking"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Off_shift_failure_reason_and_code_lock()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (courierId, courier) = await Scenario.CourierAsync(factory, onShift: false);
        await HttpAssert.Fails(courier.PostAsJsonAsync("/api/courier/location", new { lat = 38.5, lng = 68.7 }), HttpStatusCode.Conflict, "off_shift");

        var admin = factory.As(await factory.AdminTokenAsync());
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/assign", new { courierId }), HttpStatusCode.Conflict, "courier_off_shift");

        await HttpAssert.Ok(courier.PostAsync("/api/courier/shift/start", null));
        await Scenario.AssignAsync(factory, order.Id, courierId);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));

        var code = await Scenario.DeliveryCodeAsync(order);
        for (var i = 0; i < 5; i++)
            await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "delivered", "xxxx"), HttpStatusCode.BadRequest, "bad_delivery_code");
        await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "delivered", code), HttpStatusCode.Conflict, "code_locked");

        await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "failed"), HttpStatusCode.BadRequest, "reason_required");
        await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "failed", reason: "Клиент не отвечает"), HttpStatusCode.Conflict, "delivery_photo_required");
        await Scenario.PhotoAsync(courier, order.Id);
        var failed = await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "failed", reason: "Клиент не отвечает"));
        Assert.Equal("NotDelivered", failed.GetProperty("status").GetString());
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "failed", reason: "Клиент не отвечает"));
        Assert.Equal(1, await factory.WithDbAsync(db => db.DeliveryAttempts.CountAsync(a => a.OrderId == order.Id)));
    }

    [Fact]
    public async Task Dispatcher_sees_courier_and_can_reassign()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (first, firstClient) = await Scenario.CourierAsync(factory);
        var (second, secondClient) = await Scenario.CourierAsync(factory);
        var admin = factory.As(await factory.AdminTokenAsync());

        var waiting = await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers/live"));
        Assert.Contains(waiting.GetProperty("unassigned").EnumerateArray(), o => o.GetProperty("id").GetGuid() == order.Id);

        await Scenario.AssignAsync(factory, order.Id, first);
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/reassign", new { courierId = second }), HttpStatusCode.BadRequest, "reason_required");
        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/reassign", new { courierId = second, reason = "Сломался велосипед" }));

        await HttpAssert.Fails(firstClient.GetAsync($"/api/courier/orders/{order.Id}"), HttpStatusCode.NotFound);
        await HttpAssert.Ok(secondClient.GetAsync($"/api/courier/orders/{order.Id}"));
        Assert.Equal("Free", (await HttpAssert.Ok(firstClient.GetAsync("/api/courier/shift"))).GetProperty("status").GetString());
    }
}
