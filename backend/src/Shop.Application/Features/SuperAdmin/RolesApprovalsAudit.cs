using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;

namespace Shop.Application.Features.SuperAdmin;

// ---------- Справочник прав ----------

public sealed record ListPermissionsQuery;

public sealed class ListPermissionsHandler : IHandler<ListPermissionsQuery, IReadOnlyList<PermissionInfo>>
{
    public Task<Result<IReadOnlyList<PermissionInfo>>> Handle(ListPermissionsQuery q, CancellationToken ct) =>
        Task.FromResult(Result<IReadOnlyList<PermissionInfo>>.Success(Permissions.All));
}

// ---------- Шаблоны ролей ----------

public sealed record RoleTemplateDto(Guid Id, string Name, string? Description, bool IsSystem, IReadOnlyList<string> Permissions);

internal static class RoleMapper
{
    public static RoleTemplateDto ToDto(RoleTemplate t) => new(t.Id, t.Name, t.Description, t.IsSystem, t.Permissions);
}

public sealed record ListRoleTemplatesQuery;

public sealed class ListRoleTemplatesHandler(IAppDbContext db) : IHandler<ListRoleTemplatesQuery, IReadOnlyList<RoleTemplateDto>>
{
    public async Task<Result<IReadOnlyList<RoleTemplateDto>>> Handle(ListRoleTemplatesQuery q, CancellationToken ct)
    {
        var list = await db.RoleTemplates.AsNoTracking().OrderBy(t => t.Name).ToListAsync(ct);
        return Result<IReadOnlyList<RoleTemplateDto>>.Success(list.Select(RoleMapper.ToDto).ToList());
    }
}

public sealed record SaveRoleTemplateCommand(Guid? Id, string Name, string? Description, IReadOnlyList<string> Permissions);

public sealed class SaveRoleTemplateHandler(IAppDbContext db, IPermissionService permissions, IAuditLogger audit)
    : IHandler<SaveRoleTemplateCommand, RoleTemplateDto>
{
    public async Task<Result<RoleTemplateDto>> Handle(SaveRoleTemplateCommand c, CancellationToken ct)
    {
        var name = c.Name?.Trim() ?? "";
        var requested = (c.Permissions ?? []).Where(Permissions.IsValid).ToHashSet();
        var missing = PermissionRules.FindMissing(requested);
        if (missing.Count > 0) return Errors.Validation(PermissionRules.DescribeMissing(missing), "permission_dependency");
        if (await db.RoleTemplates.AnyAsync(t => t.Name == name && t.Id != c.Id, ct)) return Errors.Conflict("Шаблон с таким названием уже есть.");

        RoleTemplate template;
        object? before = null;
        try
        {
            if (c.Id is null)
            {
                template = RoleTemplate.Create(name, c.Description, c.Permissions);
                db.RoleTemplates.Add(template);
            }
            else
            {
                template = await db.RoleTemplates.FirstOrDefaultAsync(t => t.Id == c.Id, ct) ?? throw new KeyNotFoundException();
                if (template.IsSystem) return Errors.Forbidden("Системный шаблон нельзя изменить.");
                before = RoleMapper.ToDto(template);
                template.Update(name, c.Description, c.Permissions);
            }
        }
        catch (KeyNotFoundException) { return Errors.NotFound("Шаблон не найден."); }
        catch (Domain.Common.DomainException ex) { return Errors.Validation(ex.Message); }

        audit.Log(c.Id is null ? "superadmin.create_role_template" : "superadmin.update_role_template", "RoleTemplate",
            template.Id.ToString(), before, RoleMapper.ToDto(template));

        // Права всех, кому назначен этот шаблон, изменились: сообщаем им.
        var users = await db.UserRoleTemplates.Where(r => r.RoleTemplateId == template.Id).Select(r => r.UserId).ToListAsync(ct);
        if (c.Id is not null)
            foreach (var id in users)
                AdminNotes.Add(db, id, "role_template_changed", "Изменён шаблон роли",
                    $"Шаблон «{template.Name}», назначенный вам, был изменён. Ваши права могли измениться.");
        await db.SaveChangesAsync(ct);
        foreach (var id in users) permissions.Invalidate(id);

        return RoleMapper.ToDto(template);
    }
}

public sealed record DeleteRoleTemplateCommand(Guid Id);

public sealed class DeleteRoleTemplateHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeleteRoleTemplateCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteRoleTemplateCommand c, CancellationToken ct)
    {
        var template = await db.RoleTemplates.FirstOrDefaultAsync(t => t.Id == c.Id, ct);
        if (template is null) return Errors.NotFound("Шаблон не найден.");
        if (template.IsSystem) return Errors.Forbidden("Системный шаблон нельзя удалить.");
        if (await db.UserRoleTemplates.AnyAsync(r => r.RoleTemplateId == c.Id, ct))
            return Errors.Conflict("Шаблон назначен админам. Сначала переназначьте их.", "template_in_use");

        db.RoleTemplates.Remove(template);
        audit.Log("superadmin.delete_role_template", "RoleTemplate", c.Id.ToString(), RoleMapper.ToDto(template));
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Запросы на подтверждение ----------

public sealed record ApprovalDto(
    Guid Id, Guid RequestedBy, string? RequestedByName, string Action, string PayloadJson, ApprovalStatus Status,
    Guid? DecidedBy, string? DecisionComment, DateTime CreatedAt, DateTime? DecidedAt);

public sealed record ListApprovalsQuery(ApprovalStatus? Status);

public sealed class ListApprovalsHandler(IAppDbContext db) : IHandler<ListApprovalsQuery, IReadOnlyList<ApprovalDto>>
{
    public async Task<Result<IReadOnlyList<ApprovalDto>>> Handle(ListApprovalsQuery q, CancellationToken ct)
    {
        var query = db.ApprovalRequests.AsNoTracking().AsQueryable();
        if (q.Status is { } s) query = query.Where(a => a.Status == s);

        var list = await query.OrderByDescending(a => a.CreatedAt).Take(200).ToListAsync(ct);
        var userIds = list.Select(a => a.RequestedBy).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return Result<IReadOnlyList<ApprovalDto>>.Success(list.Select(a => new ApprovalDto(
            a.Id, a.RequestedBy, names.GetValueOrDefault(a.RequestedBy), a.Action, a.PayloadJson, a.Status,
            a.DecidedBy, a.DecisionComment, a.CreatedAt, a.DecidedAt)).ToList());
    }
}

public sealed record DecideApprovalCommand(Guid Id, bool Approve, string? Comment);

public sealed class DecideApprovalHandler(IAppDbContext db, ICurrentUser current, IAuditLogger audit) : IHandler<DecideApprovalCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DecideApprovalCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actorId) return Errors.Unauthorized();
        var request = await db.ApprovalRequests.FirstOrDefaultAsync(a => a.Id == c.Id, ct);
        if (request is null) return Errors.NotFound("Запрос не найден.");

        try
        {
            if (c.Approve) request.Approve(actorId, c.Comment); else request.Reject(actorId, c.Comment);
        }
        catch (Domain.Common.DomainException ex) { return Errors.Conflict(ex.Message); }

        AdminNotes.Add(db, request.RequestedBy, "approval_decided", c.Approve ? "Запрос одобрен" : "Запрос отклонён",
            c.Approve ? "Супер-админ одобрил действие. Повторите его, чтобы выполнить." : $"Супер-админ отклонил запрос. {c.Comment}".Trim());
        audit.Log(c.Approve ? "superadmin.approve_request" : "superadmin.reject_request", "ApprovalRequest", request.Id.ToString(),
            after: new { request.Action, request.PayloadJson, c.Comment });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

/// <summary>Запросы текущего админа (чтобы он видел решение).</summary>
public sealed record ListMyApprovalsQuery;

public sealed class ListMyApprovalsHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListMyApprovalsQuery, IReadOnlyList<ApprovalDto>>
{
    public async Task<Result<IReadOnlyList<ApprovalDto>>> Handle(ListMyApprovalsQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var list = await db.ApprovalRequests.AsNoTracking().Where(a => a.RequestedBy == id)
            .OrderByDescending(a => a.CreatedAt).Take(100).ToListAsync(ct);
        return Result<IReadOnlyList<ApprovalDto>>.Success(list.Select(a => new ApprovalDto(
            a.Id, a.RequestedBy, null, a.Action, a.PayloadJson, a.Status, a.DecidedBy, a.DecisionComment, a.CreatedAt, a.DecidedAt)).ToList());
    }
}

/// <summary>Помощник для лимитов: создаёт запрос или находит одобренный и неиспользованный.</summary>
public sealed class ApprovalService(IAppDbContext db)
{
    public sealed record Check(bool Approved, ApprovalRequest? Pending);

    /// <summary>Ищет одобренный запрос на то же действие с тем же ключом; при наличии «потребляет» его.</summary>
    public async Task<ApprovalRequest?> TryConsumeAsync(Guid adminId, string action, string key, CancellationToken ct)
    {
        var approved = await db.ApprovalRequests
            .Where(a => a.RequestedBy == adminId && a.Action == action && a.Status == ApprovalStatus.Approved && a.ConsumedAt == null)
            .OrderBy(a => a.CreatedAt)
            .ToListAsync(ct);

        foreach (var a in approved)
        {
            if (JsonKey(a.PayloadJson) == key)
            {
                a.Consume();
                return a;
            }
        }
        return null;
    }

    public ApprovalRequest Request(Guid adminId, string action, object payload, string key)
    {
        var json = JsonSerializer.Serialize(new { key, payload });
        var request = ApprovalRequest.Create(adminId, action, json);
        db.ApprovalRequests.Add(request);
        new Notifications.Notifier(db).ApprovalRequested(action);
        return request;
    }

    private static string? JsonKey(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("key", out var k) ? k.GetString() : null;
        }
        catch (JsonException) { return null; }
    }
}

// ---------- Журнал аудита ----------

public sealed record AuditLogDto(Guid Id, Guid? UserId, string? UserName, string Action, string Entity, string? EntityId,
    string? Before, string? After, string? Ip, DateTime CreatedAt);

public sealed record ListAuditLogQuery(Guid? UserId, string? Action, string? Entity, DateTime? From, DateTime? To, int Page = 1, int PageSize = 50, string? EntityId = null);

public sealed class ListAuditLogHandler(IAppDbContext db) : IHandler<ListAuditLogQuery, PagedResult<AuditLogDto>>
{
    public async Task<Result<PagedResult<AuditLogDto>>> Handle(ListAuditLogQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 200);

        var query = AuditFilter.Apply(db.AuditLogs.AsNoTracking(), q.UserId, q.Action, q.Entity, q.EntityId, q.From, q.To);

        var total = await query.CountAsync(ct);
        var rows = await query.OrderByDescending(l => l.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var items = rows.Select(l => new AuditLogDto(l.Id, l.UserId, l.UserId is { } id ? names.GetValueOrDefault(id) : null,
            l.Action, l.Entity, l.EntityId, l.Before, l.After, l.Ip, l.CreatedAt)).ToList();
        return new PagedResult<AuditLogDto>(items, total, page, pageSize);
    }
}
