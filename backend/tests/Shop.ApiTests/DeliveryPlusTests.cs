using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;

namespace Shop.ApiTests;

internal static class Files
{
    public static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, 0x49, 0x48, 0x44, 0x52];

    public static MultipartFormDataContent Multipart(byte[] content, string fileName, string contentType = "application/octet-stream")
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, "file", fileName } };
    }
}

[Collection("api")]
public class DeliveryPlusTests(ApiFactory factory)
{
    private static string Today => DateTime.UtcNow.AddHours(5).ToString("yyyy-MM-dd");
    private static string Day(int offset) => DateTime.UtcNow.AddHours(5).AddDays(offset).ToString("yyyy-MM-dd");

    private async Task<HttpClient> AdminAsync() => factory.As(await factory.AdminTokenAsync());

    [Fact]
    public async Task Auto_assignment_picks_the_nearest_courier_and_writes_a_journal()
    {
        var admin = await AdminAsync();
        var order = await Scenario.ReadyOrderAsync(factory);
        var (nearId, near) = await Scenario.CourierAsync(factory);
        await HttpAssert.Ok(near.PostAsJsonAsync("/api/courier/location", new { lat = 38.57, lng = 68.78, accuracy = 10 }));

        var status = await HttpAssert.Ok(admin.GetAsync("/api/admin/delivery/auto-assign"));
        Assert.False(status.GetProperty("enabled").GetBoolean());
        Assert.True(status.GetProperty("waiting").GetInt32() >= 1);

        var run = await HttpAssert.Ok(admin.PostAsync("/api/admin/delivery/auto-assign/run", null));
        Assert.True(run.GetProperty("assigned").GetInt32() >= 1);

        var assigned = await HttpAssert.Ok(admin.GetAsync($"/api/admin/orders/{order.Id}"));
        Assert.Equal("AssignedToCourier", assigned.GetProperty("status").GetString());
        Assert.Equal(nearId, assigned.GetProperty("courierId").GetGuid());

        var log = await HttpAssert.Ok(admin.GetAsync($"/api/admin/delivery/auto-assign/log?orderId={order.Id}"));
        var entry = log.GetProperty("items").EnumerateArray().First();
        Assert.Equal("Assigned", entry.GetProperty("outcome").GetString());
        Assert.Equal(nearId, entry.GetProperty("courierId").GetGuid());
        Assert.Equal(JsonValueKind.Array, entry.GetProperty("candidates").ValueKind);

        // Ручное переназначение по-прежнему работает.
        var (otherId, _) = await Scenario.CourierAsync(factory);
        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/reassign", new { courierId = otherId, reason = "Ближе к складу" }));
    }

    [Fact]
    public async Task Route_orders_stops_and_accepts_manual_order()
    {
        var first = await Scenario.ReadyOrderAsync(factory);
        var second = await Scenario.ReadyOrderAsync(factory);
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, first.Id, courierId);
        await Scenario.AssignAsync(factory, second.Id, courierId);
        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/location", new { lat = 38.55, lng = 68.76 }));

        var route = await HttpAssert.Ok(courier.GetAsync("/api/courier/route"));
        Assert.False(route.GetProperty("isManual").GetBoolean());
        var stops = route.GetProperty("stops").EnumerateArray().ToList();
        Assert.Equal(2, stops.Count);
        Assert.Equal(new[] { 1, 2 }, stops.Select(s => s.GetProperty("position").GetInt32()));
        Assert.True(stops[0].GetProperty("distanceFromPreviousMeters").GetInt32() > 0);
        Assert.True(stops[1].GetProperty("etaAt").GetDateTime() > stops[0].GetProperty("etaAt").GetDateTime());

        var reversed = stops.Select(s => s.GetProperty("orderId").GetGuid()).Reverse().ToArray();
        var manual = await HttpAssert.Ok(courier.PutAsJsonAsync("/api/courier/route/order", new { orderIds = reversed }));
        Assert.True(manual.GetProperty("isManual").GetBoolean());
        Assert.Equal(reversed, manual.GetProperty("stops").EnumerateArray().Select(s => s.GetProperty("orderId").GetGuid()));

        await HttpAssert.Fails(courier.PutAsJsonAsync("/api/courier/route/order", new { orderIds = new[] { first.Id } }),
            HttpStatusCode.Conflict, "route_mismatch");
        await HttpAssert.Fails(courier.PutAsJsonAsync("/api/courier/route/order", new { orderIds = new[] { first.Id, first.Id } }),
            HttpStatusCode.Conflict, "route_mismatch");

        var auto = await HttpAssert.Ok(courier.PutAsJsonAsync("/api/courier/route/order", new { orderIds = Array.Empty<Guid>() }));
        Assert.False(auto.GetProperty("isManual").GetBoolean());
    }

    [Fact]
    public async Task Tracking_gives_eta_and_numbers_stay_hidden()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, order.Id, courierId);

        var dto = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{order.Id}"));
        Assert.DoesNotContain("900123456", dto.GetProperty("contactPhone").GetString());
        await HttpAssert.Fails(order.Customer.GetAsync($"/api/store/orders/{order.Id}/call-courier-number"), HttpStatusCode.Conflict, "call_unavailable");

        var call = await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{order.Id}/call-number"));
        Assert.Equal("+992000000000", call.GetProperty("number").GetString());
        Assert.DoesNotContain("900123456", call.GetRawText());

        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));
        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/location", new { lat = 38.55, lng = 68.76 }));

        var tracking = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}/tracking"));
        Assert.Equal("route", tracking.GetProperty("etaSource").GetString());
        Assert.True(tracking.GetProperty("etaMinutes").GetInt32() > 0);
        Assert.Equal(0, tracking.GetProperty("stopsBefore").GetInt32());

        var forCustomer = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}/call-courier-number"));
        Assert.Equal("+992000000000", forCustomer.GetProperty("number").GetString());

        var (_, stranger) = await Scenario.CourierAsync(factory);
        await HttpAssert.Fails(stranger.GetAsync($"/api/courier/orders/{order.Id}/call-number"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delivery_photo_is_private_and_visible_to_staff_with_rights()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        await Scenario.AssignAsync(factory, order.Id, courierId);
        var url = $"/api/courier/orders/{order.Id}/photo";

        await HttpAssert.Fails(courier.PostAsync(url, Files.Multipart(Files.Png, "a.png")), HttpStatusCode.Conflict, "photo_not_allowed");
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Fails(courier.PostAsync(url, Files.Multipart("это не картинка, а текст"u8.ToArray(), "a.png", "image/png")),
            HttpStatusCode.BadRequest, "image_bad_format");
        var uploaded = await HttpAssert.Ok(courier.PostAsync(url, Files.Multipart(Files.Png, "../../a.png")));
        Assert.Equal("image/png", uploaded.GetProperty("contentType").GetString());
        Assert.Equal(JsonValueKind.Null, uploaded.GetProperty("url").ValueKind);
        Assert.Equal(1, (await HttpAssert.Ok(courier.GetAsync($"/api/courier/orders/{order.Id}"))).GetProperty("photoCount").GetInt32());

        var (_, stranger) = await Scenario.CourierAsync(factory);
        await HttpAssert.Fails(stranger.PostAsync(url, Files.Multipart(Files.Png, "a.png")), HttpStatusCode.NotFound);

        var admin = await AdminAsync();
        var list = await HttpAssert.Ok(admin.GetAsync($"/api/admin/orders/{order.Id}/photos"));
        var link = list[0].GetProperty("url").GetString()!;
        var file = await admin.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, file.StatusCode);
        Assert.Equal(Files.Png, await file.Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.Anonymous().GetAsync(link)).StatusCode);

        var (_, viewer) = await factory.NewUserAsync(UserType.Admin, Permissions.Orders.View);
        await HttpAssert.Fails(factory.As(viewer).GetAsync(link), HttpStatusCode.Forbidden, "personal_data_forbidden");
    }

    [Fact]
    public async Task Schedule_is_planned_by_admin_and_visible_to_courier()
    {
        var admin = await AdminAsync();
        var (courierId, courier) = await Scenario.CourierAsync(factory, onShift: false);
        var url = $"/api/admin/couriers/{courierId}/schedule";

        var entry = await HttpAssert.Ok(admin.PostAsJsonAsync(url, new { date = Day(1), from = "09:00", to = "18:00", note = "Центр" }));
        var id = entry.GetProperty("id").GetGuid();
        await HttpAssert.Fails(admin.PostAsJsonAsync(url, new { date = Day(1), from = "17:00", to = "20:00" }), HttpStatusCode.Conflict, "shift_overlap");
        await HttpAssert.Fails(admin.PostAsJsonAsync(url, new { date = Day(-1), from = "09:00", to = "10:00" }), HttpStatusCode.BadRequest, "date_in_past");
        await HttpAssert.Fails(admin.PostAsJsonAsync(url, new { date = Day(2), from = "10:00", to = "09:00" }), HttpStatusCode.BadRequest);
        await HttpAssert.Ok(admin.PutAsJsonAsync($"{url}/{id}", new { date = Day(1), from = "10:00", to = "18:00" }));

        var mine = await HttpAssert.Ok(courier.GetAsync($"/api/courier/schedule?from={Today}&to={Day(7)}"));
        Assert.Equal("10:00:00", mine[0].GetProperty("from").GetString());

        var (_, viewer) = await factory.NewUserAsync(UserType.Admin, Permissions.Couriers.View);
        await HttpAssert.Ok(factory.As(viewer).GetAsync(url));
        await HttpAssert.Fails(factory.As(viewer).DeleteAsync($"{url}/{id}"), HttpStatusCode.Forbidden);

        await HttpAssert.Ok(admin.DeleteAsync($"{url}/{id}"));
        Assert.Equal(0, (await HttpAssert.Ok(courier.GetAsync("/api/courier/schedule"))).GetArrayLength());
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "couriers.schedule_delete" && a.EntityId == id.ToString())));
    }

    [Fact]
    public async Task Chat_goes_both_ways_in_real_time()
    {
        var (courierId, token) = await factory.NewUserAsync(UserType.Courier);
        var courier = factory.As(token);
        var (_, strangerToken) = await factory.NewUserAsync(UserType.Courier);
        var admin = await AdminAsync();

        var received = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        var leaked = false;
        await using var mine = Connect(token);
        await using var other = Connect(strangerToken);
        mine.On<JsonElement>("chatMessage", m => received.TrySetResult(m));
        other.On<JsonElement>("chatMessage", _ => leaked = true);
        await mine.StartAsync();
        await other.StartAsync();

        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/couriers/{courierId}/chat", new { text = "Заберите заказ на складе" }));
        var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(message.GetProperty("fromStaff").GetBoolean());
        Assert.Equal(courierId, message.GetProperty("courierId").GetGuid());
        Assert.False(leaked);

        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/chat", new { text = "Выезжаю" }));
        var conversations = await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers/chats"));
        var conversation = conversations.EnumerateArray().First(c => c.GetProperty("courierId").GetGuid() == courierId);
        Assert.Equal(1, conversation.GetProperty("unread").GetInt32());
        Assert.Equal("Выезжаю", conversation.GetProperty("lastText").GetString());

        var history = await HttpAssert.Ok(courier.GetAsync("/api/courier/chat"));
        Assert.Equal(2, history.GetArrayLength());
        Assert.Equal("Диспетчер", history[0].GetProperty("senderName").GetString());
        await HttpAssert.Ok(admin.GetAsync($"/api/admin/couriers/{courierId}/chat"));
        conversations = await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers/chats"));
        Assert.Equal(0, conversations.EnumerateArray().First(c => c.GetProperty("courierId").GetGuid() == courierId).GetProperty("unread").GetInt32());

        await HttpAssert.Fails(courier.PostAsJsonAsync("/api/courier/chat", new { text = "  " }), HttpStatusCode.BadRequest, "bad_message");
        await HttpAssert.Fails(courier.PostAsJsonAsync("/api/courier/chat", new { text = new string('a', 2001) }), HttpStatusCode.BadRequest, "bad_message");
    }

    private HubConnection Connect(string token) => new HubConnectionBuilder()
        .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/notifications"), o =>
        {
            o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();
}
