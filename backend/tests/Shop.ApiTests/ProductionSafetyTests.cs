using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Users;
using Shop.WebApi.Infrastructure;

namespace Shop.ApiTests;

[Collection("api")]
public class ProductionSafetyTests(ApiFactory factory)
{
    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    private const string GoodKey = "7f3c9a1e5b8d4c2f9e0a6b3d1c7f5e8a2b4d6f8a";

    [Fact]
    public void Default_secrets_stop_production_and_are_not_printed()
    {
        var bad = Config(("Jwt:Key", "dev-only-secret-key-change-me-0123456789abcdef"),
            ("ConnectionStrings:Default", "Host=db;Database=shop;Username=shop;Password=shop_dev_password"));
        Assert.Equal(2, ProductionGuard.Problems(bad).Count);
        var error = Assert.Throws<InvalidOperationException>(() => ProductionGuard.Check(bad));
        Assert.DoesNotContain("shop_dev_password", error.Message);

        Assert.Empty(ProductionGuard.Problems(Config(("Jwt:Key", GoodKey),
            ("ConnectionStrings:Default", "Host=db;Database=shop;Username=shop;Password=Zq8#mN2vLp5xWc7r"))));
    }

    [Fact]
    public async Task Temporary_password_of_super_admin_closes_the_panel_until_changed()
    {
        await using var strict = factory.WithWebHostBuilder(b => b.UseSetting("Auth:EnforcePasswordChange", "true"));
        string token;
        using (var scope = strict.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var user = User.Create(UserType.SuperAdmin, "Новый", $"new-{Guid.NewGuid():N}@weakstore.test", null,
                hasher.Hash("Temporary-Pass-1"), mustChangePassword: true);
            db.Users.Add(user);
            await db.SaveChangesAsync();
            token = scope.ServiceProvider.GetRequiredService<ITokenService>().CreateAccessToken(user, twoFactorVerified: true).Token;
        }
        var client = strict.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        await HttpAssert.Fails(client.GetAsync("/api/superadmin/settings"), HttpStatusCode.Forbidden, "password_change_required");
        await HttpAssert.Fails(client.GetAsync("/api/admin/orders"), HttpStatusCode.Forbidden, "password_change_required");
        await HttpAssert.Ok(client.PostAsJsonAsync("/api/auth/change-password", new { oldPassword = "Temporary-Pass-1", newPassword = "Brand-New-Pass-2" }));
    }
}
