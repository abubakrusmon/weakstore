using Microsoft.AspNetCore.Http;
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
            var connection = config.GetConnectionString("Default")
                ?? throw new InvalidOperationException("Не задана строка подключения ConnectionStrings:Default.");
            services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connection));
            services.AddSingleton<IDistributedLock>(new PostgresDistributedLock(connection));
        }
        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());

        services.Configure<JwtOptions>(config.GetSection(JwtOptions.Section));
        services.Configure<AuthOptions>(config.GetSection(AuthOptions.Section));
        services.AddHttpContextAccessor();
        services.AddMemoryCache();

        services.AddSingleton<IPasswordHasher, PasswordHasher>();
        services.AddSingleton<ITokenService, TokenService>();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddScoped<IPermissionService, PermissionService>();
        services.Configure<PaymentOptions>(config.GetSection(PaymentOptions.Section));
        // Payments:Provider — fake (разработка) или имя реального провайдера. Реального подключают отдельной реализацией IPaymentProvider.
        if (string.Equals(config[$"{PaymentOptions.Section}:Provider"], "fake", StringComparison.OrdinalIgnoreCase)) services.AddScoped<IPaymentProvider, FakePaymentProvider>();
        else services.AddScoped<IPaymentProvider, NotConfiguredPaymentProvider>();
        services.AddSingleton<ITotpService, TotpService>();
        services.AddDataProtection();
        services.Configure<Microsoft.AspNetCore.DataProtection.DataProtectionOptions>(o => o.ApplicationDiscriminator = "WeakStore");
        services.AddSingleton<ISecretProtector, SecretProtector>();

        // SMS и почта: в разработке пишем в лог ("log"), иначе нужен реальный провайдер.
        if (string.Equals(config["Sms:Provider"], "log", StringComparison.OrdinalIgnoreCase)) services.AddSingleton<ISmsSender, LoggingSmsSender>();
        else services.AddSingleton<ISmsSender, NotConfiguredSmsSender>();
        if (string.Equals(config["Email:Provider"], "log", StringComparison.OrdinalIgnoreCase)) services.AddSingleton<IEmailSender, LoggingEmailSender>();
        else if (string.Equals(config["Email:Provider"], "smtp", StringComparison.OrdinalIgnoreCase))
        {
            services.Configure<SmtpOptions>(config.GetSection(SmtpOptions.Section));
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else services.AddSingleton<IEmailSender, NotConfiguredEmailSender>();

        // Push: пока только заглушка, пишет в лог. Реальный провайдер подключается здесь.
        services.AddSingleton<IPushSender, LoggingPushSender>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        // Подменные номера: пока заглушка, реальный провайдер телефонии подключается здесь.
        services.AddSingleton<IPhoneMasking, StubPhoneMasking>();
        services.AddSingleton<ISpreadsheet, ClosedXmlSpreadsheet>();

        services.AddScoped<DbSeeder>();
        services.AddHostedService<UnpaidOrdersCleanupService>();
        services.AddHostedService<NotificationsService>();
        services.AddHostedService<AutoAssignService>();
        return services;
    }
}
