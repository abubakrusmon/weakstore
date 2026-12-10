using Microsoft.AspNetCore.Mvc;
using Shop.Application.Common;
using Shop.Domain.Access;

namespace Shop.WebApi.Infrastructure;

/// <summary>
/// В режиме обслуживания покупателям и гостям отвечаем 503 с кодом maintenance. Сотрудники и курьеры работают как обычно;
/// вход, вебхуки оплаты, проверки здоровья и картинки не закрываются.
/// </summary>
public sealed class MaintenanceMiddleware(RequestDelegate next)
{
    private static readonly string[] Closed = ["/api/store", "/api/account", "/api/avatar", "/api/me", "/api/auth/register", "/hubs"];

    public async Task InvokeAsync(HttpContext context, IMaintenanceMode maintenance)
    {
        if (!IsClosedPath(context.Request.Path) || IsStaffOrCourier(context))
        {
            await next(context);
            return;
        }

        var status = await maintenance.GetAsync(context.RequestAborted);
        if (!status.Enabled)
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        context.Response.Headers.RetryAfter = "300";
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status503ServiceUnavailable,
            Title = "maintenance",
            Detail = status.Message,
            Extensions = { ["code"] = "maintenance" }
        });
    }

    private static bool IsClosedPath(PathString path) => Closed.Any(p => path.StartsWithSegments(p));

    // Тип берётся из подписанного токена; права по-прежнему проверяет авторизация дальше по конвейеру.
    private static bool IsStaffOrCourier(HttpContext context) =>
        context.User.FindFirst("type")?.Value is { } type
        && (type == nameof(UserType.Admin) || type == nameof(UserType.SuperAdmin) || type == nameof(UserType.Courier));
}
