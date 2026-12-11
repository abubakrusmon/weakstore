using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;
using Shop.Domain.Notifications;

namespace Shop.ApiTests;

[Collection("api")]
public class ContentTests(ApiFactory factory)
{
    private async Task<HttpClient> AdminAsync() => factory.As(await factory.AdminTokenAsync());

    [Fact]
    public async Task Pages_are_public_only_when_published()
    {
        var admin = await AdminAsync();
        var page = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/pages",
            new { slug = "delivery-info", title = "Доставка", body = "## Как мы доставляем", isPublished = false }));
        var id = page.GetProperty("id").GetGuid();
        await HttpAssert.Fails(factory.Anonymous().GetAsync("/api/store/pages/delivery-info"), HttpStatusCode.NotFound);
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/pages", new { slug = "delivery-info", title = "x", body = "x", isPublished = true }),
            HttpStatusCode.Conflict, "slug_taken");
        await HttpAssert.Fails(admin.PostAsJsonAsync("/api/admin/pages", new { slug = "Плохой slug", title = "x", body = "x", isPublished = true }),
            HttpStatusCode.BadRequest);

        await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/pages/{id}",
            new { slug = "delivery-info", title = "Доставка", body = "Текст", isPublished = true }));
        var open = await HttpAssert.Ok(factory.Anonymous().GetAsync("/api/store/pages/delivery-info"));
        Assert.Equal("Текст", open.GetProperty("body").GetString());
        var links = await HttpAssert.Ok(factory.Anonymous().GetAsync("/api/store/pages"));
        Assert.Contains(links.EnumerateArray(), l => l.GetProperty("slug").GetString() == "delivery-info");

        await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/pages/{id}"));
        await HttpAssert.Fails(factory.Anonymous().GetAsync("/api/store/pages/delivery-info"), HttpStatusCode.NotFound);
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "content.delete_page" && a.EntityId == id.ToString())));
    }

    [Fact]
    public async Task Edited_notification_template_is_used_for_new_messages()
    {
        var admin = await AdminAsync();
        const string url = "/api/admin/notification-templates/courier_on_the_way/Email";
        await HttpAssert.Fails(admin.PutAsJsonAsync(url, new { title = "WeakStore", body = "Едем!" }),
            HttpStatusCode.BadRequest, "template_missing_placeholder");
        await HttpAssert.Fails(admin.PutAsJsonAsync(url, new { title = "WeakStore", body = "Код {code} {password}" }),
            HttpStatusCode.BadRequest, "template_unknown_placeholder");
        await HttpAssert.Fails(admin.PutAsJsonAsync("/api/admin/notification-templates/nothing/Sms", new { title = "a", body = "b" }),
            HttpStatusCode.NotFound);

        await HttpAssert.Ok(admin.PutAsJsonAsync(url, new { title = "WeakStore", body = "Заказ {number} в пути, код {code}" }));
        try
        {
            var order = await Scenario.ReadyOrderAsync(factory);
            var (courierId, courier) = await Scenario.CourierAsync(factory);
            await Scenario.AssignAsync(factory, order.Id, courierId);
            await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "picked_up"));
            await HttpAssert.Ok(Scenario.StatusAsync(courier, order.Id, "on_the_way"));

            var code = await Scenario.DeliveryCodeAsync(order);
            var message = await factory.WithDbAsync(db => db.Outbox.AsNoTracking()
                .SingleAsync(m => m.OrderId == order.Id && m.Kind == "courier_on_the_way" && m.Channel == NotificationChannel.Email));
            Assert.Equal($"Заказ {{number}} в пути, код {code}", message.Body);

            var list = await HttpAssert.Ok(admin.GetAsync("/api/admin/notification-templates"));
            var item = list.EnumerateArray().First(t => t.GetProperty("key").GetString() == "courier_on_the_way" && t.GetProperty("channel").GetString() == "Email");
            Assert.True(item.GetProperty("isCustomized").GetBoolean());
        }
        finally
        {
            await HttpAssert.Ok(admin.DeleteAsync(url));
        }
    }

    [Fact]
    public async Task Discount_changes_price_in_catalog_and_cart_within_its_period()
    {
        var admin = await AdminAsync();
        var (_, token) = await factory.NewUserAsync(UserType.Customer);
        var customer = factory.As(token);
        var product = await HttpAssert.Ok(customer.GetAsync("/api/store/products/weakbuds"));
        var variant = product.GetProperty("variants")[0];
        var price = variant.GetProperty("price").GetDecimal();
        var productId = product.GetProperty("id").GetGuid();
        var cart = await HttpAssert.Ok(customer.PostAsJsonAsync("/api/store/cart/items", new { variantId = variant.GetProperty("id").GetGuid(), quantity = 1 }));
        Assert.Equal(price, cart.GetProperty("subtotal").GetDecimal());

        var discount = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/discounts",
            new { name = "Неделя наушников", percent = 10, productIds = new[] { productId } }));
        var id = discount.GetProperty("id").GetGuid();
        try
        {
            var discounted = Math.Round(price * 0.9m, 2);
            cart = await HttpAssert.Ok(customer.GetAsync("/api/store/cart"));
            Assert.Equal(discounted, cart.GetProperty("subtotal").GetDecimal(), 0);

            // Период в будущем — скидка ещё не действует.
            await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/discounts/{id}", new
            {
                name = "Потом", percent = 10, productIds = new[] { productId },
                startsAt = DateTime.UtcNow.AddDays(1), endsAt = DateTime.UtcNow.AddDays(2)
            }));
            cart = await HttpAssert.Ok(customer.GetAsync("/api/store/cart"));
            Assert.Equal(price, cart.GetProperty("subtotal").GetDecimal());
        }
        finally
        {
            await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/discounts/{id}"));
        }
        await HttpAssert.Fails(admin.GetAsync($"/api/admin/discounts/{id}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Admin_limited_by_categories_cannot_discount_whole_catalog()
    {
        var (adminId, token) = await factory.NewUserAsync(UserType.Admin, Permissions.Marketing.ManageDiscounts);
        var category = await factory.WithDbAsync(db => db.Categories.Select(c => c.Id).FirstAsync());
        await factory.WithDbAsync(async db =>
        {
            db.AdminRestrictions.Add(new AdminRestriction { UserId = adminId, CategoryIds = [category], MaxDiscountPercent = 20 });
            return await db.SaveChangesAsync();
        });
        var client = factory.As(token);
        await HttpAssert.Fails(client.PostAsJsonAsync("/api/admin/discounts", new { name = "Всё", percent = 5 }), HttpStatusCode.Forbidden, "out_of_scope");
        await HttpAssert.Fails(client.PostAsJsonAsync("/api/admin/discounts", new { name = "Много", percent = 50, categoryIds = new[] { category } }),
            HttpStatusCode.Forbidden, "discount_limit_exceeded");
        var own = await HttpAssert.Ok(client.PostAsJsonAsync("/api/admin/discounts",
            new { name = "Своя", percent = 5, categoryIds = new[] { category }, startsAt = DateTime.UtcNow.AddYears(1) }));
        await HttpAssert.Ok(client.DeleteAsync($"/api/admin/discounts/{own.GetProperty("id").GetGuid()}"));
    }

    [Fact]
    public async Task Review_photos_editing_and_moderation()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        await Scenario.DeliverAsync(factory, order);
        var created = await HttpAssert.Ok(order.Customer.PostAsJsonAsync("/api/store/products/weakbuds/reviews", new { rating = 4, text = "Хорошо" }));
        var id = created.GetProperty("id").GetGuid();
        var admin = await AdminAsync();
        await HttpAssert.Ok(admin.PostAsJsonAsync($"/api/admin/reviews/{id}/moderate", new { approve = true }));

        var photos = $"/api/store/reviews/{id}/photos";
        await HttpAssert.Fails(order.Customer.PostAsync(photos, Files.Multipart("не картинка, просто текст"u8.ToArray(), "a.jpg")),
            HttpStatusCode.BadRequest, "image_bad_format");
        var withPhoto = await HttpAssert.Ok(order.Customer.PostAsync(photos, Files.Multipart(Files.Png, "a.png")));
        // Новое фото возвращает опубликованный отзыв на модерацию.
        Assert.Equal("Pending", withPhoto.GetProperty("status").GetString());
        var url = withPhoto.GetProperty("photoUrls")[0].GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await factory.Anonymous().GetAsync(url)).StatusCode);
        for (var i = 1; i < 5; i++) await HttpAssert.Ok(order.Customer.PostAsync(photos, Files.Multipart(Files.Png, "a.png")));
        await HttpAssert.Fails(order.Customer.PostAsync(photos, Files.Multipart(Files.Png, "a.png")), HttpStatusCode.Conflict, "too_many_images");

        var (_, strangerToken) = await factory.NewUserAsync(UserType.Customer);
        var stranger = factory.As(strangerToken);
        await HttpAssert.Fails(stranger.PostAsync(photos, Files.Multipart(Files.Png, "a.png")), HttpStatusCode.NotFound);
        await HttpAssert.Fails(stranger.PutAsJsonAsync($"/api/store/reviews/{id}", new { rating = 1 }), HttpStatusCode.NotFound);
        await HttpAssert.Fails(stranger.DeleteAsync($"/api/store/reviews/{id}"), HttpStatusCode.NotFound);

        var mine = await HttpAssert.Ok(order.Customer.GetAsync("/api/store/reviews/mine"));
        Assert.Equal(5, mine[0].GetProperty("photoUrls").GetArrayLength());

        var removed = await HttpAssert.Ok(order.Customer.DeleteAsync($"{photos}?url={Uri.EscapeDataString(url)}"));
        Assert.Equal(4, removed.GetProperty("photoUrls").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await factory.Anonymous().GetAsync(url)).StatusCode);

        var edited = await HttpAssert.Ok(order.Customer.PutAsJsonAsync($"/api/store/reviews/{id}", new { rating = 5, text = "Отлично" }));
        Assert.Equal(5, edited.GetProperty("rating").GetInt32());
        await HttpAssert.Ok(order.Customer.DeleteAsync($"/api/store/reviews/{id}"));
        Assert.Equal(0, (await HttpAssert.Ok(order.Customer.GetAsync("/api/store/reviews/mine"))).GetArrayLength());
    }

    [Fact]
    public async Task Banners_and_collections_can_be_changed_and_removed()
    {
        var admin = await AdminAsync();
        var banner = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/banners",
            new { title = "Скидки", imageUrl = "https://example.com/a.png", sortOrder = 1, isActive = true }));
        var bannerId = banner.GetProperty("id").GetGuid();
        var changed = await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/banners/{bannerId}",
            new { title = "Распродажа", imageUrl = "https://example.com/b.png", sortOrder = 2 }));
        Assert.Equal("Распродажа", changed.GetProperty("title").GetString());
        await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/banners/{bannerId}"));
        await HttpAssert.Fails(admin.PutAsJsonAsync($"/api/admin/banners/{bannerId}", new { title = "x", imageUrl = "https://example.com/b.png" }),
            HttpStatusCode.NotFound);

        var collection = await HttpAssert.Ok(admin.PostAsJsonAsync("/api/admin/collections", new { title = "Хиты", slug = "hits-test" }));
        var collectionId = collection.GetProperty("id").GetGuid();
        await HttpAssert.Ok(admin.PutAsJsonAsync($"/api/admin/collections/{collectionId}", new { title = "Лучшее", slug = "hits-test" }));
        await HttpAssert.Ok(admin.DeleteAsync($"/api/admin/collections/{collectionId}"));
    }
}
