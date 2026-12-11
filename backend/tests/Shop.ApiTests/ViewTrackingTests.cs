using System.Net;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;
using Shop.Domain.Users;

namespace Shop.ApiTests;

[Collection("api")]
public class ViewTrackingTests(ApiFactory factory)
{
    private const string Url = "/api/store/products/weakphone-lite";

    private async Task<HttpClient> CustomerAsync(string? session = null)
    {
        var client = factory.As((await factory.NewUserAsync(UserType.Customer)).Token);
        if (session is not null) client.DefaultRequestHeaders.Add("X-Session-Id", session);
        return client;
    }

    private Task<List<int>> RowsAsync(Guid productId) => factory.WithDbAsync(db =>
        db.ProductViews.Where(v => v.ProductId == productId).Select(v => v.Views).ToListAsync());

    [Fact]
    public async Task Views_are_counted_per_session_without_personal_data()
    {
        var first = await CustomerAsync("session-aaaaaaaaaaaaaaaa");
        var id = (await HttpAssert.Ok(first.GetAsync(Url))).GetProperty("id").GetGuid();
        var before = (await RowsAsync(id)).Sum();

        await HttpAssert.Ok(first.GetAsync(Url));
        // Та же сессия у другого пользователя — тот же счётчик: к пользователю она не привязана.
        await HttpAssert.Ok((await CustomerAsync("session-aaaaaaaaaaaaaaaa")).GetAsync(Url));
        Assert.Equal(before + 2, (await RowsAsync(id)).Sum());

        // Без заголовка сервер выдаёт cookie и дальше считает по ней же.
        var browser = await CustomerAsync();
        var response = await browser.GetAsync(Url);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ws_vid="));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        var rows = (await RowsAsync(id)).Count;
        var again = await browser.GetAsync(Url);
        Assert.False(again.Headers.Contains("Set-Cookie"));
        Assert.Equal(rows, (await RowsAsync(id)).Count);

        // Просмотры сотрудников не считаются.
        var total = (await RowsAsync(id)).Sum();
        var root = factory.As(await factory.AdminTokenAsync());
        await HttpAssert.Ok(root.GetAsync(Url));
        Assert.Equal(total, (await RowsAsync(id)).Sum());

        var keys = await factory.WithDbAsync(db => db.ProductViews.Where(v => v.ProductId == id).Select(v => v.SessionKey).ToListAsync());
        Assert.DoesNotContain("session-aaaaaaaaaaaaaaaa", keys);

        var report = await HttpAssert.Ok(root.GetAsync("/api/admin/reports/conversion"));
        var summary = report.GetProperty("summary").EnumerateArray().ToDictionary(x => x.GetProperty("key").GetString()!, x => x.GetProperty("value"));
        Assert.True(summary["productViews"].GetInt32() >= total);
        Assert.True(summary["viewSessions"].GetInt32() >= 2);
        var table = report.GetProperty("tables").EnumerateArray().Single(t => t.GetProperty("key").GetString() == "products");
        var line = table.GetProperty("rows").EnumerateArray().Single(r => r.GetProperty("productId").GetGuid() == id);
        Assert.Equal(total, line.GetProperty("views").GetInt32());
        Assert.Equal(rows, line.GetProperty("sessions").GetInt32());
    }

    [Fact]
    public async Task Missing_product_is_not_counted()
    {
        var client = await CustomerAsync("session-bbbbbbbbbbbbbbbb");
        var response = await client.GetAsync("/api/store/products/no-such-product");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
