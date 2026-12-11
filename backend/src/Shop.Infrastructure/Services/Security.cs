using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;

namespace Shop.Infrastructure.Services;

public sealed class JwtOptions
{
    public const string Section = "Jwt";
    public string Issuer { get; set; } = "weakstore";
    public string Audience { get; set; } = "weakstore-clients";
    /// <summary>Секрет подписи, не короче 32 символов. В продакшене задаётся переменной окружения Jwt__Key.</summary>
    public string Key { get; set; } = "";
    public int AccessMinutes { get; set; } = 15;
    public int RefreshDays { get; set; } = 30;
}

/// <summary>PBKDF2-SHA512, формат: v1.итерации.соль.хеш (base64).</summary>
public sealed class PasswordHasher : IPasswordHasher
{
    private const int Iterations = 210_000;
    private const int SaltSize = 16;
    private const int HashSize = 32;

    public string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, HashSize);
        return $"v1.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public bool Verify(string password, string stored)
    {
        var parts = stored.Split('.');
        if (parts.Length != 4 || parts[0] != "v1" || !int.TryParse(parts[1], out var iterations)) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA512, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }
}

public sealed class TokenService(IOptions<JwtOptions> options) : ITokenService
{
    private readonly JwtOptions _o = options.Value;

    public TimeSpan RefreshLifetime => TimeSpan.FromDays(_o.RefreshDays);

    public AccessToken CreateAccessToken(User user, bool twoFactorVerified = false)
    {
        var expires = DateTime.UtcNow.AddMinutes(_o.AccessMinutes);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.Key));
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
            new("name", user.Name),
            new("type", user.Type.ToString()),
            new("tfa", twoFactorVerified ? "1" : "0")
        };
        var token = new JwtSecurityToken(_o.Issuer, _o.Audience, claims, expires: expires,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new AccessToken(new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    private const string ChallengePurpose = "2fa-challenge";

    public string CreateChallengeToken(Guid userId)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.Key));
        var token = new JwtSecurityToken(_o.Issuer, _o.Issuer + ":challenge",
            [new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()), new Claim("purpose", ChallengePurpose)],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public Guid? ReadChallengeToken(string token)
    {
        try
        {
            var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
            var principal = handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidateIssuer = true, ValidIssuer = _o.Issuer,
                ValidateAudience = true, ValidAudience = _o.Issuer + ":challenge",
                ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_o.Key)),
                ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30)
            }, out _);
            if (principal.FindFirst("purpose")?.Value != ChallengePurpose) return null;
            return Guid.TryParse(principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value, out var id) ? id : null;
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException) { return null; }
    }

    public string GenerateRefreshToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));

    public string HashToken(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public Guid? UserId =>
        Guid.TryParse(Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub), out var id) ? id : null;

    public UserType? Type =>
        Enum.TryParse<UserType>(Principal?.FindFirstValue("type"), out var t) ? t : null;

    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();
    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua ? ua[..Math.Min(ua.Length, 300)] : null;
    public bool IsAuthenticated => UserId is not null;
}

/// <summary>Итоговые права: права шаблонов ролей + индивидуальные разрешения − индивидуальные запреты. Кэш на 5 минут.</summary>
public sealed class PermissionService(AppDbContext db, IMemoryCache cache) : IPermissionService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);
    private static string Key(Guid id) => $"perm:{id}";

    public async Task<PermissionSnapshot?> GetAsync(Guid userId, CancellationToken ct = default)
    {
        if (cache.TryGetValue(Key(userId), out PermissionSnapshot? cached)) return cached;

        var user = await db.Users.AsNoTracking()
            .Include(u => u.Restriction)
            .Include(u => u.PermissionOverrides)
            .Include(u => u.RoleTemplates).ThenInclude(r => r.RoleTemplate)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;

        var permissions = new HashSet<string>();
        if (user.Type == UserType.SuperAdmin)
            foreach (var p in Domain.Access.Permissions.All) permissions.Add(p.Code);
        else
        {
            foreach (var t in user.RoleTemplates) foreach (var p in t.RoleTemplate.Permissions) permissions.Add(p);
            foreach (var o in user.PermissionOverrides.Where(o => o.Effect == PermissionEffect.Allow)) permissions.Add(o.PermissionCode);
            foreach (var o in user.PermissionOverrides.Where(o => o.Effect == PermissionEffect.Deny)) permissions.Remove(o.PermissionCode);
            permissions.RemoveWhere(p => !Domain.Access.Permissions.IsValid(p));
        }

        var snapshot = new PermissionSnapshot(user.Id, user.Type, user.CanSignIn(DateTime.UtcNow), permissions, user.Restriction, user.MustChangePassword);
        cache.Set(Key(userId), snapshot, Ttl);
        return snapshot;
    }

    public void Invalidate(Guid userId) => cache.Remove(Key(userId));
}
