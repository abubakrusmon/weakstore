using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Delivery;

namespace Shop.ApiTests;

[Collection("api")]
public class SecurityTests(ApiFactory factory)
{
    private async Task<HttpClient> RootAsync() => factory.As(await factory.AdminTokenAsync());

    private async Task<(Guid Id, HttpClient Client)> RestrictedAdminAsync(Action<AdminRestriction> limit, params string[] permissions)
    {
        var (id, token) = await factory.NewUserAsync(UserType.Admin, permissions);
        await factory.WithDbAsync(async db =>
        {
            var restriction = new AdminRestriction { UserId = id };
            limit(restriction);
            db.Add(restriction);
            return await db.SaveChangesAsync();
        });
        return (id, factory.As(token));
    }

    [Fact]
    public async Task Maintenance_closes_the_shop_for_customers_only()
    {
        var root = await RootAsync();
        var customer = factory.As((await factory.NewUserAsync(UserType.Customer)).Token);
        var courier = factory.As((await factory.NewUserAsync(UserType.Courier)).Token);
        try
        {
            await HttpAssert.Ok(root.PutAsJsonAsync("/api/superadmin/settings",
                new { values = new Dictionary<string, string> { ["system.maintenance"] = "1", ["system.maintenance_message"] = "Скоро вернёмся" } }));

            var closed = await customer.GetAsync("/api/store/products");
            Assert.Equal(HttpStatusCode.ServiceUnavailable, closed.StatusCode);
            Assert.NotNull(closed.Headers.RetryAfter);
            var body = await ApiFactory.JsonOf(closed);
            Assert.Equal("maintenance", body.GetProperty("code").GetString());
            Assert.Equal("Скоро вернёмся", body.GetProperty("detail").GetString());
            await HttpAssert.Fails(factory.Anonymous().GetAsync("/api/store/pages"), HttpStatusCode.ServiceUnavailable, "maintenance");

            Assert.True((await HttpAssert.Ok(factory.Anonymous().GetAsync("/api/system/status"))).GetProperty("maintenance").GetBoolean());
            await HttpAssert.Ok(root.GetAsync("/api/store/products"));
            await HttpAssert.Ok(root.GetAsync("/api/admin/orders"));
            await HttpAssert.Ok(courier.GetAsync("/api/courier/orders"));
            Assert.True((await factory.Anonymous().GetAsync("/health")).IsSuccessStatusCode);
        }
        finally
        {
            await HttpAssert.Ok(root.PutAsJsonAsync("/api/superadmin/settings",
                new { values = new Dictionary<string, string> { ["system.maintenance"] = "0" } }));
        }
        await HttpAssert.Ok(customer.GetAsync("/api/store/products"));
    }

    [Theory]
    [InlineData("/health")]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_checks_answer_without_a_token(string path) =>
        Assert.True((await factory.Anonymous().GetAsync(path)).IsSuccessStatusCode);

    [Fact]
    public async Task Hours_and_account_expiry_apply_to_an_already_issued_token()
    {
        var hour = DateTime.UtcNow.Hour;
        var (_, outside) = await RestrictedAdminAsync(r => { r.AllowedHourFromUtc = (hour + 2) % 24; r.AllowedHourToUtc = (hour + 4) % 24; }, Permissions.Orders.View);
        await HttpAssert.Fails(outside.GetAsync("/api/admin/orders"), HttpStatusCode.Forbidden);

        var (_, expired) = await RestrictedAdminAsync(r => r.AccessExpiresAt = DateTime.UtcNow.AddMinutes(-1), Permissions.Orders.View);
        await HttpAssert.Fails(expired.GetAsync("/api/admin/orders"), HttpStatusCode.Forbidden);

        var (_, wrongIp) = await RestrictedAdminAsync(r => r.AllowedIps = ["203.0.113.7"], Permissions.Orders.View);
        await HttpAssert.Fails(wrongIp.GetAsync("/api/admin/orders"), HttpStatusCode.Forbidden);
    }

    private async Task<(HubConnection Hub, Task Closed)> ConnectAsync(string token)
    {
        var hub = new HubConnectionBuilder().WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/notifications"), o =>
        {
            o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
            o.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
            o.AccessTokenProvider = () => Task.FromResult<string?>(token);
        }).Build();
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.Closed += _ => { closed.TrySetResult(); return Task.CompletedTask; };
        await hub.StartAsync();
        return (hub, closed.Task);
    }

    [Fact]
    public async Task Blocking_a_user_drops_their_open_connections()
    {
        var root = await RootAsync();
        var (courierId, token) = await factory.NewUserAsync(UserType.Courier);
        var (_, otherToken) = await factory.NewUserAsync(UserType.Courier);
        var (blocked, closed) = await ConnectAsync(token);
        var (other, otherClosed) = await ConnectAsync(otherToken);
        await using var first = blocked;
        await using var second = other;

        await HttpAssert.Ok(root.PostAsJsonAsync($"/api/admin/couriers/{courierId}/block", new { block = true }));

        await closed.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.False(otherClosed.IsCompleted);
        // Токен ещё не просрочен, но новое соединение уже не принимается.
        await Assert.ThrowsAnyAsync<Exception>(async () => await ConnectAsync(token));
    }

    [Fact]
    public async Task Changing_permissions_takes_effect_at_once_and_reconnects()
    {
        var root = await RootAsync();
        var (id, token) = await factory.NewUserAsync(UserType.Admin, Permissions.Orders.View);
        var admin = factory.As(token);
        await HttpAssert.Ok(admin.GetAsync("/api/admin/orders"));
        var (hub, closed) = await ConnectAsync(token);
        await using var connection = hub;

        await factory.WithDbAsync(async db =>
        {
            db.RemoveRange(await db.Set<UserPermissionOverride>().Where(o => o.UserId == id).ToListAsync());
            return await db.SaveChangesAsync();
        });

        await closed.WaitAsync(TimeSpan.FromSeconds(15));
        await HttpAssert.Fails(admin.GetAsync("/api/admin/orders"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Warehouse_scope_limits_stock_lists_and_changes()
    {
        var (mine, other, variantId) = await factory.WithDbAsync(async db =>
        {
            var a = Warehouse.Create($"Свой {Guid.NewGuid():N}", null);
            var b = Warehouse.Create($"Чужой {Guid.NewGuid():N}", null);
            db.Warehouses.AddRange(a, b);
            var variant = await db.ProductVariants.Select(v => v.Id).FirstAsync();
            var sa = Stock.Create(variant, a.Id, 3);
            var sb = Stock.Create(variant, b.Id, 4);
            db.Stocks.AddRange(sa, sb);
            await db.SaveChangesAsync();
            return (a.Id, b.Id, variant);
        });
        var (_, admin) = await RestrictedAdminAsync(r => r.WarehouseIds = [mine], Permissions.Stock.View, Permissions.Stock.Adjust);

        var warehouses = await HttpAssert.Ok(admin.GetAsync("/api/admin/warehouses"));
        Assert.Equal(mine, Assert.Single(warehouses.EnumerateArray()).GetProperty("id").GetGuid());
        var stock = await HttpAssert.Ok(admin.GetAsync("/api/admin/stock?pageSize=200"));
        Assert.All(stock.GetProperty("items").EnumerateArray(), i => Assert.Equal(mine, i.GetProperty("warehouseId").GetGuid()));
        var foreign = await HttpAssert.Ok(admin.GetAsync($"/api/admin/stock?warehouseId={other}"));
        Assert.Equal(0, foreign.GetProperty("total").GetInt32());

        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/stock/receive", new { variantId, warehouseId = other, quantity = 1 }), HttpStatusCode.Forbidden);
        await HttpAssert.Fails(admin.PutAsJsonAsync($"/api/admin/warehouses/{other}", new { name = "Захват" }), HttpStatusCode.Forbidden, "out_of_scope");
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/warehouses", new { name = "Новый" }), HttpStatusCode.Forbidden, "out_of_scope");
    }

    [Fact]
    public async Task Zone_scope_covers_zones_couriers_money_and_payments()
    {
        var (mine, other) = await factory.WithDbAsync(async db =>
        {
            var a = DeliveryZone.Create($"Своя {Guid.NewGuid():N}", 10, null, 0, null);
            var b = DeliveryZone.Create($"Чужая {Guid.NewGuid():N}", 10, null, 0, null);
            db.DeliveryZones.AddRange(a, b);
            await db.SaveChangesAsync();
            return (a.Id, b.Id);
        });
        var (ownCourier, _) = await factory.NewUserAsync(UserType.Courier);
        var (foreignCourier, _) = await factory.NewUserAsync(UserType.Courier);
        await factory.WithDbAsync(async db =>
        {
            (await db.Couriers.FirstAsync(c => c.Id == ownCourier)).ZoneIds = [mine];
            (await db.Couriers.FirstAsync(c => c.Id == foreignCourier)).ZoneIds = [other];
            return await db.SaveChangesAsync();
        });
        var (_, admin) = await RestrictedAdminAsync(r => r.ZoneIds = [mine], Permissions.Couriers.View, Permissions.Couriers.Manage,
            Permissions.Couriers.Payouts, Permissions.Delivery.ManageZones, Permissions.Delivery.ManageSlots, Permissions.Payments.View);

        var zones = await HttpAssert.Ok(admin.GetAsync("/api/admin/zones"));
        Assert.Equal(mine, Assert.Single(zones.EnumerateArray()).GetProperty("id").GetGuid());
        await HttpAssert.Fails(admin.DeleteAsync($"/api/admin/zones/{other}"), HttpStatusCode.Forbidden, "out_of_zone");
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/slots", new { zoneId = other, date = "2030-01-01", from = "10:00", to = "12:00", capacity = 1 }),
            HttpStatusCode.Forbidden, "out_of_zone");

        var couriers = (await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers"))).EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ToList();
        Assert.Contains(ownCourier, couriers);
        Assert.DoesNotContain(foreignCourier, couriers);

        await HttpAssert.Ok(admin.GetAsync($"/api/admin/couriers/{ownCourier}/stats"));
        await HttpAssert.Fails(admin.GetAsync($"/api/admin/couriers/{foreignCourier}/stats"), HttpStatusCode.Forbidden, "out_of_zone");
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/couriers/{foreignCourier}/cash-handover", new { amount = 1 }), HttpStatusCode.Forbidden, "out_of_zone");
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/couriers/{foreignCourier}/block", new { block = true }), HttpStatusCode.Forbidden, "out_of_zone");

        // Заказ без зоны (самовывоз и т.п.) и чужие зоны в списке платежей ограниченному админу не видны.
        var order = await Scenario.OrderAsync(factory);
        await factory.WithDbAsync(async db =>
        {
            db.Entry(await db.Orders.FirstAsync(o => o.Id == order.Id)).Property(o => o.DeliveryZoneId).CurrentValue = other;
            // Тестовые зоны без полигона не должны влиять на оформление в остальных тестах.
            foreach (var zone in await db.DeliveryZones.Where(z => z.Id == mine || z.Id == other).ToListAsync())
                db.Entry(zone).Property(z => z.IsActive).CurrentValue = false;
            return await db.SaveChangesAsync();
        });
        var payments = await HttpAssert.Ok(admin.GetAsync("/api/admin/payments"));
        Assert.Equal(0, payments.GetProperty("total").GetInt32());
    }
}
