using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Infrastructure.Persistence;
using Shop.Infrastructure.Services;

namespace Shop.ApiTests;

[Collection("api")]
public class PasswordChangeTests(ApiFactory factory) : IAsyncDisposable
{
    // Свой экземпляр: здесь много входов, и общий стенд упёрся бы в лимит запросов на вход.
    private readonly WebApplicationFactory<Program> app =
        factory.WithWebHostBuilder(b => b.UseSetting("RateLimits:AuthPerMinute", "1000"));

    public ValueTask DisposeAsync() => app.DisposeAsync();

    private async Task<HttpClient> RootAsync()
    {
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", await factory.AdminTokenAsync());
        return client;
    }

    private async Task<(Guid Id, string Email, string Password)> NewAdminAsync()
    {
        var root = await RootAsync();
        var email = $"temp-{Guid.NewGuid():N}@weakstore.test";
        var created = await HttpAssert.Ok(root.PostAsJsonAsync("/api/superadmin/admins", new
        {
            name = "Новый админ", email, isSuperAdmin = false,
            overrides = new[] { new { permission = "orders.view", effect = "Allow" } }
        }));
        return (created.GetProperty("admin").GetProperty("id").GetGuid(), email, created.GetProperty("temporaryPassword").GetString()!);
    }

    /// <summary>Отдельный клиент со своей cookie сессии.</summary>
    private async Task<(HttpClient Client, JsonElement Auth)> LoginAsync(string login, string password)
    {
        var client = app.CreateClient();
        var auth = await HttpAssert.Ok(client.PostAsJsonAsync("/api/auth/login", new { login, password }));
        client.DefaultRequestHeaders.Authorization = new("Bearer", auth.GetProperty("accessToken").GetString());
        return (client, auth);
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string current, string next) =>
        client.PostAsJsonAsync("/api/auth/change-password", new { currentPassword = current, newPassword = next });

    [Fact]
    public async Task Temporary_password_blocks_staff_until_changed_and_other_sessions_end()
    {
        var (_, email, password) = await NewAdminAsync();
        var (client, auth) = await LoginAsync(email, password);
        var (other, _) = await LoginAsync(email, password);
        Assert.True(auth.GetProperty("mustChangePassword").GetBoolean());
        Assert.True(auth.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        foreach (var url in new[] { "/api/me", "/api/auth/me" })
            Assert.True((await HttpAssert.Ok(client.GetAsync(url))).GetProperty("mustChangePassword").GetBoolean());
        foreach (var url in new[] { "/api/admin/orders", "/api/staff/notifications", "/api/store/categories", "/api/me/push-subscriptions/key" })
            await HttpAssert.Fails(client.GetAsync(url), HttpStatusCode.Forbidden, "password_change_required");
        await HttpAssert.Fails(client.PostAsync("/hubs/orders/negotiate?negotiateVersion=1", null), HttpStatusCode.Forbidden, "password_change_required");

        await HttpAssert.Fails(ChangeAsync(client, "not-the-password", "Brand-New-Pass-2"), HttpStatusCode.BadRequest, "bad_old_password");
        Assert.Equal(HttpStatusCode.BadRequest, (await ChangeAsync(client, password, "short")).StatusCode);
        await HttpAssert.Fails(ChangeAsync(client, password, password), HttpStatusCode.BadRequest, "password_unchanged");
        await HttpAssert.Ok(ChangeAsync(client, password, "Brand-New-Pass-2"));

        // Тот же токен сразу работает: признак читается из базы.
        await HttpAssert.Ok(client.GetAsync("/api/admin/orders"));
        Assert.False((await HttpAssert.Ok(client.GetAsync("/api/me"))).GetProperty("mustChangePassword").GetBoolean());
        await HttpAssert.Ok(client.PostAsync("/api/auth/refresh", null));
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.PostAsync("/api/auth/refresh", null)).StatusCode);
    }

    [Fact]
    public async Task Logout_works_and_reset_makes_the_password_temporary_again()
    {
        var (id, email, password) = await NewAdminAsync();
        var (client, _) = await LoginAsync(email, password);
        await HttpAssert.Ok(ChangeAsync(client, password, "Brand-New-Pass-2"));
        await HttpAssert.Ok(client.GetAsync("/api/admin/orders"));

        var root = await RootAsync();
        var reset = await HttpAssert.Ok(root.PostAsJsonAsync($"/api/superadmin/admins/{id}/reset-password", new { }));
        // Прежний токен блокируется сразу после сброса.
        await HttpAssert.Fails(client.GetAsync("/api/admin/orders"), HttpStatusCode.Forbidden, "password_change_required");

        var (again, auth) = await LoginAsync(email, reset.GetProperty("temporaryPassword").GetString()!);
        Assert.True(auth.GetProperty("mustChangePassword").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await again.PostAsync("/api/auth/logout", null)).StatusCode);
    }

    [Theory]
    [InlineData("ChangeMe-Dev-12345", true)]
    [InlineData("Own-Strong-Password-7", false)]
    public async Task Seeded_super_admin_with_default_password_must_change_it(string password, bool mustChange)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:SuperAdmin:Email"] = "root@seed.test", ["Seed:SuperAdmin:Password"] = password
        }).Build();

        await new DbSeeder(db, new PasswordHasher(), config, NullLogger<DbSeeder>.Instance).SeedAsync();

        Assert.Equal(mustChange, (await db.Users.SingleAsync()).MustChangePassword);
    }
}
