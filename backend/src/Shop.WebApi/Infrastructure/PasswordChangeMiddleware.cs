using System.IdentityModel.Tokens.Jwt;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Shop.Application.Common;
using Shop.Domain.Access;

namespace Shop.WebApi.Infrastructure;

/// <summary>
/// Пока у сотрудника (админ или супер-админ) временный пароль, ему доступны только вход, смена пароля, выход и /me.
/// Признак берётся из базы (через кэш прав), поэтому сброс и смена пароля действуют сразу, без нового токена.
/// </summary>
public sealed class PasswordChangeMiddleware(RequestDelegate next, IOptions<AuthOptions> options)
{
    public async Task InvokeAsync(HttpContext context, IPermissionService permissions)
    {
        if (options.Value.EnforcePasswordChange && IsClosed(context.Request.Path)
            && Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id)
            && await permissions.GetAsync(id, context.RequestAborted) is { MustChangePassword: true, Type: UserType.Admin or UserType.SuperAdmin })
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "password_change_required",
                Detail = "Сначала смените временный пароль.",
                Extensions = { ["code"] = "password_change_required" }
            });
            return;
        }
        await next(context);
    }

    // /api/auth — вход, обновление токена, 2FA, смена пароля, выход и /me: без них сменить пароль было бы нельзя.
    private static bool IsClosed(PathString path) =>
        (path.StartsWithSegments("/api") || path.StartsWithSegments("/hubs"))
        && !path.StartsWithSegments("/api/auth")
        && !path.StartsWithSegments("/api/system")
        && !path.Equals("/api/me", StringComparison.OrdinalIgnoreCase)
        && !path.Equals("/api/push/public-key", StringComparison.OrdinalIgnoreCase);
}
