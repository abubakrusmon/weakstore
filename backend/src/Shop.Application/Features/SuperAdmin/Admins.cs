using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Users;

namespace Shop.Application.Features.SuperAdmin;

public sealed record OverrideDto(string Permission, PermissionEffect Effect);

public sealed record RestrictionDto(
    IReadOnlyList<Guid> WarehouseIds, IReadOnlyList<Guid> ZoneIds, IReadOnlyList<Guid> CategoryIds,
    decimal? MaxRefundAmount, int? MaxDiscountPercent, DateTime? AccessExpiresAt,
    int? AllowedHourFromUtc, int? AllowedHourToUtc, IReadOnlyList<string> AllowedIps);

public sealed record AdminDto(
    Guid Id, string Name, string? Email, string? Phone, UserType Type, bool IsBlocked,
    DateTime CreatedAt, DateTime? LastLoginAt, IReadOnlyList<Guid> RoleTemplateIds,
    IReadOnlyList<OverrideDto> Overrides, RestrictionDto? Restriction);

public static class AdminPasswords
{
    public static string Generate()
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz23456789";
        return new string(Enumerable.Range(0, 14).Select(_ => alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)]).ToArray());
    }
}

internal static class AdminMapper
{
    public static RestrictionDto? ToDto(AdminRestriction? r) => r is null ? null : new(
        r.WarehouseIds, r.ZoneIds, r.CategoryIds, r.MaxRefundAmount, r.MaxDiscountPercent,
        r.AccessExpiresAt, r.AllowedHourFromUtc, r.AllowedHourToUtc, r.AllowedIps);

    public static AdminDto ToDto(User u) => new(
        u.Id, u.Name, u.Email, u.Phone, u.Type, u.IsBlocked, u.CreatedAt, u.LastLoginAt,
        u.RoleTemplates.Select(r => r.RoleTemplateId).ToList(),
        u.PermissionOverrides.Select(o => new OverrideDto(o.PermissionCode, o.Effect)).ToList(),
        ToDto(u.Restriction));

    public static IQueryable<User> WithAccess(this IQueryable<User> q) =>
        q.Include(u => u.Restriction).Include(u => u.RoleTemplates).Include(u => u.PermissionOverrides);

    public static string GeneratePassword() => AdminPasswords.Generate();

    public static Task<int> ActiveSuperAdmins(IAppDbContext db, CancellationToken ct) =>
        db.Users.CountAsync(u => u.Type == UserType.SuperAdmin && !u.IsBlocked && u.DeletedAt == null, ct);

    /// <summary>Завершает все сессии пользователя и сбрасывает кэш прав.</summary>
    public static async Task KickAsync(IAppDbContext db, IPermissionService permissions, Guid userId, CancellationToken ct)
    {
        var tokens = await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in tokens) t.Revoke();
        permissions.Invalidate(userId);
    }
}

// ---------- Список и карточка ----------

public sealed record ListAdminsQuery(string? Search, bool IncludeDeleted = false);

public sealed class ListAdminsHandler(IAppDbContext db) : IHandler<ListAdminsQuery, IReadOnlyList<AdminDto>>
{
    public async Task<Result<IReadOnlyList<AdminDto>>> Handle(ListAdminsQuery q, CancellationToken ct)
    {
        var query = db.Users.AsNoTracking().WithAccess().Where(u => u.Type == UserType.Admin || u.Type == UserType.SuperAdmin);
        if (!q.IncludeDeleted) query = query.Where(u => u.DeletedAt == null);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            query = query.Where(u => u.Name.ToLower().Contains(s) || (u.Email != null && u.Email.Contains(s)) || (u.Phone != null && u.Phone.Contains(s)));
        }
        var list = await query.OrderBy(u => u.Name).ToListAsync(ct);
        return Result<IReadOnlyList<AdminDto>>.Success(list.Select(AdminMapper.ToDto).ToList());
    }
}

public sealed record GetAdminQuery(Guid Id);

public sealed class GetAdminHandler(IAppDbContext db) : IHandler<GetAdminQuery, AdminDto>
{
    public async Task<Result<AdminDto>> Handle(GetAdminQuery q, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().WithAccess().FirstOrDefaultAsync(u => u.Id == q.Id && (u.Type == UserType.Admin || u.Type == UserType.SuperAdmin), ct);
        return user is null ? Errors.NotFound("Админ не найден.") : AdminMapper.ToDto(user);
    }
}

// ---------- Создание ----------

public sealed record CreateAdminCommand(
    string Name, string? Email, string? Phone, bool IsSuperAdmin,
    IReadOnlyList<Guid>? RoleTemplateIds, IReadOnlyList<OverrideDto>? Overrides, RestrictionDto? Restriction,
    string? ConfirmPassword);

public sealed record CreatedAdminDto(AdminDto Admin, string TemporaryPassword);

public sealed class CreateAdminHandler(IAppDbContext db, ICurrentUser current, IPasswordHasher hasher, IAuditLogger audit)
    : IHandler<CreateAdminCommand, CreatedAdminDto>
{
    public async Task<Result<CreatedAdminDto>> Handle(CreateAdminCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        if (string.IsNullOrWhiteSpace(c.Name)) return Errors.Validation("Укажите имя.");
        if (string.IsNullOrWhiteSpace(c.Email)) return Errors.Validation("Для админа нужен email.");

        // Создание супер-админа требует повторного ввода пароля текущего супер-админа (подтверждение).
        if (c.IsSuperAdmin)
        {
            var actor = await db.Users.FirstAsync(u => u.Id == actorId, ct);
            if (string.IsNullOrEmpty(c.ConfirmPassword) || !hasher.Verify(c.ConfirmPassword, actor.PasswordHash))
                return Errors.Forbidden("Для создания супер-админа подтвердите действие своим паролем.", "confirmation_required");
        }

        var email = c.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Email == email, ct)) return Errors.Conflict("Пользователь с таким email уже есть.");

        var password = AdminMapper.GeneratePassword();
        var user = User.Create(c.IsSuperAdmin ? UserType.SuperAdmin : UserType.Admin, c.Name, email, c.Phone, hasher.Hash(password),
            createdBy: actorId, mustChangePassword: true);
        db.Users.Add(user);

        if (!c.IsSuperAdmin)
        {
            var error = await PermissionsWriter.ApplyAsync(db, user.Id, actorId, c.RoleTemplateIds, c.Overrides, ct);
            if (error is not null) return error;
            if (c.Restriction is not null) RestrictionWriter.Apply(db, user, c.Restriction);
        }

        audit.Log(c.IsSuperAdmin ? "superadmin.create_superadmin" : "superadmin.create_admin", "User", user.Id.ToString(),
            after: new { user.Name, user.Email, user.Type });
        await db.SaveChangesAsync(ct);

        var created = await db.Users.AsNoTracking().WithAccess().FirstAsync(u => u.Id == user.Id, ct);
        return new CreatedAdminDto(AdminMapper.ToDto(created), password);
    }
}

internal static class PermissionsWriter
{
    /// <summary>Заменяет шаблоны ролей и индивидуальные права пользователя. Возвращает ошибку или null.</summary>
    public static async Task<Error?> ApplyAsync(IAppDbContext db, Guid userId, Guid actorId,
        IReadOnlyList<Guid>? templateIds, IReadOnlyList<OverrideDto>? overrides, CancellationToken ct)
    {
        templateIds = templateIds?.Distinct().ToList() ?? [];
        overrides = overrides ?? [];

        var invalid = overrides.FirstOrDefault(o => !Permissions.IsValid(o.Permission));
        if (invalid is not null) return Errors.Validation($"Неизвестное право: {invalid.Permission}");
        if (overrides.GroupBy(o => o.Permission).Any(g => g.Count() > 1)) return Errors.Validation("Одно право указано в списке дважды.");

        var templates = new List<RoleTemplate>();
        if (templateIds.Count > 0)
            templates = await db.RoleTemplates.AsNoTracking().Where(t => templateIds.Contains(t.Id)).ToListAsync(ct);
        if (templates.Count != templateIds.Count) return Errors.Validation("Один из шаблонов ролей не найден.");

        // Итоговый набор должен быть согласован: нельзя дать «Возврат денег» без «Просмотра платежей».
        var effective = PermissionRules.Effective(templates.Select(t => (IEnumerable<string>)t.Permissions),
            overrides.Where(o => o.Effect == PermissionEffect.Allow).Select(o => o.Permission),
            overrides.Where(o => o.Effect == PermissionEffect.Deny).Select(o => o.Permission));
        var missing = PermissionRules.FindMissing(effective);
        if (missing.Count > 0) return Errors.Validation(PermissionRules.DescribeMissing(missing), "permission_dependency");

        var oldTemplates = await db.UserRoleTemplates.Where(r => r.UserId == userId).ToListAsync(ct);
        db.UserRoleTemplates.RemoveRange(oldTemplates);
        var oldOverrides = await db.PermissionOverrides.Where(o => o.UserId == userId).ToListAsync(ct);
        db.PermissionOverrides.RemoveRange(oldOverrides);

        foreach (var id in templateIds) db.UserRoleTemplates.Add(new UserRoleTemplate { UserId = userId, RoleTemplateId = id });
        foreach (var o in overrides)
            db.PermissionOverrides.Add(new UserPermissionOverride { UserId = userId, PermissionCode = o.Permission, Effect = o.Effect, GrantedBy = actorId });
        return null;
    }
}

internal static class RestrictionWriter
{
    public static void Apply(IAppDbContext db, User user, RestrictionDto dto)
    {
        var r = user.Restriction;
        if (r is null)
        {
            r = new AdminRestriction { UserId = user.Id };
            db.AdminRestrictions.Add(r);
            user.Restriction = r;
        }
        r.WarehouseIds = dto.WarehouseIds.ToList();
        r.ZoneIds = dto.ZoneIds.ToList();
        r.CategoryIds = dto.CategoryIds.ToList();
        r.MaxRefundAmount = dto.MaxRefundAmount;
        r.MaxDiscountPercent = dto.MaxDiscountPercent;
        r.AccessExpiresAt = dto.AccessExpiresAt;
        r.AllowedHourFromUtc = dto.AllowedHourFromUtc;
        r.AllowedHourToUtc = dto.AllowedHourToUtc;
        r.AllowedIps = dto.AllowedIps.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()).ToList();
    }
}

// ---------- Редактирование данных ----------

public sealed record UpdateAdminCommand(Guid Id, string Name, string? Email, string? Phone);

public sealed class UpdateAdminHandler(IAppDbContext db, IAuditLogger audit) : IHandler<UpdateAdminCommand, AdminDto>
{
    public async Task<Result<AdminDto>> Handle(UpdateAdminCommand c, CancellationToken ct)
    {
        var user = await db.Users.WithAccess().FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null && (u.Type == UserType.Admin || u.Type == UserType.SuperAdmin), ct);
        if (user is null) return Errors.NotFound("Админ не найден.");
        if (string.IsNullOrWhiteSpace(c.Email)) return Errors.Validation("Для админа нужен email.");

        var email = c.Email.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Id != c.Id && u.Email == email, ct)) return Errors.Conflict("Этот email уже занят.");

        var before = new { user.Name, user.Email, user.Phone };
        user.UpdateProfile(c.Name, email, c.Phone);
        audit.Log("superadmin.update_admin", "User", user.Id.ToString(), before, new { user.Name, user.Email, user.Phone });
        await db.SaveChangesAsync(ct);
        return AdminMapper.ToDto(user);
    }
}

// ---------- Права и ограничения ----------

public sealed record SetAdminPermissionsCommand(Guid Id, IReadOnlyList<Guid>? RoleTemplateIds, IReadOnlyList<OverrideDto>? Overrides);

public sealed class SetAdminPermissionsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<SetAdminPermissionsCommand, AdminDto>
{
    public async Task<Result<AdminDto>> Handle(SetAdminPermissionsCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Админ не найден.");
        if (user.Type == UserType.SuperAdmin) return Errors.Validation("У супер-админа всегда полный доступ, права ему не назначаются.");

        var beforeUser = await db.Users.AsNoTracking().WithAccess().FirstAsync(u => u.Id == c.Id, ct);
        var before = AdminMapper.ToDto(beforeUser);

        var error = await PermissionsWriter.ApplyAsync(db, user.Id, actorId, c.RoleTemplateIds, c.Overrides, ct);
        if (error is not null) return error;

        audit.Log("superadmin.set_permissions", "User", user.Id.ToString(),
            new { before.RoleTemplateIds, before.Overrides },
            new { RoleTemplateIds = c.RoleTemplateIds ?? [], Overrides = c.Overrides ?? [] });
        AdminNotes.Add(db, user.Id, "permissions_changed", "Изменены ваши права",
            "Супер-админ обновил ваши права доступа. Меню и доступные действия могли измениться.");
        await db.SaveChangesAsync(ct);
        permissions.Invalidate(user.Id);

        var fresh = await db.Users.AsNoTracking().WithAccess().FirstAsync(u => u.Id == c.Id, ct);
        return AdminMapper.ToDto(fresh);
    }
}

public sealed record SetAdminRestrictionsCommand(Guid Id, RestrictionDto Restriction);

public sealed class SetAdminRestrictionsHandler(IAppDbContext db, IPermissionService permissions, IAuditLogger audit)
    : IHandler<SetAdminRestrictionsCommand, AdminDto>
{
    public async Task<Result<AdminDto>> Handle(SetAdminRestrictionsCommand c, CancellationToken ct)
    {
        var user = await db.Users.WithAccess().FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Админ не найден.");
        if (user.Type == UserType.SuperAdmin) return Errors.Validation("Супер-админа ограничить нельзя.");

        if (c.Restriction.MaxDiscountPercent is < 0 or > 100) return Errors.Validation("Процент скидки должен быть от 0 до 100.");
        if (c.Restriction.MaxRefundAmount is < 0) return Errors.Validation("Лимит возврата не может быть отрицательным.");
        if (c.Restriction.AllowedHourFromUtc is < 0 or > 23 || c.Restriction.AllowedHourToUtc is < 0 or > 24)
            return Errors.Validation("Часы входа должны быть в диапазоне 0–24.");

        var before = AdminMapper.ToDto(user.Restriction);
        RestrictionWriter.Apply(db, user, c.Restriction);
        audit.Log("superadmin.set_restrictions", "User", user.Id.ToString(), before, c.Restriction);
        AdminNotes.Add(db, user.Id, "restrictions_changed", "Изменены ограничения доступа",
            "Супер-админ обновил ваши ограничения: склады, зоны, лимиты, время или адреса входа.");
        await db.SaveChangesAsync(ct);
        permissions.Invalidate(user.Id);
        return AdminMapper.ToDto(user);
    }
}

// ---------- Блокировка, удаление, сброс пароля ----------

public sealed record BlockAdminCommand(Guid Id, bool Block);

public sealed class BlockAdminHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<BlockAdminCommand, Unit>
{
    public async Task<Result<Unit>> Handle(BlockAdminCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Админ не найден.");

        if (c.Block)
        {
            if (user.Id == current.UserId) return Errors.Validation("Нельзя заблокировать самого себя.");
            if (user.Type == UserType.SuperAdmin && await AdminMapper.ActiveSuperAdmins(db, ct) <= 1)
                return Errors.Conflict("Нельзя заблокировать последнего супер-админа.", "last_super_admin");
            user.Block();
            await AdminMapper.KickAsync(db, permissions, user.Id, ct);
        }
        else user.Unblock();

        audit.Log(c.Block ? "superadmin.block_admin" : "superadmin.unblock_admin", "User", user.Id.ToString());
        AdminNotes.Add(db, user.Id, c.Block ? "blocked" : "unblocked", c.Block ? "Доступ заблокирован" : "Доступ восстановлен",
            c.Block ? "Ваш доступ к панели заблокирован супер-админом." : "Ваш доступ к панели восстановлен.");
        await db.SaveChangesAsync(ct);
        permissions.Invalidate(user.Id);
        return Unit.Value;
    }
}

public sealed record DeleteAdminCommand(Guid Id);

public sealed class DeleteAdminHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<DeleteAdminCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteAdminCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Админ не найден.");
        if (user.Id == current.UserId) return Errors.Validation("Нельзя удалить самого себя.");
        if (user.Type == UserType.SuperAdmin && await AdminMapper.ActiveSuperAdmins(db, ct) <= 1)
            return Errors.Conflict("Нельзя удалить последнего супер-админа.", "last_super_admin");

        user.SoftDelete();
        await AdminMapper.KickAsync(db, permissions, user.Id, ct);
        audit.Log("superadmin.delete_admin", "User", user.Id.ToString(), new { user.Name, user.Email });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record ResetAdminPasswordCommand(Guid Id);

public sealed record TemporaryPasswordDto(string TemporaryPassword);

public sealed class ResetAdminPasswordHandler(IAppDbContext db, IPasswordHasher hasher, IPermissionService permissions, IAuditLogger audit)
    : IHandler<ResetAdminPasswordCommand, TemporaryPasswordDto>
{
    public async Task<Result<TemporaryPasswordDto>> Handle(ResetAdminPasswordCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Админ не найден.");

        var password = AdminMapper.GeneratePassword();
        user.SetPassword(hasher.Hash(password), mustChange: true);
        await AdminMapper.KickAsync(db, permissions, user.Id, ct);
        audit.Log("superadmin.reset_password", "User", user.Id.ToString());
        AdminNotes.Add(db, user.Id, "password_reset", "Пароль сброшен",
            "Супер-админ сбросил ваш пароль. При входе задайте новый.");
        await db.SaveChangesAsync(ct);
        return new TemporaryPasswordDto(password);
    }
}

// ---------- Сессии ----------

public sealed record SessionDto(Guid Id, string? Device, string? Ip, DateTime CreatedAt, DateTime ExpiresAt);

public sealed record ListAdminSessionsQuery(Guid Id);

public sealed class ListAdminSessionsHandler(IAppDbContext db) : IHandler<ListAdminSessionsQuery, IReadOnlyList<SessionDto>>
{
    public async Task<Result<IReadOnlyList<SessionDto>>> Handle(ListAdminSessionsQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var list = await db.RefreshTokens.AsNoTracking()
            .Where(t => t.UserId == q.Id && t.RevokedAt == null && t.ExpiresAt > now)
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new SessionDto(t.Id, t.Device, t.Ip, t.CreatedAt, t.ExpiresAt))
            .ToListAsync(ct);
        return Result<IReadOnlyList<SessionDto>>.Success(list);
    }
}

public sealed record RevokeAdminSessionsCommand(Guid Id);

public sealed class RevokeAdminSessionsHandler(IAppDbContext db, IPermissionService permissions, IAuditLogger audit)
    : IHandler<RevokeAdminSessionsCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RevokeAdminSessionsCommand c, CancellationToken ct)
    {
        await AdminMapper.KickAsync(db, permissions, c.Id, ct);
        audit.Log("superadmin.revoke_sessions", "User", c.Id.ToString());
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
