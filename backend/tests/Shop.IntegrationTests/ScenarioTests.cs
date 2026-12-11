using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shop.ApiTests;
using Shop.Application.Common;
using Shop.Infrastructure.Persistence;

namespace Shop.IntegrationTests;

/// <summary>Ключевые сценарии на настоящем PostgreSQL: транзакции, конкуренция, ограничения схемы и перевод запросов в SQL.</summary>
[Collection("postgres")]
public class ScenarioTests(PostgresApi api)
{
    private ApiFactory Factory => api.Factory;

    private async Task PayAsync(ReadyOrder order)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook")
        {
            Content = new StringContent(JsonSerializer.Serialize(new { orderId = order.Id, providerPaymentId = $"it-{order.Id:N}" }), Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Webhook-Secret", ApiFactory.WebhookSecret);
        await HttpAssert.Ok(Factory.Anonymous().SendAsync(request));
    }

    private Task<JsonElement> OrderOf(ReadyOrder order) => HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}"));

    private async Task<HttpClient> AdminAsync() => Factory.As(await Factory.AdminTokenAsync());

    [PostgresFact]
    public async Task Database_is_built_by_migrations()
    {
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(db.Database.IsNpgsql());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [PostgresFact]
    public async Task Ready_turns_unhealthy_when_a_migration_is_missing()
    {
        Assert.Equal(HttpStatusCode.OK, (await Factory.Anonymous().GetAsync("/health/ready")).StatusCode);
        using var scope = Factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var last = (await db.Database.GetAppliedMigrationsAsync()).Last();
        var version = Microsoft.EntityFrameworkCore.Infrastructure.ProductInfo.GetVersion();
        // Только запись об истории во временной тестовой базе; таблицы не меняются.
        await db.Database.ExecuteSqlAsync($"DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = {last}");
        try
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await Factory.Anonymous().GetAsync("/health/ready")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Factory.Anonymous().GetAsync("/health/live")).StatusCode);
        }
        finally
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES ({last}, {version})");
        }
    }

    [PostgresFact]
    public async Task Checkout_payment_assignment_delivery_and_refund()
    {
        var order = await Scenario.OrderAsync(Factory, payment: "Online");
        Assert.Equal("AwaitingPayment", (await OrderOf(order)).GetProperty("status").GetString());
        await PayAsync(order);
        await PayAsync(order);
        Assert.Equal("Confirmed", (await OrderOf(order)).GetProperty("status").GetString());

        var admin = await AdminAsync();
        foreach (var status in new[] { "Assembling", "ReadyForDelivery" })
            await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/status", new { status }));

        var (courierId, courier) = await Scenario.CourierAsync(Factory);
        await Scenario.AssignAsync(Factory, order.Id, courierId);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));
        await HttpAssert.Fails(Scenario.StatusAsync(courier, order.Id, "delivered", "0000x"), HttpStatusCode.BadRequest);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "delivered", await Scenario.DeliveryCodeAsync(order)));
        Assert.Equal("Delivered", (await OrderOf(order)).GetProperty("status").GetString());

        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{order.Id}/refund", new { reason = "Возврат товара" }));
        Assert.Equal("Refunded", (await OrderOf(order)).GetProperty("paymentStatus").GetString());
    }

    [PostgresFact]
    public async Task Failed_delivery_returns_goods_to_stock()
    {
        var variant = await Factory.WithDbAsync(db => db.ProductVariants.Where(v => db.Products.Any(p => p.Id == v.ProductId && p.Slug == "weakbuds"))
            .Select(v => v.Id).FirstAsync());
        Task<int> Free() => Factory.WithDbAsync(db => db.Stocks.Where(s => s.VariantId == variant).SumAsync(s => s.Quantity - s.Reserved));

        var before = await Free();
        var order = await Scenario.ReadyOrderAsync(Factory);
        Assert.Equal(before - 1, await Free());
        var (courierId, courier) = await Scenario.CourierAsync(Factory);
        await Scenario.AssignAsync(Factory, order.Id, courierId);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));
        await Scenario.PhotoAsync(courier, order.Id);
        await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "failed", reason: "Клиент не отвечает"));
        await HttpAssert.Ok((await AdminAsync()).PostAsJsonAsync($"/api/admin/orders/{order.Id}/status", new { status = "Returned" }));
        Assert.Equal(before, await Free());
    }

    [PostgresFact]
    public async Task Last_item_cannot_be_sold_twice_by_parallel_checkouts()
    {
        var admin = await AdminAsync();
        var variant = await Factory.WithDbAsync(db => db.ProductVariants.Where(v => db.Products.Any(p => p.Id == v.ProductId && p.Slug == "weakbuds"))
            .Select(v => v.Id).FirstAsync());
        // Оставляем ровно одну свободную единицу на всех складах.
        var stocks = await Factory.WithDbAsync(db => db.Stocks.AsNoTracking().Where(s => s.VariantId == variant).ToListAsync());
        for (var i = 0; i < stocks.Count; i++)
        {
            var extra = stocks[i].Quantity - stocks[i].Reserved - (i == 0 ? 1 : 0);
            if (extra != 0)
                await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/stock/adjust",
                    new { variantId = variant, warehouseId = stocks[i].WarehouseId, delta = -extra, reason = "тест" }));
        }

        var buyers = new List<HttpClient>();
        for (var i = 0; i < 4; i++)
        {
            var buyer = Factory.As((await Factory.NewUserAsync(Shop.Domain.Access.UserType.Customer)).Token);
            await HttpAssert.Ok(buyer.PostAsJsonAsync("/api/store/cart/items", new { variantId = variant, quantity = 1 }));
            buyers.Add(buyer);
        }
        var results = await Task.WhenAll(buyers.Select(b => b.PostAsJsonAsync("/api/store/orders", new
        {
            deliveryType = "Courier", paymentMethod = "CashOnDelivery", contactName = "Али", contactPhone = "+992900123456",
            addressText = "Душанбе, Рудаки 1", lat = 38.57, lng = 68.78
        })));

        Assert.Single(results, r => r.IsSuccessStatusCode);
        Assert.All(results.Where(r => !r.IsSuccessStatusCode), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
        Assert.Equal(0, await Factory.WithDbAsync(db => db.Stocks.Where(s => s.VariantId == variant).SumAsync(s => s.Quantity - s.Reserved)));
        await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/stock/adjust",
            new { variantId = variant, warehouseId = stocks[0].WarehouseId, delta = 50, reason = "тест" }));
    }

    [PostgresFact]
    public async Task Advisory_lock_is_exclusive_between_instances()
    {
        var locks = Factory.Services.GetRequiredService<IDistributedLock>();
        var first = await locks.TryAcquireAsync("it-lock", default);
        Assert.NotNull(first);
        Assert.Null(await locks.TryAcquireAsync("it-lock", default));
        await first.DisposeAsync();
        await using var again = await locks.TryAcquireAsync("it-lock", default);
        Assert.NotNull(again);
    }
}
