using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authorization;
using Shop.Application.Common;
using Shop.Domain.Access;

namespace Shop.WebApi.Security;

public static class Policies
{
    /// <summary>Любой вошедший активный пользователь: покупатель, курьер, админ или супер-админ.</summary>
    public const string Authenticated = "Authenticated";
    public const string Customer = "Customer";
    public const string Courier = "Courier";
    public const string Admin = "Admin";
    public const string SuperAdmin = "SuperAdmin";
}

/// <summary>Пользователь должен быть активен и иметь один из указанных типов.</summary>
public sealed class AreaRequirement(params UserType[] types) : IAuthorizationRequirement
{
    public IReadOnlyList<UserType> Types { get; } = types;
}

/// <summary>Пользователь — сотрудник и имеет конкретное право.</summary>
public sealed class PermissionRequirement(string code) : IAuthorizationRequirement
{
    public string Code { get; } = code;
}

public sealed class AreaHandler(IPermissionService permissions, IHttpContextAccessor http, IOptions<AuthOptions> auth) : AuthorizationHandler<AreaRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, AreaRequirement requirement)
    {
        if (!Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)) return;
        var snapshot = await permissions.GetAsync(userId);
        if (snapshot is null || !snapshot.CanSignIn || !requirement.Types.Contains(snapshot.Type)) return;
        if (!RestrictionsAllow(snapshot, http)) return;
        if (!TwoFactorSatisfied(context.User, snapshot, auth.Value)) return;
        context.Succeed(requirement);
    }

    /// <summary>Сотрудники работают в панели только после 2FA (если она обязательна).</summary>
    internal static bool TwoFactorSatisfied(ClaimsPrincipal user, PermissionSnapshot snapshot, AuthOptions options) =>
        !options.RequireTwoFactorForStaff
        || snapshot.Type is not (UserType.Admin or UserType.SuperAdmin)
        || user.FindFirst("tfa")?.Value == "1";

    /// <summary>IP, часы работы и срок доступа проверяются на каждом запросе, а не только при входе.</summary>
    internal static bool RestrictionsAllow(PermissionSnapshot snapshot, IHttpContextAccessor http)
    {
        if (snapshot.IsSuperAdmin || snapshot.Restriction is not { } r) return true;
        var now = DateTime.UtcNow;
        return !r.IsExpired(now) && r.IsHourAllowed(now) && r.IsIpAllowed(http.HttpContext?.Connection.RemoteIpAddress?.ToString());
    }
}

public sealed class PermissionHandler(IPermissionService permissions, IHttpContextAccessor http, IOptions<AuthOptions> auth) : AuthorizationHandler<PermissionRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (!Guid.TryParse(context.User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var userId)) return;
        var snapshot = await permissions.GetAsync(userId);
        if (snapshot is null || !snapshot.CanSignIn) return;
        if (snapshot.Type is not (UserType.Admin or UserType.SuperAdmin)) return;
        if (!AreaHandler.RestrictionsAllow(snapshot, http)) return;
        if (!AreaHandler.TwoFactorSatisfied(context.User, snapshot, auth.Value)) return;
        if (snapshot.Has(requirement.Code)) context.Succeed(requirement);
    }
}

public static class AuthorizationSetup
{
    public static IServiceCollection AddShopAuthorization(this IServiceCollection services)
    {
        services.AddScoped<IAuthorizationHandler, AreaHandler>();
        services.AddScoped<IAuthorizationHandler, PermissionHandler>();

        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.Authenticated, p => p.RequireAuthenticatedUser().AddRequirements(new AreaRequirement(UserType.Customer, UserType.Courier, UserType.Admin, UserType.SuperAdmin)))
            .AddPolicy(Policies.Customer, p => p.RequireAuthenticatedUser().AddRequirements(new AreaRequirement(UserType.Customer)))
            .AddPolicy(Policies.Courier, p => p.RequireAuthenticatedUser().AddRequirements(new AreaRequirement(UserType.Courier)))
            .AddPolicy(Policies.Admin, p => p.RequireAuthenticatedUser().AddRequirements(new AreaRequirement(UserType.Admin, UserType.SuperAdmin)))
            .AddPolicy(Policies.SuperAdmin, p => p.RequireAuthenticatedUser().AddRequirements(new AreaRequirement(UserType.SuperAdmin)));

        // Для каждого права — своя политика с тем же именем (используется как .RequirePermission(Permissions.X)).
        services.AddAuthorization(o =>
        {
            foreach (var permission in Permissions.All)
                o.AddPolicy(permission.Code, p => p.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission.Code)));
        });
        return services;
    }

    public static TBuilder RequirePermission<TBuilder>(this TBuilder builder, string permission) where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(permission);
}
