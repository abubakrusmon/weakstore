using Microsoft.AspNetCore.Mvc;
using Shop.Application.Common;
using Shop.Application.Features.Auth;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>
/// Вход и аккаунт. Refresh-токен для браузера хранится в httpOnly-cookie «wk_refresh» (недоступна JavaScript),
/// в теле ответа его нет. Мобильное приложение передаёт заголовок X-Client: native и получает токен в теле.
/// </summary>
public static class AuthEndpoints
{
    public const string RefreshCookie = "wk_refresh";
    private const string ClientHeader = "X-Client";

    public sealed record RefreshBody(string? RefreshToken);
    public sealed record TwoFactorBody(string ChallengeToken, string Code);
    public sealed record CodeBody(string Code);
    public sealed record PhoneBody(string Phone);
    public sealed record OtpVerifyBody(string Phone, string Code, string? GuestToken);
    public sealed record ForgotBody(string Email);
    public sealed record ResetBody(string Email, string Code, string NewPassword);
    public sealed record VerifyCodeBody(string Email, string Code);
    public sealed record ProfileBody(string Name, string? Email);
    public sealed record DeleteAccountBody(string? Password);

    public static void MapAuth(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/auth").WithTags("Auth");

        g.MapPost("/register", async (RegisterCommand c, IHandler<RegisterCommand, AuthResponse> h, ITokenService t, HttpContext ctx, CancellationToken ct) =>
                Respond(await h.Handle(c, ct), ctx, t))
            .AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/login", async (LoginCommand c, IHandler<LoginCommand, AuthResponse> h, ITokenService t, HttpContext ctx, CancellationToken ct) =>
                Respond(await h.Handle(c, ct), ctx, t))
            .AllowAnonymous().RequireRateLimiting("auth");

        // Вход по SMS-коду.
        g.MapPost("/otp/send", (PhoneBody b, IHandler<SendOtpCommand, OtpSentDto> h, CancellationToken ct) => h.Run(new SendOtpCommand(b.Phone), ct))
            .AllowAnonymous().RequireRateLimiting(RateLimits.Otp);
        g.MapPost("/otp/verify", async (OtpVerifyBody b, IHandler<VerifyOtpCommand, AuthResponse> h, ITokenService t, HttpContext ctx, CancellationToken ct) =>
                Respond(await h.Handle(new VerifyOtpCommand(b.Phone, b.Code, b.GuestToken), ct), ctx, t))
            .AllowAnonymous().RequireRateLimiting("auth");

        // Подтверждение email 6-значным кодом.
        g.MapPost("/email/send-code", (IHandler<SendEmailCodeCommand, EmailCodeSentDto> h, CancellationToken ct) => h.Run(new SendEmailCodeCommand(), ct))
            .RequireAuthorization().RequireRateLimiting(RateLimits.Otp);
        g.MapPost("/email/confirm", (CodeBody b, IHandler<ConfirmEmailCommand, UserDto> h, CancellationToken ct) => h.Run(new ConfirmEmailCommand(b.Code), ct))
            .RequireAuthorization().RequireRateLimiting("auth");

        // Двухфакторная аутентификация сотрудников.
        g.MapPost("/2fa/verify", async (TwoFactorBody b, IHandler<VerifyTwoFactorCommand, AuthResponse> h, ITokenService t, HttpContext ctx, CancellationToken ct) =>
                Respond(await h.Handle(new VerifyTwoFactorCommand(b.ChallengeToken, b.Code), ct), ctx, t))
            .AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/2fa/setup", (IHandler<BeginTwoFactorSetupCommand, TwoFactorSetupDto> h, CancellationToken ct) => h.Run(new BeginTwoFactorSetupCommand(), ct))
            .RequireAuthorization();
        g.MapPost("/2fa/enable", async (CodeBody b, IHandler<EnableTwoFactorCommand, EnableTwoFactorResult> h, ITokenService t, HttpContext ctx, CancellationToken ct) =>
            {
                var result = await h.Handle(new EnableTwoFactorCommand(b.Code), ct);
                if (!result.IsSuccess) return Http.ToProblem(result.Error!);
                var auth = Prepare(result.Value!.Auth, ctx, t);
                return Results.Ok(new { result.Value.RecoveryCodes, Auth = auth });
            })
            .RequireAuthorization().RequireRateLimiting("auth");

        g.MapPost("/refresh", async (RefreshBody? b, IHandler<RefreshCommand, AuthResponse> h, ITokenService t, HttpContext ctx, CancellationToken ct) =>
            {
                var token = ctx.Request.Cookies[RefreshCookie] ?? b?.RefreshToken ?? "";
                var result = await h.Handle(new RefreshCommand(token), ct);
                if (!result.IsSuccess) ctx.Response.Cookies.Delete(RefreshCookie, BuildCookie(ctx, null));
                return Respond(result, ctx, t);
            })
            .AllowAnonymous().RequireRateLimiting(RateLimits.Refresh);
        g.MapPost("/logout", async (RefreshBody? b, IHandler<LogoutCommand, Unit> h, HttpContext ctx, CancellationToken ct) =>
            {
                var token = ctx.Request.Cookies[RefreshCookie] ?? b?.RefreshToken ?? "";
                await h.Handle(new LogoutCommand(token), ct);
                ctx.Response.Cookies.Delete(RefreshCookie, BuildCookie(ctx, null));
                return Results.NoContent();
            })
            .AllowAnonymous();

        g.MapGet("/me", (IHandler<GetMeQuery, MeDto> h, CancellationToken ct) => h.Run(new GetMeQuery(), ct)).RequireAuthorization();
        g.MapPost("/change-password", (ChangePasswordCommand c, IHandler<ChangePasswordCommand, Unit> h, HttpContext ctx, CancellationToken ct) =>
                h.Run(c with { RefreshToken = ctx.Request.Cookies[RefreshCookie] ?? c.RefreshToken }, ct))
            .RequireAuthorization();
        // Тот же ответ, что и /api/auth/me.
        app.MapGet("/api/me", (IHandler<GetMeQuery, MeDto> h, CancellationToken ct) => h.Run(new GetMeQuery(), ct))
            .RequireAuthorization().WithTags("Auth");

        // Сброс пароля по ссылке из письма.
        g.MapPost("/password/forgot", (ForgotBody b, IHandler<ForgotPasswordCommand, Unit> h, CancellationToken ct) => h.Run(new ForgotPasswordCommand(b.Email), ct))
            .AllowAnonymous().RequireRateLimiting(RateLimits.Otp);
        g.MapPost("/password/verify-code", (VerifyCodeBody b, IHandler<VerifyResetCodeCommand, Unit> h, CancellationToken ct) => h.Run(new VerifyResetCodeCommand(b.Email, b.Code), ct))
            .AllowAnonymous().RequireRateLimiting("auth");
        g.MapPost("/password/reset", (ResetBody b, IHandler<ResetPasswordCommand, Unit> h, CancellationToken ct) => h.Run(new ResetPasswordCommand(b.Email, b.Code, b.NewPassword), ct))
            .AllowAnonymous().RequireRateLimiting("auth");

        // Личный кабинет покупателя.
        var account = app.MapGroup("/api/account").WithTags("Account").RequireAuthorization(Policies.Customer);
        account.MapPut("/profile", (ProfileBody b, IHandler<UpdateProfileCommand, UserDto> h, CancellationToken ct) => h.Run(new UpdateProfileCommand(b.Name, b.Email), ct));
        account.MapDelete("/", ([FromBody] DeleteAccountBody? b, IHandler<DeleteAccountCommand, Unit> h, HttpContext ctx, CancellationToken ct) =>
            DeleteAccount(b, h, ctx, ct));
        account.MapGet("/addresses", (IHandler<ListAddressesQuery, IReadOnlyList<AddressDto>> h, CancellationToken ct) => h.Run(new ListAddressesQuery(), ct));
        account.MapPost("/addresses", (AddressInput b, IHandler<CreateAddressCommand, AddressDto> h, CancellationToken ct) => h.Run(new CreateAddressCommand(b), ct));
        account.MapPut("/addresses/{id:guid}", (Guid id, AddressInput b, IHandler<UpdateAddressCommand, AddressDto> h, CancellationToken ct) => h.Run(new UpdateAddressCommand(id, b), ct));
        account.MapPost("/addresses/{id:guid}/default", (Guid id, IHandler<SetDefaultAddressCommand, Unit> h, CancellationToken ct) => h.Run(new SetDefaultAddressCommand(id), ct));
        account.MapDelete("/addresses/{id:guid}", (Guid id, IHandler<DeleteAddressCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteAddressCommand(id), ct));
    }

    private static async Task<IResult> DeleteAccount(DeleteAccountBody? b, IHandler<DeleteAccountCommand, Unit> h, HttpContext ctx, CancellationToken ct)
    {
        var result = await h.Handle(new DeleteAccountCommand(b?.Password), ct);
        if (!result.IsSuccess) return Http.ToProblem(result.Error!);
        ctx.Response.Cookies.Delete(RefreshCookie, BuildCookie(ctx, null));
        return Results.NoContent();
    }

    private static CookieOptions BuildCookie(HttpContext ctx, TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        Secure = ctx.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = "/api/auth",
        MaxAge = lifetime
    };

    private static bool IsNative(HttpContext ctx) =>
        string.Equals(ctx.Request.Headers[ClientHeader], "native", StringComparison.OrdinalIgnoreCase);

    /// <summary>Кладёт refresh-токен в cookie и убирает его из тела (кроме мобильных клиентов).</summary>
    private static AuthResponse Prepare(AuthResponse auth, HttpContext ctx, ITokenService tokens)
    {
        if (auth.RefreshToken is null) return auth;
        ctx.Response.Cookies.Append(RefreshCookie, auth.RefreshToken, BuildCookie(ctx, tokens.RefreshLifetime));
        return IsNative(ctx) ? auth : auth with { RefreshToken = null };
    }

    private static IResult Respond(Result<AuthResponse> result, HttpContext ctx, ITokenService tokens) =>
        result.IsSuccess ? Results.Ok(Prepare(result.Value!, ctx, tokens)) : Http.ToProblem(result.Error!);
}
