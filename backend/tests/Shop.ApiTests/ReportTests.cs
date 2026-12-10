using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;

namespace Shop.ApiTests;

[Collection("api")]
public class ReportTests(ApiFactory factory)
{
    private static readonly string[] Types = ["sales", "delivery", "couriers", "promo", "abandoned-carts", "conversion"];

    private async Task<HttpClient> AdminAsync() => factory.As(await factory.AdminTokenAsync());

    private static JsonElement Metric(JsonElement report, string key) =>
        report.GetProperty("summary").EnumerateArray().First(m => m.GetProperty("key").GetString() == key).GetProperty("value");

    private static JsonElement Table(JsonElement report, string key) =>
        report.GetProperty("tables").EnumerateArray().First(t => t.GetProperty("key").GetString() == key);

    [Fact]
    public async Task Every_report_opens_and_exports_to_excel()
    {
        await Scenario.DeliverAsync(factory, await Scenario.ReadyOrderAsync(factory));
        var admin = await AdminAsync();
        foreach (var type in Types)
        {
            var report = await HttpAssert.Ok(admin.GetAsync($"/api/admin/reports/{type}"));
            Assert.Equal(type, report.GetProperty("type").GetString());
            Assert.Equal("TJS", report.GetProperty("currency").GetString());

            var file = await admin.GetAsync($"/api/admin/reports/{type}/export");
            Assert.True(file.IsSuccessStatusCode, $"{type}: {(int)file.StatusCode}");
            Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.Content.Headers.ContentType!.MediaType);
            var bytes = await file.Content.ReadAsByteArrayAsync();
            Assert.Equal((byte)'P', bytes[0]);
            Assert.Equal((byte)'K', bytes[1]);
        }

        var sales = await HttpAssert.Ok(admin.GetAsync("/api/admin/reports/sales"));
        Assert.True(Metric(sales, "units").GetInt32() >= 1);
        Assert.True(Metric(sales, "itemsRevenue").GetDecimal() > 0);
        var delivery = await HttpAssert.Ok(admin.GetAsync("/api/admin/reports/delivery"));
        Assert.True(Metric(delivery, "delivered").GetInt32() >= 1);
        await HttpAssert.Fails(admin.GetAsync("/api/admin/reports/sales?from=2026-05-02&to=2026-05-01"), HttpStatusCode.BadRequest, "bad_range");
    }

    [Fact]
    public async Task Money_and_export_need_their_own_permissions()
    {
        var (_, token) = await factory.NewUserAsync(UserType.Admin, Permissions.Reports.Sales);
        var client = factory.As(token);

        var sales = await HttpAssert.Ok(client.GetAsync("/api/admin/reports/sales"));
        Assert.DoesNotContain(sales.GetProperty("summary").EnumerateArray(), m => m.GetProperty("type").GetString() == "money");
        foreach (var table in sales.GetProperty("tables").EnumerateArray())
        {
            Assert.DoesNotContain(table.GetProperty("columns").EnumerateArray(), c => c.GetProperty("type").GetString() == "money");
            foreach (var row in table.GetProperty("rows").EnumerateArray()) Assert.False(row.TryGetProperty("revenue", out _));
        }

        await HttpAssert.Fails(client.GetAsync("/api/admin/reports/sales/export"), HttpStatusCode.Forbidden);
        await HttpAssert.Fails(client.GetAsync("/api/admin/reports/delivery"), HttpStatusCode.Forbidden);
        await HttpAssert.Fails(client.GetAsync("/api/superadmin/reports/finance"), HttpStatusCode.Forbidden);
        await HttpAssert.Fails(client.GetAsync("/api/superadmin/reports/finance/export"), HttpStatusCode.Forbidden);
        await HttpAssert.Fails(client.GetAsync("/api/admin/couriers/payouts"), HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Finance_report_and_courier_payouts()
    {
        var order = await Scenario.ReadyOrderAsync(factory);
        await Scenario.DeliverAsync(factory, order);
        var admin = await AdminAsync();

        var finance = await HttpAssert.Ok(admin.GetAsync("/api/superadmin/reports/finance"));
        Assert.True(Metric(finance, "revenue").GetDecimal() >= order.Total);
        Assert.True(Metric(finance, "courierPayouts").GetDecimal() >= 20);
        Assert.Equal(0, Metric(finance, "mismatches").GetInt32());
        Assert.NotEmpty(Table(finance, "methods").GetProperty("rows").EnumerateArray());
        Assert.True((await admin.GetAsync("/api/superadmin/reports/finance/export")).IsSuccessStatusCode);

        var payouts = await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers/payouts"));
        Assert.True(payouts.GetProperty("totalEarnings").GetDecimal() >= 20);
        Assert.True((await admin.GetAsync("/api/admin/couriers/payouts/export")).IsSuccessStatusCode);
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "couriers.payouts_export")));
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "reports.export" && a.EntityId == "finance")));
    }
}
