using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Notifications;
using Shop.Domain.Users;

namespace Shop.Application.Features.SuperAdmin;

/// <summary>Короткие помощники для уведомлений сотрудникам. Запись сохраняется вместе с основным изменением (SaveChanges).</summary>
internal static class AdminNotes
{
    public static void Add(IAppDbContext db, Guid userId, string kind, string title, string text)
    {
        db.AdminNotifications.Add(AdminNotification.Create(userId, kind, title, text));
        // Об изменении прав админ узнаёт и по почте (ТЗ, раздел 7).
        if (kind is "permissions_changed" or "restrictions_changed" or "role_template_changed")
            db.Outbox.Add(OutboxMessage.Create(NotificationChannel.Email, userId, null, kind, title, text + "\n\nКоманда WeakStore"));
    }
}

// ---------- Справочник прав с зависимостями (для редактора прав) ----------

public sealed record PermissionItemDto(string Code, string Description, IReadOnlyList<string> Requires);
public sealed record PermissionGroupDto(string Module, IReadOnlyList<PermissionItemDto> Items);

public sealed record GetPermissionCatalogQuery;

public sealed class GetPermissionCatalogHandler : IHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionGroupDto>>
{
    public Task<Result<IReadOnlyList<PermissionGroupDto>>> Handle(GetPermissionCatalogQuery q, CancellationToken ct)
    {
        IReadOnlyList<PermissionGroupDto> groups = Permissions.All
            .GroupBy(p => p.Module)
            .Select(g => new PermissionGroupDto(g.Key, g.Select(p => new PermissionItemDto(
                p.Code, p.Description, PermissionRules.Requires.TryGetValue(p.Code, out var r) ? r : [])).ToList()))
            .ToList();
        return Task.FromResult(Result<IReadOnlyList<PermissionGroupDto>>.Success(groups));
    }
}

// ---------- Предпросмотр «глазами админа» ----------

public sealed record PreviewPermissionDto(string Code, string Module, string Description, bool Granted, string Source, IReadOnlyList<string> Templates);
public sealed record SectionDto(string Key, string Title);

public sealed record AdminPreviewDto(
    Guid UserId, string Name, UserType Type, bool CanSignIn, string? SignInBlockedReason,
    IReadOnlyList<SectionDto> Sections, IReadOnlyList<PreviewPermissionDto> Permissions,
    RestrictionDto? Restriction, IReadOnlyList<string> Warnings);

public sealed record PreviewAdminQuery(Guid Id);

/// <summary>Показывает, что реально увидит и сможет сделать сотрудник: меню, итоговые права с источником, ограничения и предупреждения.</summary>
public sealed class PreviewAdminHandler(IAppDbContext db) : IHandler<PreviewAdminQuery, AdminPreviewDto>
{
    public async Task<Result<AdminPreviewDto>> Handle(PreviewAdminQuery q, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Restriction)
            .Include(u => u.PermissionOverrides)
            .Include(u => u.RoleTemplates).ThenInclude(r => r.RoleTemplate)
            .FirstOrDefaultAsync(u => u.Id == q.Id && u.DeletedAt == null, ct);
        if (user is null || !user.IsStaff) return Errors.NotFound("Админ не найден.");

        var isSuper = user.Type == UserType.SuperAdmin;
        var allow = user.PermissionOverrides.Where(o => o.Effect == PermissionEffect.Allow).Select(o => o.PermissionCode).ToHashSet();
        var deny = user.PermissionOverrides.Where(o => o.Effect == PermissionEffect.Deny).Select(o => o.PermissionCode).ToHashSet();
        var templates = user.RoleTemplates.Select(r => r.RoleTemplate).ToList();

        var effective = isSuper
            ? Permissions.All.Select(p => p.Code).ToHashSet()
            : PermissionRules.Effective(templates.Select(t => (IEnumerable<string>)t.Permissions), allow, deny);

        var rows = Permissions.All.Select(p =>
        {
            var fromTemplates = templates.Where(t => t.Permissions.Contains(p.Code)).Select(t => t.Name).ToList();
            var granted = effective.Contains(p.Code);
            string source;
            if (isSuper) source = "super_admin";
            else if (deny.Contains(p.Code)) source = "denied";
            else if (allow.Contains(p.Code) && fromTemplates.Count == 0) source = "individual";
            else if (fromTemplates.Count > 0) source = "template";
            else source = "none";
            return new PreviewPermissionDto(p.Code, p.Module, p.Description, granted, source, fromTemplates);
        }).ToList();

        var now = DateTime.UtcNow;
        string? blocked = null;
        if (user.IsBlocked) blocked = "blocked";
        else if (user.Restriction?.IsExpired(now) == true) blocked = "access_expired";

        var warnings = new List<string>();
        if (!isSuper)
        {
            foreach (var (permission, missing) in PermissionRules.FindMissing(effective))
                warnings.Add(PermissionRules.DescribeMissing([(permission, missing)]));
            if (effective.Count == 0) warnings.Add("У сотрудника нет ни одного права: после входа он ничего не увидит.");
            if (!user.TwoFactorEnabled) warnings.Add("Двухфакторная защита не настроена.");
        }

        var sections = PermissionRules.VisibleSections(effective, isSuper).Select(s => new SectionDto(s.Key, s.Title)).ToList();
        return new AdminPreviewDto(user.Id, user.Name, user.Type, blocked is null, blocked, sections, rows,
            AdminMapper.ToDto(user.Restriction), warnings);
    }
}

// ---------- Копирование прав от другого админа ----------

public sealed record CopyAdminPermissionsCommand(Guid TargetId, Guid SourceId, bool CopyRestrictions);

public sealed class CopyAdminPermissionsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<CopyAdminPermissionsCommand, AdminDto>
{
    public async Task<Result<AdminDto>> Handle(CopyAdminPermissionsCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        if (c.TargetId == c.SourceId) return Errors.Validation("Источник и получатель — один и тот же админ.");

        var target = await db.Users.WithAccess().FirstOrDefaultAsync(u => u.Id == c.TargetId && u.DeletedAt == null, ct);
        var source = await db.Users.AsNoTracking().WithAccess().FirstOrDefaultAsync(u => u.Id == c.SourceId && u.DeletedAt == null, ct);
        if (target is null || !target.IsStaff || source is null || !source.IsStaff) return Errors.NotFound("Админ не найден.");
        if (target.Type == UserType.SuperAdmin) return Errors.Validation("У супер-админа всегда полный доступ, права ему не назначаются.");
        if (source.Type == UserType.SuperAdmin) return Errors.Validation("Нельзя копировать права супер-админа: у него нет отдельного набора прав.");

        var before = AdminMapper.ToDto(target);
        var overrides = source.PermissionOverrides.Select(o => new OverrideDto(o.PermissionCode, o.Effect)).ToList();
        var error = await PermissionsWriter.ApplyAsync(db, target.Id, actorId,
            source.RoleTemplates.Select(r => r.RoleTemplateId).ToList(), overrides, ct);
        if (error is not null) return error;

        if (c.CopyRestrictions && source.Restriction is not null)
            RestrictionWriter.Apply(db, target, AdminMapper.ToDto(source.Restriction)!);

        audit.Log("superadmin.copy_permissions", "User", target.Id.ToString(),
            new { before.RoleTemplateIds, before.Overrides, before.Restriction },
            new { SourceId = source.Id, c.CopyRestrictions });
        AdminNotes.Add(db, target.Id, "permissions_changed", "Изменены ваши права",
            "Супер-админ обновил ваши права доступа. Меню и доступные действия могли измениться.");
        await db.SaveChangesAsync(ct);
        permissions.Invalidate(target.Id);

        var fresh = await db.Users.AsNoTracking().WithAccess().FirstAsync(u => u.Id == target.Id, ct);
        return AdminMapper.ToDto(fresh);
    }
}

// ---------- Кому назначен шаблон ----------

public sealed record TemplateAdminDto(Guid Id, string Name, string? Email, bool IsBlocked);

public sealed record GetRoleTemplateUsageQuery(Guid Id);

public sealed class GetRoleTemplateUsageHandler(IAppDbContext db) : IHandler<GetRoleTemplateUsageQuery, IReadOnlyList<TemplateAdminDto>>
{
    public async Task<Result<IReadOnlyList<TemplateAdminDto>>> Handle(GetRoleTemplateUsageQuery q, CancellationToken ct)
    {
        if (!await db.RoleTemplates.AnyAsync(t => t.Id == q.Id, ct)) return Errors.NotFound("Шаблон не найден.");

        var ids = await db.UserRoleTemplates.Where(r => r.RoleTemplateId == q.Id).Select(r => r.UserId).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id) && u.DeletedAt == null).OrderBy(u => u.Name).ToListAsync(ct);
        return Result<IReadOnlyList<TemplateAdminDto>>.Success(users.Select(u => new TemplateAdminDto(u.Id, u.Name, u.Email, u.IsBlocked)).ToList());
    }
}
