using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Users;

namespace Shop.ApiTests;

[Collection("api")]
public class ScopeTests(ApiFactory factory)
{
    private async Task<HttpClient> RootAsync() => factory.As(await factory.AdminTokenAsync());

    private async Task<HttpClient> RestrictedAsync(Action<AdminRestriction> limit, params string[] permissions)
    {
        var (id, token) = await factory.NewUserAsync(UserType.Admin, permissions);
        await factory.WithDbAsync(async db =>
        {
            var restriction = new AdminRestriction { UserId = id };
            limit(restriction);
            db.Add(restriction);
            return await db.SaveChangesAsync();
        });
        return factory.As(token);
    }

    private Task<Guid> NewWarehouseAsync(string name) => factory.WithDbAsync(async db =>
    {
        var warehouse = Warehouse.Create(name, null);
        db.Warehouses.Add(warehouse);
        await db.SaveChangesAsync();
        return warehouse.Id;
    });

    /// <summary>Переносит все позиции заказа на другой склад прямо в базе: остатки и резерв для проверок области не важны.</summary>
    private Task MoveAsync(Guid orderId, Guid warehouseId) => factory.WithDbAsync(async db =>
    {
        var order = await db.Orders.Include(o => o.Items).FirstAsync(o => o.Id == orderId);
        foreach (var item in order.Items) item.WarehouseId = warehouseId;
        return await db.SaveChangesAsync();
    });

    /// <summary>Добавляет в заказ вторую позицию с другого склада.</summary>
    private Task AddLineAsync(Guid orderId, string sku, Guid warehouseId) => factory.WithDbAsync(async db =>
    {
        var order = await db.Orders.Include(o => o.Items).FirstAsync(o => o.Id == orderId);
        var variant = await db.ProductVariants.FirstAsync(v => v.Sku == sku);
        var item = order.AddItem(variant.Id, warehouseId, variant.Sku, "Вторая позиция", variant.Price, 1);
        item.DeliveredQuantity = 1;
        db.Entry(item).State = EntityState.Added;
        return await db.SaveChangesAsync();
    });

    private static List<Guid> Ids(JsonElement page, string property = "id") =>
        page.GetProperty("items").EnumerateArray().Select(x => x.GetProperty(property).GetGuid()).ToList();

    [Fact]
    public async Task Warehouse_restriction_filters_orders_payments_dashboard_and_reports()
    {
        var other = await NewWarehouseAsync("Склад для проверки области " + Guid.NewGuid().ToString("N"));
        var foreign = await Scenario.OrderAsync(factory);
        var own = await Scenario.ReadyOrderAsync(factory, "glass-wpx");
        var mixed = await Scenario.ReadyOrderAsync(factory);
        var fresh = await Scenario.OrderAsync(factory, "glass-wpx");
        await Scenario.DeliverAsync(factory, own);
        await Scenario.DeliverAsync(factory, mixed);
        await MoveAsync(own.Id, other);
        await MoveAsync(fresh.Id, other);
        await AddLineAsync(mixed.Id, "GL-WPX", other);

        var admin = await RestrictedAsync(r => r.WarehouseIds = [other], Permissions.Orders.View, Permissions.Orders.Edit,
            Permissions.Payments.View, Permissions.Customers.View, Permissions.Reports.Sales, Permissions.Reports.Finance);

        // Список и карточка: достаточно одной своей позиции.
        var list = Ids(await HttpAssert.Ok(admin.GetAsync("/api/admin/orders?pageSize=100")));
        Assert.Equal(new[] { own.Id, mixed.Id, fresh.Id }.Order(), list.Order());
        await HttpAssert.Ok(admin.GetAsync($"/api/admin/orders/{mixed.Id}"));
        await HttpAssert.Fails(admin.GetAsync($"/api/admin/orders/{foreign.Id}"), HttpStatusCode.Forbidden, "out_of_scope");

        // Изменение: все позиции должны быть своими.
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/orders/{mixed.Id}/status", new { status = "Returned" }),
            HttpStatusCode.Forbidden, "out_of_scope");
        await HttpAssert.Fails(admin.PostAsJsonAsync($"/api/admin/orders/{foreign.Id}/status", new { status = "Assembling" }),
            HttpStatusCode.Forbidden, "out_of_scope");
        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{fresh.Id}/status", new { status = "Assembling" }));

        // Платежи — деньги заказа целиком: только полностью свои заказы.
        var payments = Ids(await HttpAssert.Ok(admin.GetAsync("/api/admin/payments?pageSize=100")), "orderId");
        Assert.Equal(new[] { own.Id, fresh.Id }.Order(), payments.Order());
        await HttpAssert.Ok(admin.GetAsync($"/api/admin/orders/{own.Id}/payments"));
        await HttpAssert.Fails(admin.GetAsync($"/api/admin/orders/{mixed.Id}/payments"), HttpStatusCode.Forbidden, "out_of_scope");
        await HttpAssert.Fails(admin.GetAsync($"/api/admin/orders/{mixed.Id}/receipt"), HttpStatusCode.Forbidden, "out_of_scope");

        // Дашборд: заказы со своими позициями, выручка только по своим позициям.
        var price = await factory.WithDbAsync(db => db.ProductVariants.Where(v => v.Sku == "GL-WPX").Select(v => v.Price).FirstAsync());
        var dashboard = await HttpAssert.Ok(admin.GetAsync("/api/admin/dashboard"));
        Assert.Equal(3, dashboard.GetProperty("orders").GetInt32());
        Assert.Equal(2 * price, dashboard.GetProperty("revenue").GetDecimal());
        var statuses = dashboard.GetProperty("byStatus").EnumerateArray()
            .ToDictionary(x => x.GetProperty("status").GetString()!, x => x.GetProperty("count").GetInt32());
        Assert.Equal(2, statuses["Delivered"]);
        Assert.Equal(1, statuses["Assembling"]);
        var top = Assert.Single(dashboard.GetProperty("topProducts").EnumerateArray().ToList());
        Assert.Equal(2, top.GetProperty("quantity").GetInt32());

        var sales = await HttpAssert.Ok(admin.GetAsync("/api/admin/reports/sales"));
        var summary = sales.GetProperty("summary").EnumerateArray().ToDictionary(x => x.GetProperty("key").GetString()!, x => x.GetProperty("value"));
        Assert.Equal(2 * price, summary["itemsRevenue"].GetDecimal());
        Assert.False(summary.ContainsKey("deliveryFees"));

        // Карточка покупателя: чужой заказ не виден, сумма смешанного заказа в покупки не входит.
        var card = await HttpAssert.Ok(admin.GetAsync($"/api/admin/customers/{mixed.CustomerId}"));
        Assert.Equal(1, card.GetProperty("customer").GetProperty("ordersCount").GetInt32());
        Assert.Equal(0m, card.GetProperty("customer").GetProperty("totalSpent").GetDecimal());
        var stranger = await HttpAssert.Ok(admin.GetAsync($"/api/admin/customers/{foreign.CustomerId}"));
        Assert.Empty(stranger.GetProperty("orders").EnumerateArray());
    }

    [Fact]
    public async Task Category_restriction_filters_orders_and_payments()
    {
        var category = await factory.WithDbAsync(db => db.Categories.Where(c => c.Slug == "accessories").Select(c => c.Id).FirstAsync());
        var foreign = await Scenario.OrderAsync(factory);
        var own = await Scenario.OrderAsync(factory, "glass-wpx");
        var admin = await RestrictedAsync(r => r.CategoryIds = [category], Permissions.Orders.View, Permissions.Payments.View);

        var list = Ids(await HttpAssert.Ok(admin.GetAsync("/api/admin/orders?pageSize=100")));
        Assert.Contains(own.Id, list);
        Assert.DoesNotContain(foreign.Id, list);
        await HttpAssert.Fails(admin.GetAsync($"/api/admin/orders/{foreign.Id}"), HttpStatusCode.Forbidden, "out_of_scope");
        var payments = Ids(await HttpAssert.Ok(admin.GetAsync("/api/admin/payments?pageSize=100")), "orderId");
        Assert.Contains(own.Id, payments);
        Assert.DoesNotContain(foreign.Id, payments);

        // Без ограничения оба заказа на месте.
        var all = Ids(await HttpAssert.Ok((await RootAsync()).GetAsync("/api/admin/orders?pageSize=100")));
        Assert.Contains(own.Id, all);
        Assert.Contains(foreign.Id, all);
    }

    [Fact]
    public async Task Zone_list_returns_outline_and_districts_so_saving_the_form_keeps_them()
    {
        var root = await RootAsync();
        const string polygon = """{"type":"Polygon","coordinates":[[[10,10],[10.1,10],[10.1,10.1],[10,10.1],[10,10]]]}""";
        var body = new { name = "Зона с контуром", price = 10m, freeFrom = (decimal?)null, minOrderAmount = 0m, polygonGeoJson = polygon };
        var id = (await HttpAssert.Ok(root.PostAsJsonAsync("/api/admin/zones", body))).GetProperty("id").GetGuid();
        try
        {
            await HttpAssert.Ok(root.PutAsJsonAsync($"/api/admin/zones/{id}", new
            {
                body.name, body.price, body.freeFrom, body.minOrderAmount, polygonGeoJson = polygon,
                districts = new[] { "Сино" }, expressEnabled = false, isActive = true
            }));
            var zone = await FindAsync();
            AssertSameJson(polygon, zone);
            Assert.Equal("Сино", Assert.Single(zone.GetProperty("districts").EnumerateArray().ToList()).GetString());

            // Форма отправляет обратно то, что получила из списка: ничего не теряется.
            await HttpAssert.Ok(root.PutAsJsonAsync($"/api/admin/zones/{id}", JsonSerializer.Deserialize<object>(zone.GetRawText())!));
            var saved = await FindAsync();
            AssertSameJson(polygon, saved);
            Assert.Equal(1, saved.GetProperty("districts").GetArrayLength());
        }
        finally { await HttpAssert.Ok(root.DeleteAsync($"/api/admin/zones/{id}")); }

        // PostgreSQL хранит контур в jsonb и возвращает тот же GeoJSON с другими пробелами.
        static void AssertSameJson(string expected, JsonElement zone) => Assert.True(
            JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(zone.GetProperty("polygonGeoJson").GetString()!)));

        async Task<JsonElement> FindAsync() => (await HttpAssert.Ok(root.GetAsync("/api/admin/zones"))).EnumerateArray()
            .Single(z => z.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Unknown_review_status_is_rejected() =>
        await HttpAssert.Fails((await RootAsync()).GetAsync("/api/admin/reviews?status=Hidden"), HttpStatusCode.BadRequest, "bad_status");

    [Theory]
    [InlineData("/api/admin/reviews")]
    [InlineData("/api/admin/reviews?status=")]
    public async Task Empty_review_status_means_all_statuses(string url)
    {
        var root = await RootAsync();
        var all = await HttpAssert.Ok(root.GetAsync(url));
        var byStatus = 0;
        foreach (var status in new[] { "Pending", "Published", "Rejected" })
            byStatus += (await HttpAssert.Ok(root.GetAsync($"/api/admin/reviews?status={status}"))).GetProperty("total").GetInt32();
        Assert.Equal(byStatus, all.GetProperty("total").GetInt32());
    }
}
