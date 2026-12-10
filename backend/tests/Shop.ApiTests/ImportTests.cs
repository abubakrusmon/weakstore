using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Domain.Access;

namespace Shop.ApiTests;

[Collection("api")]
public class ImportTests(ApiFactory factory)
{
    private const string Header = "sku;product_slug;product_name;category_slug;brand;variant_name;price;old_price;weight_grams;status";

    private static Task<HttpResponseMessage> Import(HttpClient client, string csv, bool apply) =>
        client.PostAsync($"/api/admin/products/import?apply={(apply ? "true" : "false")}",
            Files.Multipart(Encoding.UTF8.GetBytes(csv), "products.csv", "text/csv"));

    private async Task<HttpClient> RootAsync() => factory.As(await factory.AdminTokenAsync());

    private Task<string> CategorySlugAsync() => factory.WithDbAsync(db => db.Categories.OrderBy(c => c.Slug).Select(c => c.Slug).FirstAsync());

    private Task<decimal?> PriceAsync(string sku) =>
        factory.WithDbAsync(db => db.ProductVariants.AsNoTracking().Where(v => v.Sku == sku).Select(v => (decimal?)v.Price).FirstOrDefaultAsync());

    [Fact]
    public async Task Preview_changes_nothing_and_apply_creates_then_updates()
    {
        var root = await RootAsync();
        var csv = $"{Header}\nIMP-1;imp-lamp;Лампа;{await CategorySlugAsync()};ImpBrand;Белая;100;;300;Published\nIMP-2;imp-lamp;;;;Чёрная;120,50;;300;";

        var preview = await HttpAssert.Ok(Import(root, csv, apply: false));
        Assert.False(preview.GetProperty("applied").GetBoolean());
        Assert.Equal(0, preview.GetProperty("errors").GetArrayLength());
        Assert.Equal(1, preview.GetProperty("productsCreated").GetInt32());
        Assert.Equal(2, preview.GetProperty("variantsCreated").GetInt32());
        Assert.Null(await PriceAsync("IMP-1"));

        Assert.True((await HttpAssert.Ok(Import(root, csv, apply: true))).GetProperty("applied").GetBoolean());
        Assert.Equal(100m, await PriceAsync("IMP-1"));
        Assert.Equal(120.5m, await PriceAsync("IMP-2"));

        var update = await HttpAssert.Ok(Import(root, "sku;price\nIMP-1;90\nIMP-2;120.50", apply: true));
        Assert.Equal(1, update.GetProperty("variantsUpdated").GetInt32());
        Assert.Equal(1, update.GetProperty("unchanged").GetInt32());
        Assert.Equal(90m, await PriceAsync("IMP-1"));
        Assert.True(await factory.WithDbAsync(db => db.AuditLogs.AnyAsync(a => a.Action == "catalog.import")));
    }

    [Fact]
    public async Task One_bad_row_stops_the_whole_file()
    {
        var root = await RootAsync();
        var csv = $"{Header}\nBAD-1;bad-one;Товар;{await CategorySlugAsync()};;Один;50;;;\nBAD-2;bad-two;Товар;нет-такой;;Два;abc;;;";

        var result = await HttpAssert.Ok(Import(root, csv, apply: true));
        Assert.False(result.GetProperty("applied").GetBoolean());
        var errors = result.GetProperty("errors").EnumerateArray().ToList();
        Assert.All(errors, e => Assert.Equal(3, e.GetProperty("row").GetInt32()));
        Assert.Contains(errors, e => e.GetProperty("column").GetString() == "price");
        Assert.Contains(errors, e => e.GetProperty("column").GetString() == "category_slug");
        Assert.Null(await PriceAsync("BAD-1"));

        await HttpAssert.Fails(Import(root, "sku;colour\nX;red", apply: true), HttpStatusCode.BadRequest, "bad_columns");
        await HttpAssert.Fails(Import(root, "sku;price", apply: true), HttpStatusCode.BadRequest, "bad_file");
    }

    [Fact]
    public async Task Price_changes_need_the_price_permission()
    {
        var root = await RootAsync();
        await HttpAssert.Ok(Import(root, $"{Header}\nPRC-1;prc-item;Вещь;{await CategorySlugAsync()};;Один;10;;;", apply: true));

        var (_, token) = await factory.NewUserAsync(UserType.Admin, Permissions.Products.Import, Permissions.Products.Edit);
        var result = await HttpAssert.Ok(Import(factory.As(token), "sku;price\nPRC-1;1", apply: true));
        Assert.False(result.GetProperty("applied").GetBoolean());
        Assert.Equal("price", result.GetProperty("errors")[0].GetProperty("column").GetString());
        Assert.Equal(10m, await PriceAsync("PRC-1"));

        var (_, stranger) = await factory.NewUserAsync(UserType.Admin, Permissions.Products.View);
        await HttpAssert.Fails(Import(factory.As(stranger), "sku;price\nPRC-1;1", apply: true), HttpStatusCode.Forbidden);
        await HttpAssert.Fails(factory.As(stranger).GetAsync("/api/admin/products/export"), HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("xlsx")]
    public async Task Export_can_be_imported_back_without_changes(string format)
    {
        var root = await RootAsync();
        // Название, похожее на формулу, не должно исполниться в Excel и должно пережить обратную загрузку.
        await HttpAssert.Ok(Import(root, $"{Header}\nFRM-1;frm-item;'=1+1;{await CategorySlugAsync()};;Один;10;;;", apply: true));
        Assert.True(await factory.WithDbAsync(db => db.Products.AnyAsync(p => p.Name == "=1+1")));

        var file = await root.GetAsync($"/api/admin/products/export?format={format}");
        Assert.True(file.IsSuccessStatusCode);
        var bytes = await file.Content.ReadAsByteArrayAsync();
        if (format == "csv") Assert.Contains(";'=1+1;", Encoding.UTF8.GetString(bytes));

        var response = await root.PostAsync("/api/admin/products/import?apply=true", Files.Multipart(bytes, $"products.{format}"));
        var result = await HttpAssert.Ok(Task.FromResult(response));
        Assert.Equal(0, result.GetProperty("errors").GetArrayLength());
        Assert.Equal(0, result.GetProperty("variantsUpdated").GetInt32());
        Assert.Equal(0, result.GetProperty("variantsCreated").GetInt32());
        Assert.True(result.GetProperty("unchanged").GetInt32() >= 1);
    }
}
