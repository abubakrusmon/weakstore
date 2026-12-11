using Shop.Application.Features.Notifications;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Infrastructure.Persistence;
using Shop.Infrastructure.Services;

namespace Shop.Infrastructure;

public static class DependencyInjection
{
    // Один клиент на процесс; соединения обновляются, чтобы замечать смену адресов в DNS.
    private static readonly HttpClient GatewayHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(15)
    };

    private static readonly HttpClient RoutingHttp = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false });

    private static void AddRouting(IServiceCollection services, IConfiguration config)
    {
        var options = config.GetSection(RoutingOptions.Section).Get<RoutingOptions>() ?? new RoutingOptions();
        if (string.Equals(options.Provider, "straight", StringComparison.OrdinalIgnoreCase) || options.Provider.Length == 0)
        {
            services.AddSingleton<IRouteProvider, StraightLineRouteProvider>();
            return;
        }
        if (!string.Equals(options.Provider, "osrm", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Routing:Provider — straight или osrm.");
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Для Routing:Provider = osrm задайте Routing:BaseUrl.");

        services.AddSingleton(options);
        services.AddSingleton<RoutingCircuit>();
        services.AddSingleton<IRouteProvider>(sp => new OsrmRouteProvider(RoutingHttp, options,
            sp.GetRequiredService<IMemoryCache>(), sp.GetRequiredService<RoutingCircuit>(), sp.GetRequiredService<ILogger<OsrmRouteProvider>>()));
    }

    private static void RequireUrl(HttpCall call, string section)
    {
        if (!HttpTemplate.IsAllowedUrl(call.Url))
            throw new InvalidOperationException($"{section}:Provider = http: задайте {section}:Http:Url (HTTPS).");
    }

    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration config)
    {
        // Database:Provider = InMemory — режим разработки без PostgreSQL: данные живут, пока запущен API.
        if (string.Equals(config["Database:Provider"], "InMemory", StringComparison.OrdinalIgnoreCase))
        {
            services.AddDbContext<AppDbContext>(o => o.UseInMemoryDatabase("weakstore-dev"));
            services.AddSingleton<IDistributedLock, InProcessLock>();
        }
        else
        {
            // Пароля по умолчанию нет: строка берётся из переменной окружения или appsettings.Local.json.
            var connection = config.GetConnectionString("Default") is { Length: > 0 } configured ? configured
                : throw new InvalidOperationException("Не задана строка подключения: переменная ConnectionStrings__Default или appsettings.Local.json.");
            services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
            services.AddSingleton<IDistributedLock>(new PostgresDistributedLock(connection));
        }
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.Configure<JwtOptions>(config.GetSection(JwtOptions.Section));
        services.Configure<AuthOptions>(config.GetSection(AuthOptions.Section));
        services.AddHttpContextAccessor();
        services.AddMemoryCache();

        AddRouting(services, config);
        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.AddScoped<IMaintenanceMode, MaintenanceMode>();
        services.Configure<PaymentOptions>(config.GetSection(PaymentOptions.Section));
        // Payments:Provider — fake (разработка) или имя реального провайдера. Реального подключают отдельной реализацией IPaymentProvider.
        var gateway = config.GetSection(GatewayOptions.Section).Get<GatewayOptions>() ?? new GatewayOptions();
        services.AddSingleton(gateway);
        var providerName = config[$"{PaymentOptions.Section}:Provider"];
        if (string.Equals(providerName, "fake", StringComparison.OrdinalIgnoreCase)) services.AddScoped<IPaymentProvider, FakePaymentProvider>();
        else if (string.Equals(providerName, "gateway", StringComparison.OrdinalIgnoreCase) && gateway.IsConfigured)
            services.AddScoped<IPaymentProvider>(sp => new GatewayPaymentProvider(GatewayHttp, gateway,
                sp.GetRequiredService<ILogger<GatewayPaymentProvider>>()));
        else if (string.Equals(providerName, "http", StringComparison.OrdinalIgnoreCase))
        {
            var options = config.GetSection(HttpPaymentOptions.Section).Get<HttpPaymentOptions>() ?? new HttpPaymentOptions();
            if (!options.IsConfigured)
                throw new InvalidOperationException("Payments:Provider = http: задайте Payments:Http:Create, Capture, Void и Refund (Url с HTTPS).");
            services.AddScoped<IPaymentProvider>(sp => new HttpPaymentProvider(GatewayHttp, options,
                sp.GetRequiredService<ILogger<HttpPaymentProvider>>()));
        }
        else services.AddScoped<IPaymentProvider, NotConfiguredPaymentProvider>();
        services.AddSingleton<ITotpService, TotpService>();
        var dataProtection = services.AddDataProtection();
        // Ключами шифруются секреты 2FA: в контейнере и при нескольких экземплярах они должны лежать в общей постоянной папке.
        if (config["DataProtection:KeysPath"] is { Length: > 0 } keys) Microsoft.AspNetCore.DataProtection.DataProtectionBuilderExtensions.PersistKeysToFileSystem(dataProtection, new DirectoryInfo(keys));
        services.Configure<Microsoft.AspNetCore.DataProtection.DataProtectionOptions>(o => o.ApplicationDiscriminator = "WeakStore");
        services.AddSingleton<ISecretProtector, SecretProtector>();

        // SMS и почта: в разработке пишем в лог ("log"), иначе нужен реальный провайдер.
        if (string.Equals(config["Sms:Provider"], "log", StringComparison.OrdinalIgnoreCase)) services.AddSingleton<ISmsSender, LoggingSmsSender>();
        else if (string.Equals(config["Sms:Provider"], "http", StringComparison.OrdinalIgnoreCase))
        {
            var options = config.GetSection(HttpSmsOptions.Section).Get<HttpSmsOptions>() ?? new HttpSmsOptions();
            RequireUrl(options, "Sms");
            services.AddSingleton<ISmsSender>(new HttpSmsSender(GatewayHttp, options));
        }
        else services.AddSingleton<ISmsSender, NotConfiguredSmsSender>();
        if (string.Equals(config["Email:Provider"], "log", StringComparison.OrdinalIgnoreCase)) services.AddSingleton<IEmailSender, LoggingEmailSender>();
        else if (string.Equals(config["Email:Provider"], "smtp", StringComparison.OrdinalIgnoreCase))
        {
            services.Configure<SmtpOptions>(config.GetSection(SmtpOptions.Section));
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else services.AddSingleton<IEmailSender, NotConfiguredEmailSender>();

        // Push: пока только заглушка, пишет в лог. Реальный провайдер подключается здесь.
        // Без ключей VAPID push только пишется в лог.
        var vapid = config.GetSection(VapidOptions.Section).Get<VapidOptions>() ?? new VapidOptions();
        services.AddSingleton(vapid);
        services.AddSingleton<IWebPushKeys, WebPushKeys>();
        if (vapid.IsConfigured)
            services.AddSingleton<IPushSender>(sp => new WebPushSender(new HttpClient { Timeout = TimeSpan.FromSeconds(10) },
                vapid, sp.GetRequiredService<IServiceScopeFactory>(), sp.GetRequiredService<ILogger<WebPushSender>>()));
        else services.AddSingleton<IPushSender, LoggingPushSender>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        // Подменные номера: заглушка или HTTP API телефонии (PhoneMasking:Provider = http).
        if (string.Equals(config["PhoneMasking:Provider"], "http", StringComparison.OrdinalIgnoreCase))
        {
            var options = config.GetSection(HttpPhoneOptions.Section).Get<HttpPhoneOptions>() ?? new HttpPhoneOptions();
            RequireUrl(options, "PhoneMasking");
            services.AddSingleton<IPhoneMasking>(sp => new HttpPhoneMasking(GatewayHttp, options,
                sp.GetRequiredService<ILogger<HttpPhoneMasking>>()));
        }
        else services.AddSingleton<IPhoneMasking, StubPhoneMasking>();
        services.AddSingleton<ISpreadsheet, ClosedXmlSpreadsheet>();

        services.AddScoped<DbSeeder>();
        services.AddHostedService<UnpaidOrdersCleanupService>();
        services.AddHostedService<NotificationsService>();
        services.AddHostedService<AutoAssignService>();
        return services;
    }
}
