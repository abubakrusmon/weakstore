using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Features.Notifications;
using Shop.Domain.Notifications;

namespace Shop.ApiTests;

/// <summary>Цены для курьера, расчёт частичной доставки, обязательное фото и письмо с кодом.</summary>
[Collection("api")]
public class CourierTailsTests(ApiFactory factory)
{
    private async Task<(ReadyOrder Order, HttpClient Courier)> OnTheWayAsync(string payment = "CashOnDelivery", Func<ReadyOrder, Task>? beforeLeaving = null)
    {
        var order = await Scenario.OrderAsync(factory, "weakbuds", payment);
        var admin = factory.As(await factory.AdminTokenAsync());
        if (payment == "Online")
            await HttpAssert.Ok(PayAsync(order.Id));
        foreach (var status in new[] { "Assembling", "ReadyForDelivery" })
            await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/status", new { status }));
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, order.Id, courierId);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        if (beforeLeaving is not null) await beforeLeaving(order);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));
        return (order, courier);
    }

    private Task<HttpResponseMessage> PayAsync(Guid orderId)
    {
        var client = factory.Anonymous();
        client.DefaultRequestHeaders.Add("X-Webhook-Secret", ApiFactory.WebhookSecret);
        return client.PostAsJsonAsync("/api/payments/webhook", new { orderId, providerPaymentId = "p-" + orderId.ToString("N") });
    }

    private async Task SetModeAsync(string mode)
    {
        var admin = factory.As(await factory.AdminTokenAsync());
        await HttpAssert.Ok(admin.PutAsJsonAsync("/api/superadmin/settings", new { values = new Dictionary<string, string> { ["delivery.photo_required_mode"] = mode } }));
    }

    private static Task<HttpResponseMessage> DeliverAsync(HttpClient courier, Guid id, string code, bool leftWithoutHandover) =>
        courier.PostAsJsonAsync($"/api/courier/orders/{id}/status", new { status = "delivered", code, leftWithoutHandover });

    [Fact]
    public async Task Order_shows_prices_and_amount_to_collect()
    {
        var (order, courier) = await OnTheWayAsync();
        var dto = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{order.Id}"));
        var item = dto.GetProperty("items")[0];
        Assert.True(item.GetProperty("unitPrice").GetDecimal() > 0);
        Assert.Equal(item.GetProperty("unitPrice").GetDecimal() * item.GetProperty("quantity").GetInt32(), item.GetProperty("lineTotal").GetDecimal());
        Assert.Equal(order.Total, dto.GetProperty("amountToCollect").GetDecimal());
        Assert.Equal(order.Total, item.GetProperty("lineTotal").GetDecimal() - dto.GetProperty("discount").GetDecimal() + dto.GetProperty("deliveryPrice").GetDecimal());
        Assert.False(dto.GetProperty("photoRequired").GetBoolean());
        Assert.Equal(new[] { "failed", "left_without_handover" }, dto.GetProperty("photoRequiredFor").EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task Partial_preview_counts_without_changing_the_order()
    {
        // Две единицы, чтобы вручить только одну.
        var (customerId, token) = await factory.NewUserAsync(Domain.Access.UserType.Customer);
        var customer = factory.As(token);
        var product = await HttpAssert.Ok(customer.GetAsync("/api/store/products/weakbuds"));
        var variantId = product.GetProperty("variants")[0].GetProperty("id").GetGuid();
        await HttpAssert.Ok(customer.PostAsJsonAsync("/api/store/cart/items", new { variantId, quantity = 2 }));
        var created = (await HttpAssert.Ok(customer.PostAsJsonAsync("/api/store/orders", new
        {
            deliveryType = "Courier", paymentMethod = "Online", contactName = "Али", contactPhone = "+992900123456",
            addressText = "Душанбе, Рудаки 1", lat = 38.57, lng = 68.78
        }))).GetProperty("order");
        var id = created.GetProperty("id").GetGuid();
        await HttpAssert.Ok(PayAsync(id));
        var admin = factory.As(await factory.AdminTokenAsync());
        foreach (var status in new[] { "Assembling", "ReadyForDelivery" })
            await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{id}/status", new { status }));
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, id, courierId);

        var dto = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{id}"));
        var total = dto.GetProperty("total").GetDecimal();
        var expected = Math.Min(total, dto.GetProperty("items")[0].GetProperty("unitPrice").GetDecimal() + dto.GetProperty("deliveryPrice").GetDecimal());
        Task<HttpResponseMessage> Preview(int quantity) => courier.PostAsJsonAsync($"/api/courier/orders/{id}/partial-preview",
            new { deliveredItems = new[] { new { variantId, deliveredQuantity = quantity } } });

        var half = await HttpAssert.Ok(Preview(1));
        Assert.Equal(expected, half.GetProperty("total").GetDecimal());
        Assert.Equal(total - expected, half.GetProperty("refundAmount").GetDecimal());
        Assert.Equal(0, half.GetProperty("amountToCollect").GetDecimal());
        Assert.Equal(total, (await HttpAssert.Ok(Preview(2))).GetProperty("total").GetDecimal());
        await HttpAssert.Fails(Preview(3), HttpStatusCode.BadRequest, "bad_delivered_items");
        await HttpAssert.Fails(Preview(0), HttpStatusCode.BadRequest, "bad_delivered_items");

        var after = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{id}"));
        Assert.Equal("AssignedToCourier", after.GetProperty("status").GetString());
        Assert.Equal(0, after.GetProperty("items")[0].GetProperty("deliveredQuantity").GetInt32());
        var (_, stranger) = await Scenario.CourierAsync(factory);
        await HttpAssert.Fails(stranger.PostAsJsonAsync($"/api/courier/orders/{id}/partial-preview", new { deliveredItems = Array.Empty<object>() }), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Photo_rule_follows_the_setting()
    {
        try
        {
            var (order, courier) = await OnTheWayAsync();
            var code = await Scenario.DeliveryCodeAsync(order);
            // По умолчанию: «оставил, не передав в руки» без фото нельзя, обычное вручение по коду — можно.
            await HttpAssert.Fails(DeliverAsync(courier, order.Id, code, true), HttpStatusCode.Conflict, "delivery_photo_required");
            await Scenario.PhotoAsync(courier, order.Id);
            Assert.Equal("Delivered", (await HttpAssert.Ok(DeliverAsync(courier, order.Id, code, true))).GetProperty("status").GetString());

            await SetModeAsync("always");
            var (second, secondCourier) = await OnTheWayAsync();
            var secondCode = await Scenario.DeliveryCodeAsync(second);
            Assert.True((await HttpAssert.Ok(secondCourier.GetAsync($"/api/courier/orders/{second.Id}"))).GetProperty("photoRequired").GetBoolean());
            await HttpAssert.Fails(DeliverAsync(secondCourier, second.Id, secondCode, false), HttpStatusCode.Conflict, "delivery_photo_required");

            await SetModeAsync("never");
            await HttpAssert.Ok(Scenario.StatusAsync(secondCourier, second.Id, "failed", reason: "Клиент не отвечает"));

            var admin = factory.As(await factory.AdminTokenAsync());
            await HttpAssert.Fails(admin.PutAsJsonAsync("/api/superadmin/settings",
                new { values = new Dictionary<string, string> { ["delivery.photo_required_mode"] = "sometimes" } }), HttpStatusCode.BadRequest, "bad_setting_value");
        }
        finally { await SetModeAsync("failed_only"); }
    }

    private Task<OutboxMessage> CodeEmailAsync(Guid orderId) => factory.WithDbAsync(db => db.Outbox.AsNoTracking()
        .SingleAsync(m => m.OrderId == orderId && m.Channel == NotificationChannel.Email && m.Kind == "courier_on_the_way"));

    private async Task<OutboxMessage> DispatchedAsync(Guid orderId)
    {
        // Очередь разбирается по сотне сообщений, а в общем стенде перед нашим могут быть чужие.
        for (var pass = 0; ; pass++)
        {
            using var scope = factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<OutboxDispatcher>().DispatchAsync(DateTime.UtcNow.AddMinutes(1), default);
            var message = await CodeEmailAsync(orderId);
            if (message.SentAt is not null || message.FailedAt is not null || pass == 30) return message;
        }
    }

    [Fact]
    public async Task On_the_way_queues_email_with_code()
    {
        var (order, _) = await OnTheWayAsync();
        Assert.Contains(await Scenario.DeliveryCodeAsync(order), (await CodeEmailAsync(order.Id)).Body);
    }

    [Fact]
    public async Task Delivery_code_has_six_digits_and_goes_only_to_email()
    {
        var (order, courier) = await OnTheWayAsync();
        var code = await Scenario.DeliveryCodeAsync(order);
        Assert.Matches("^[0-9]{6}$", code);

        var messages = await factory.WithDbAsync(db => db.Outbox.AsNoTracking().Where(m => m.OrderId == order.Id).ToListAsync());
        Assert.Contains(messages, m => m.Channel == NotificationChannel.Email && m.Body.Contains(code));
        Assert.DoesNotContain(messages, m => m.Channel != NotificationChannel.Email && m.Body.Contains(code));

        var view = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{order.Id}"));
        Assert.Equal(6, view.GetProperty("codeLength").GetInt32());
        Assert.DoesNotContain(code, view.GetRawText());
    }

    [Fact]
    public async Task Customer_without_email_is_skipped_without_error()
    {
        // Адрес убираем до выезда: иначе фоновая отправка могла бы успеть раньше.
        var (order, _) = await OnTheWayAsync(beforeLeaving: o => factory.WithDbAsync(async db =>
        {
            var user = await db.Users.SingleAsync(u => u.Id == o.CustomerId);
            db.Entry(user).Property(u => u.Email).CurrentValue = null;
            return await db.SaveChangesAsync();
        }));

        var email = await DispatchedAsync(order.Id);

        Assert.Equal("нет email", email.Error);
        Assert.Null(email.SentAt);
        Assert.Equal(0, email.Attempts);
    }
}

/// <summary>Фото считаются по текущей попытке: после переназначения всё начинается заново.</summary>
[Collection("api")]
public class ReassignedPhotoTests(ApiFactory factory)
{
    private static Task<HttpResponseMessage> UploadAsync(HttpClient courier, Guid orderId) =>
        courier.PostAsync($"/api/courier/orders/{orderId}/photo", Files.Multipart(Files.Png, "p.png"));

    private static async Task<(int Count, bool Required)> PhotosAsync(HttpClient courier, Guid orderId)
    {
        var dto = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{orderId}"));
        return (dto.GetProperty("photoCount").GetInt32(), dto.GetProperty("photoRequired").GetBoolean());
    }

    [Fact]
    public async Task Reassigned_order_starts_a_new_photo_attempt()
    {
        var admin = factory.As(await factory.AdminTokenAsync());
        Task Mode(string value) => HttpAssert.Ok(admin.PutAsJsonAsync("/api/superadmin/settings",
            new { values = new Dictionary<string, string> { ["delivery.photo_required_mode"] = value } }));
        Task Reassign(Guid orderId, Guid courierId) => HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{orderId}/reassign",
            new { courierId, reason = "Сломалась машина" }));
        try
        {
            await Mode("always");
            var order = await Scenario.ReadyOrderAsync(factory);
            var (firstId, first) = await Scenario.CourierAsync(factory);
            var (secondId, second) = await Scenario.CourierAsync(factory);
            await Scenario.AssignAsync(factory, order.Id, firstId);
            await HttpAssert.Ok(Scenario.StatusAsync(first, order.Id, "picked_up"));
            for (var i = 0; i < 5; i++) await HttpAssert.Ok(UploadAsync(first, order.Id));
            await HttpAssert.Fails(UploadAsync(first, order.Id), HttpStatusCode.Conflict, "too_many_images");
            Assert.Equal((5, false), await PhotosAsync(first, order.Id));

            await Reassign(order.Id, secondId);
            Assert.Equal((0, true), await PhotosAsync(second, order.Id));
            await HttpAssert.Ok(Scenario.StatusAsync(second, order.Id, "picked_up"));
            await HttpAssert.Ok(Scenario.StatusAsync(second, order.Id, "on_the_way"));
            var code = await Scenario.DeliveryCodeAsync(order);
            await HttpAssert.Fails(Scenario.StatusAsync(second, order.Id, "delivered", code), HttpStatusCode.Conflict, "delivery_photo_required");
            for (var i = 0; i < 5; i++) await HttpAssert.Ok(UploadAsync(second, order.Id));
            await HttpAssert.Fails(UploadAsync(second, order.Id), HttpStatusCode.Conflict, "too_many_images");

            // Вернули первому курьеру: его прежние снимки к новой попытке не относятся.
            await Reassign(order.Id, firstId);
            Assert.Equal((0, true), await PhotosAsync(first, order.Id));
        }
        finally { await Mode("failed_only"); }
    }
}
