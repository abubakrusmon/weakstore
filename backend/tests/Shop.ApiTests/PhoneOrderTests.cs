using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;
using Shop.Domain.Users;

namespace Shop.ApiTests;

[Collection("api")]
public class PhoneOrderTests(ApiFactory factory)
{
    private async Task<HttpClient> RootAsync() => factory.As(await factory.AdminTokenAsync());

    private static object Body(Guid variantId, string phone, int quantity = 1) => new
    {
        contactName = "Фарход", contactPhone = phone, deliveryType = "Pickup", paymentMethod = "CashOnDelivery",
        items = new[] { new { variantId, quantity } }
    };

    private static async Task<Guid> VariantAsync(HttpClient admin)
    {
        var found = await HttpAssert.Ok(admin.GetAsync("/api/admin/order-products?search=GL-WPX"));
        return found[0].GetProperty("variantId").GetGuid();
    }

    [Fact]
    public async Task Creates_order_for_new_customer_and_reserves_stock()
    {
        var admin = await RootAsync();
        var variant = await VariantAsync(admin);
        var reserved = await factory.WithDbAsync(db => db.Stocks.Where(s => s.VariantId == variant).SumAsync(s => s.Reserved));

        var order = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/orders", Body(variant, "+992935550011", 2)));

        Assert.Equal("Confirmed", order.GetProperty("status").GetString());
        Assert.Equal(reserved + 2, await factory.WithDbAsync(db => db.Stocks.Where(s => s.VariantId == variant).SumAsync(s => s.Reserved)));
        var user = await factory.WithDbAsync(db => db.Users.SingleAsync(u => u.Phone == "+992935550011"));
        Assert.Equal(UserType.Customer, user.Type);
        Assert.False(user.PhoneConfirmed);

        // Повторный заказ на тот же номер не заводит второго клиента.
        await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/orders", Body(variant, "+992935550011")));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == "+992935550011")));
    }

    [Fact]
    public async Task Rejects_too_many_online_payment_and_missing_permission()
    {
        var admin = await RootAsync();
        var variant = await VariantAsync(admin);
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/orders", Body(variant, "+992935550022", 100_000)), HttpStatusCode.BadRequest);
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/orders", new
        {
            contactName = "Фарход", contactPhone = "+992935550022", deliveryType = "Pickup", paymentMethod = "Online",
            items = new[] { new { variantId = variant, quantity = 1 } }
        }), HttpStatusCode.BadRequest, "bad_payment_method");

        var (_, token) = await factory.NewUserAsync(UserType.Admin, Permissions.Orders.View);
        await HttpAssert.Fails(factory.As(token).PostAsJsonAsync("/api/admin/orders", Body(variant, "+992935550022")), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Edits_contact_until_courier_has_the_order()
    {
        var admin = await RootAsync();
        var order = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/orders", Body(await VariantAsync(admin), "+992935550033")));
        var id = order.GetProperty("id").GetGuid();

        var changed = await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/orders/{id}/contact",
            new { contactName = "Фаррух", contactPhone = "+992935550044", comment = "Позвонить заранее" }));
        Assert.Equal("Фаррух", changed.GetProperty("contactName").GetString());
        Assert.Equal("+992935550044", changed.GetProperty("contactPhone").GetString());

        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/orders/{id}/status", new { status = "Cancelled" }));
        await HttpAssert.Fails(admin.PutAsJsonAsync($"/api/admin/orders/{id}/contact",
            new { contactName = "Фаррух", contactPhone = "+992935550044" }), HttpStatusCode.Conflict, "cannot_edit");
    }
}
