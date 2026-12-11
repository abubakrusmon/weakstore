using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Shop.WebApi.Infrastructure;

/// <summary>
/// Лимиты запросов в минуту с одного IP. Это защита от перебора и рассылок; кроме неё в обработчиках есть паузы
/// и счётчики на конкретный номер телефона, почту и аккаунт.
/// </summary>
public static class RateLimits
{
    /// <summary>Вход, регистрация, проверка кодов.</summary>
    public const string Auth = "auth";
    /// <summary>Всё, что отправляет код или письмо: каждый запрос может стоить денег.</summary>
    public const string Otp = "otp";
    /// <summary>Обновление токена: частое при нескольких вкладках и не должно съедать попытки входа.</summary>
    public const string Refresh = "refresh";

    public static IServiceCollection AddShopRateLimits(this IServiceCollection services, IConfiguration config) =>
        services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = async (context, ct) =>
            {
                var response = context.HttpContext.Response;
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var after))
                    response.Headers.RetryAfter = ((int)Math.Ceiling(after.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                await response.WriteAsJsonAsync(new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "too_many_requests",
                    Detail = "Слишком много запросов. Повторите через минуту.",
                    Extensions = { ["code"] = "too_many_requests" }
                }, ct);
            };
            AddPerIp(o, Auth, config.GetValue("RateLimits:AuthPerMinute", 10));
            AddPerIp(o, Otp, config.GetValue("RateLimits:OtpPerMinute", 5));
            AddPerIp(o, Refresh, config.GetValue("RateLimits:RefreshPerMinute", 30));
        });

    private static void AddPerIp(RateLimiterOptions options, string policy, int perMinute) =>
        options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(1, perMinute), Window = TimeSpan.FromMinutes(1) }));
}
