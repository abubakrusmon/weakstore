using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Auth;
using Shop.Domain.Access;

namespace Shop.Application.Features.SuperAdmin;

/// <summary>Сброс 2FA сотруднику, потерявшему телефон. Сессии закрываются, при следующем входе он настроит 2FA заново.</summary>
public sealed record ResetAdminTwoFactorCommand(Guid Id);

public sealed class ResetAdminTwoFactorHandler(IAppDbContext db, IPermissionService permissions, IAuditLogger audit)
    : IHandler<ResetAdminTwoFactorCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ResetAdminTwoFactorCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Администратор не найден.");

        user.DisableTwoFactor();
        foreach (var s in await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct)) s.Revoke();
        audit.Log("superadmin.reset_2fa", "User", user.Id.ToString());
        AdminNotes.Add(db, user.Id, "two_factor_reset", "Двухфакторная защита сброшена",
            "Супер-админ сбросил 2FA. При следующем входе настройте её заново.");
        await db.SaveChangesAsync(ct);
        permissions.Invalidate(user.Id);
        return Unit.Value;
    }
}
