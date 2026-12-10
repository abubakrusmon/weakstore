using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Delivery;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Shop.IntegrationTests")]

namespace Shop.ApiTests;

/// <summary>
/// Поднимает настоящий API в памяти (EF InMemory, письма и SMS в лог). Среда «Testing» не читает appsettings.Local.json,
/// поэтому тесты не трогают ни реальную базу, ни почту. Секреты ниже — только для тестов.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string SuperAdminEmail = "root@weakstore.test";
    public const string SuperAdminPassword = "Test-Root-Password-1";
    public const string CourierEmail = "courier@weakstore.test";
    public const string CourierPassword = "Courier-Pass-123";
    public const string WebhookSecret = "test-webhook-secret";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private string? _customer;
    private string? _admin;
    private string? _courier;
    private int _counter;

    static ApiFactory()
    {
        // Переменные окружения сильнее любых json-файлов, поэтому настройки тестов гарантированно применяются.
        var settings = new Dictionary<string, string>
        {
            ["Jwt__Key"] = "api-tests-secret-key-0123456789-abcdefghijklmnop",
            ["Database__Provider"] = "InMemory",
            ["Database__AutoMigrate"] = "true",
            ["Auth__RequireTwoFactorForStaff"] = "false",
            ["Sms__Provider"] = "log",
            ["Email__Provider"] = "log",
            ["Payments__Provider"] = "fake",
            ["Payments__WebhookSecret"] = WebhookSecret,
            ["Payments__Gateway__WebhookSecret"] = WebhookSecret,
            ["Payments__HighValueThreshold"] = "1000000000",
            ["Seed__DemoData"] = "true",
            ["Storage__ProductImagesPath"] = Path.Combine(Path.GetTempPath(), "weakstore-api-tests", Guid.NewGuid().ToString("N")),
            ["Storage__DeliveryPhotosPath"] = Path.Combine(Path.GetTempPath(), "weakstore-api-tests", Guid.NewGuid().ToString("N")),
            ["Seed__SuperAdmin__Email"] = SuperAdminEmail,
            ["Seed__SuperAdmin__Password"] = SuperAdminPassword,
        };
        foreach (var (key, value) in settings) Environment.SetEnvironmentVariable(key, value);
    }

    // Если задана переменная WEAKSTORE_TEST_PG (подключение с правом создавать базы), тесты идут на настоящем PostgreSQL:
    // у каждой фабрики своя новая база со всеми миграциями, после тестов она удаляется.
    private readonly string? _database;

    public ApiFactory()
    {
        var server = Environment.GetEnvironmentVariable(PostgresVariable);
        if (string.IsNullOrWhiteSpace(server)) return;
        _database = "weakstore_test_" + Guid.NewGuid().ToString("N");
        Execute(server, $"CREATE DATABASE {_database}");
        Environment.SetEnvironmentVariable("Database__Provider", "Postgres");
        Environment.SetEnvironmentVariable("ConnectionStrings__Default",
            new NpgsqlConnectionStringBuilder(server) { Database = _database, IncludeErrorDetail = true }.ConnectionString);
    }

    public const string PostgresVariable = "WEAKSTORE_TEST_PG";

    private static void Execute(string server, string sql)
    {
        using var connection = new NpgsqlConnection(server);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        command.ExecuteNonQuery();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing || _database is null) return;
        NpgsqlConnection.ClearAllPools();
        Execute(Environment.GetEnvironmentVariable(PostgresVariable)!, $"DROP DATABASE IF EXISTS {_database} WITH (FORCE)");
    }

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder) => Microsoft.AspNetCore.Hosting.HostingAbstractionsWebHostBuilderExtensions.UseEnvironment(builder, "Testing");

    public HttpClient Anonymous() => CreateClient();

    public HttpClient As(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public async Task<string> CustomerTokenAsync() => _customer ??= await RegisterCustomerAsync();
    public async Task<string> AdminTokenAsync() => _admin ??= await LoginAsync(SuperAdminEmail, SuperAdminPassword);

    public async Task<string> CourierTokenAsync()
    {
        if (_courier is not null) return _courier;
        using (var scope = Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher>();
            var user = User.Create(UserType.Courier, "Курьер", CourierEmail, null, hasher.Hash(CourierPassword));
            db.Users.Add(user);
            db.Couriers.Add(new Courier { Id = user.Id, Transport = TransportType.Bicycle });
            await db.SaveChangesAsync();
        }
        return _courier = await LoginAsync(CourierEmail, CourierPassword);
    }

    /// <summary>Пользователь прямо в базе и токен для него: тесты не упираются в лимит запросов на вход.</summary>
    public async Task<(Guid Id, string Token)> NewUserAsync(UserType type, params string[] permissions)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var number = Interlocked.Increment(ref _counter);
        var user = User.Create(type, $"Тест {number}", $"u{number}@weakstore.test", $"+99291{number:0000000}", "-");
        db.Users.Add(user);
        foreach (var code in permissions)
            user.PermissionOverrides.Add(new UserPermissionOverride { UserId = user.Id, PermissionCode = code, Effect = PermissionEffect.Allow });
        if (type == UserType.Courier) db.Couriers.Add(new Courier { Id = user.Id, Transport = TransportType.Bicycle });
        await db.SaveChangesAsync();
        return (user.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().CreateAccessToken(user).Token);
    }

    public async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<string> RegisterCustomerAsync()
    {
        var response = await Anonymous().PostAsJsonAsync("/api/auth/register",
            new { name = "Покупатель", email = "buyer@weakstore.test", phone = "+992900123456", password = "Buyer-Pass-123" });
        return await ReadTokenAsync(response);
    }

    private async Task<string> LoginAsync(string login, string password)
    {
        var response = await Anonymous().PostAsJsonAsync("/api/auth/login", new { login, password });
        return await ReadTokenAsync(response);
    }

    private static async Task<string> ReadTokenAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {body}");
        return JsonDocument.Parse(body).RootElement.GetProperty("accessToken").GetString()!;
    }

    public static async Task<JsonElement> JsonOf(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.Clone();
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ApiFactory>;
