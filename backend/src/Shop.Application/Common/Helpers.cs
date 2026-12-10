using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Shop.Domain.Access;

namespace Shop.Application.Common;

public static class PersonalData
{
    /// <summary>+7 9** ***-**-12</summary>
    public static string MaskPhone(string? phone)
    {
        if (string.IsNullOrEmpty(phone)) return string.Empty;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        if (digits.Length < 4) return "***";
        if (digits.StartsWith("992") && digits.Length == 12) return $"+992 *** *** {digits[^2..]}";
        return $"+{digits[0]} {digits[1]}** ***-**-{digits[^2..]}";
    }

    public static string MaskAddress(string? address)
    {
        if (string.IsNullOrEmpty(address)) return string.Empty;
        var comma = address.IndexOf(',');
        return comma > 0 ? address[..comma] + ", ***" : "***";
    }

    public static string MaskEmail(string? email)
    {
        if (string.IsNullOrEmpty(email)) return string.Empty;
        var at = email.IndexOf('@');
        return at <= 1 ? "***" : email[0] + "***" + email[at..];
    }
}

public class AuditLogger(IAppDbContext db, ICurrentUser currentUser) : IAuditLogger
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    public void Log(string action, string entity, string? entityId, object? before = null, object? after = null, Guid? userId = null)
    {
        db.AuditLogs.Add(AuditLog.Create(
            userId ?? currentUser.UserId,
            action,
            entity,
            entityId,
            before is null ? null : JsonSerializer.Serialize(before, Json),
            after is null ? null : JsonSerializer.Serialize(after, Json),
            currentUser.Ip));
    }
}

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var assembly = typeof(DependencyInjection).Assembly;
        var handlerInterface = typeof(IHandler<,>);

        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false }))
        {
            foreach (var i in type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == handlerInterface))
                services.AddScoped(i, type);
        }

        services.AddScoped<IAuditLogger, AuditLogger>();
        services.AddScoped<Features.Couriers.AutoAssigner>();
        services.AddScoped<Features.Basket.CartService>();
        services.AddScoped<Features.Orders.PaymentService>();
        services.AddScoped<Features.Orders.OrderStatusService>();
        services.AddScoped<Features.Orders.IDeliveryZoneChecker, Features.Orders.DistrictZoneChecker>();
        services.AddScoped<Features.Orders.UnpaidOrderCleaner>();
        services.AddScoped<Features.SuperAdmin.ApprovalService>();
        services.AddScoped<Features.Notifications.OutboxDispatcher>();
        services.AddScoped<Features.Notifications.NotificationJobs>();
        return services;
    }
}
