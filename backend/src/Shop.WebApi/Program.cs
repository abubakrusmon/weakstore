using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Scalar.AspNetCore;
using StackExchange.Redis;
using Shop.Application.Common;
using Shop.Infrastructure;
using Shop.Infrastructure.Persistence;
using Shop.Infrastructure.Services;
using Shop.WebApi.Endpoints;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Realtime;
using Shop.WebApi.Security;

// Одноразовая команда: напечатать новую пару ключей Web Push и выйти.
if (args.Contains("--generate-vapid"))
{
    var (publicKey, privateKey) = VapidKeyGenerator.Create();
    Console.WriteLine($"Push__Vapid__PublicKey={publicKey}");
    Console.WriteLine($"Push__Vapid__PrivateKey={privateKey}");
    return;
}

var builder = WebApplication.CreateBuilder(args);

// ---------- Сервисы ----------
builder.Services.AddApplication();
// Локальные секреты (пароль почты и т.п.): файл не попадает в git.
// В среде Testing (автотесты API) локальный файл не читается, чтобы тесты не трогали реальные базу и почту.
if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true);
    // Переменные окружения и аргументы запуска остаются сильнее локального файла.
    builder.Configuration.AddEnvironmentVariables();
    builder.Configuration.AddCommandLine(args);
}
// В продакшене логи пишутся по одной JSON-записи в строке, чтобы их разбирал сборщик логов.
if (!builder.Environment.IsDevelopment() && !builder.Environment.IsEnvironment("Testing"))
{
    builder.Logging.ClearProviders();
    builder.Logging.AddJsonConsole(o =>
    {
        o.UseUtcTimestamp = true;
        o.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        o.IncludeScopes = true;
    });
}
if (builder.Environment.IsProduction()) ProductionGuard.Check(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);

var jwt = builder.Configuration.GetSection(JwtOptions.Section).Get<JwtOptions>() ?? new JwtOptions();
if (string.IsNullOrWhiteSpace(jwt.Key) || jwt.Key.Length < 32)
    throw new InvalidOperationException("Задайте секрет подписи токенов: Jwt:Key (не короче 32 символов), например через переменную окружения Jwt__Key.");

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false; // оставляем claim «sub» как есть
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
        // Без токена (или с просроченным) отвечаем 401 в общем формате ошибок, код auth_required.
        o.Events = new JwtBearerEvents
        {
            // Браузерный WebSocket не умеет слать заголовки: для хабов SignalR токен приходит в строке запроса.
            OnMessageReceived = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/hubs") && ctx.Request.Query["access_token"] is { Count: > 0 } token)
                    ctx.Token = token;
                return Task.CompletedTask;
            },
            OnChallenge = async ctx =>
            {
                ctx.HandleResponse();
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                await ctx.Response.WriteAsJsonAsync(new Microsoft.AspNetCore.Mvc.ProblemDetails
                {
                    Status = StatusCodes.Status401Unauthorized,
                    Title = "auth_required",
                    Detail = "Каталог доступен только после входа или регистрации.",
                    Extensions = { ["code"] = "auth_required" }
                });
            }
        };
    });
builder.Services.AddShopAuthorization();

var signalR = builder.Services.AddSignalR(o => o.AddFilter<ConnectionTrackingFilter>())
    .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
// Несколько экземпляров API: задайте Redis:ConnectionString, и события SignalR будут доходить до клиентов любого из них.
if (builder.Configuration["Redis:ConnectionString"] is { Length: > 0 } redisConnection)
{
    var redisOptions = ConfigurationOptions.Parse(redisConnection);
    redisOptions.AbortOnConnectFail = false;
    builder.Services.AddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(redisOptions));
    signalR.AddStackExchangeRedis(o =>
    {
        o.Configuration = redisOptions.Clone();
        o.Configuration.ChannelPrefix = RedisChannel.Literal("weakstore");
    });
}
builder.Services.AddSingleton<ConnectionTrackingFilter>();
builder.Services.AddSingleton<ConnectionRegistry>();
builder.Services.AddSingleton<SessionRevoker>();
builder.Services.AddSingleton<ISessionRevoker>(sp => sp.GetRequiredService<SessionRevoker>());
builder.Services.AddHostedService<SessionWatchService>();
builder.Services.AddSingleton<IRealtimePublisher, SignalRPublisher>();

builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
{
    var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
    if (origins.Length > 0) p.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod().AllowCredentials().WithExposedHeaders("X-Guest-Token", RequestLoggingMiddleware.Header);
}));

builder.Services.AddShopRateLimits(builder.Configuration);

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    // Без этого заголовкам обратного прокси верят только с localhost: адреса клиентов за прокси не определятся.
    foreach (var network in builder.Configuration.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
        o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
});
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database", tags: ["ready"])
    .AddCheck<MigrationsHealthCheck>("migrations", tags: ["ready"]);

Shop.Application.Common.StoreTime.Configure(builder.Configuration.GetValue("Store:UtcOffsetHours", 5.0));

var app = builder.Build();

// ---------- Конвейер запросов ----------
app.UseForwardedHeaders();
app.UseMiddleware<RequestLoggingMiddleware>();
app.UseExceptionHandler();
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.UseHttpsRedirection();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<MaintenanceMiddleware>();
app.UseMiddleware<PasswordChangeMiddleware>();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference(); // документация API: /scalar/v1
}

// /health/live (и /health) — процесс жив; /health/ready — ещё и база отвечает и все миграции применены.
foreach (var path in new[] { "/health", "/health/live" })
    app.MapHealthChecks(path, new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions { Predicate = c => c.Tags.Contains("ready") }).AllowAnonymous();
// Чтобы клиент мог показать экран «идут работы» ещё до первого запроса к магазину.
app.MapGet("/api/system/status", async (IMaintenanceMode maintenance, CancellationToken ct) =>
{
    var status = await maintenance.GetAsync(ct);
    return Results.Ok(new { maintenance = status.Enabled, message = status.Enabled ? status.Message : null });
}).AllowAnonymous().WithTags("System");
app.MapAuth();
app.MapAvatar();
app.MapStore();
app.MapCourier();
app.MapAdmin();
app.MapSuperAdmin();
app.MapPayments(app.Environment);
app.MapStoreExtra();
app.MapDeliveryPlus();
app.MapContent();
app.MapReports();
app.MapAdminExtra();
app.MapHub<OrdersHub>("/hubs/orders").RequireAuthorization(Policies.Authenticated);
app.MapHub<TrackingHub>("/hubs/tracking").RequireAuthorization(Policies.Authenticated);
app.MapHub<NotificationsHub>("/hubs/notifications").RequireAuthorization(Policies.Authenticated);

// ---------- Инициализация базы ----------
await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (app.Configuration.GetValue<bool>("Database:AutoMigrate")) await DbInitializer.ApplyAsync(db);
    await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
}

app.Run();

public partial class Program;
