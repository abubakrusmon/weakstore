using Shop.Application.Common;
using Shop.Application.Features.SuperAdmin;
using Shop.Domain.Access;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Панель супер-админа: управление админами, правами и ограничениями, аудит.</summary>
public static class SuperAdminEndpoints
{
    public sealed record PermissionsBody(IReadOnlyList<Guid>? RoleTemplateIds, IReadOnlyList<OverrideDto>? Overrides);
    public sealed record UpdateAdminBody(string Name, string? Email, string? Phone);
    public sealed record BlockBody(bool Block);
    public sealed record RoleTemplateBody(string Name, string? Description, IReadOnlyList<string> Permissions);
    public sealed record DecisionBody(bool Approve, string? Comment);
    public sealed record CopyPermissionsBody(Guid SourceId, bool CopyRestrictions);
    public sealed record MarkReadBody(IReadOnlyList<Guid>? Ids);

    public static void MapSuperAdmin(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/superadmin").WithTags("SuperAdmin").RequireAuthorization(Policies.SuperAdmin);

        // ---- Админы ----
        g.MapGet("/admins", (string? search, bool? includeDeleted, IHandler<ListAdminsQuery, IReadOnlyList<AdminDto>> h, CancellationToken ct) =>
            h.Run(new ListAdminsQuery(search, includeDeleted ?? false), ct));
        g.MapGet("/admins/{id:guid}", (Guid id, IHandler<GetAdminQuery, AdminDto> h, CancellationToken ct) => h.Run(new GetAdminQuery(id), ct));
        g.MapPost("/admins", (CreateAdminCommand c, IHandler<CreateAdminCommand, CreatedAdminDto> h, CancellationToken ct) => h.Run(c, ct));
        g.MapPut("/admins/{id:guid}", (Guid id, UpdateAdminBody b, IHandler<UpdateAdminCommand, AdminDto> h, CancellationToken ct) =>
            h.Run(new UpdateAdminCommand(id, b.Name, b.Email, b.Phone), ct));
        g.MapDelete("/admins/{id:guid}", (Guid id, IHandler<DeleteAdminCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteAdminCommand(id), ct));
        g.MapPost("/admins/{id:guid}/block", (Guid id, BlockBody b, IHandler<BlockAdminCommand, Unit> h, CancellationToken ct) =>
            h.Run(new BlockAdminCommand(id, b.Block), ct));
        g.MapPost("/admins/{id:guid}/reset-password", (Guid id, IHandler<ResetAdminPasswordCommand, TemporaryPasswordDto> h, CancellationToken ct) =>
            h.Run(new ResetAdminPasswordCommand(id), ct));
        g.MapPost("/admins/{id:guid}/reset-2fa", (Guid id, IHandler<ResetAdminTwoFactorCommand, Unit> h, CancellationToken ct) => h.Run(new ResetAdminTwoFactorCommand(id), ct));
        g.MapGet("/admins/{id:guid}/sessions", (Guid id, IHandler<ListAdminSessionsQuery, IReadOnlyList<SessionDto>> h, CancellationToken ct) =>
            h.Run(new ListAdminSessionsQuery(id), ct));
        g.MapDelete("/admins/{id:guid}/sessions", (Guid id, IHandler<RevokeAdminSessionsCommand, Unit> h, CancellationToken ct) =>
            h.Run(new RevokeAdminSessionsCommand(id), ct));
        g.MapPut("/admins/{id:guid}/permissions", (Guid id, PermissionsBody b, IHandler<SetAdminPermissionsCommand, AdminDto> h, CancellationToken ct) =>
            h.Run(new SetAdminPermissionsCommand(id, b.RoleTemplateIds, b.Overrides), ct));
        g.MapPut("/admins/{id:guid}/restrictions", (Guid id, RestrictionDto b, IHandler<SetAdminRestrictionsCommand, AdminDto> h, CancellationToken ct) =>
            h.Run(new SetAdminRestrictionsCommand(id, b), ct));

        g.MapGet("/admins/{id:guid}/preview", (Guid id, IHandler<PreviewAdminQuery, AdminPreviewDto> h, CancellationToken ct) =>
            h.Run(new PreviewAdminQuery(id), ct));
        g.MapPost("/admins/{id:guid}/copy-permissions", (Guid id, CopyPermissionsBody b, IHandler<CopyAdminPermissionsCommand, AdminDto> h, CancellationToken ct) =>
            h.Run(new CopyAdminPermissionsCommand(id, b.SourceId, b.CopyRestrictions), ct));

        // ---- Справочник прав и шаблоны ролей ----
        g.MapGet("/permissions/catalog", (IHandler<GetPermissionCatalogQuery, IReadOnlyList<PermissionGroupDto>> h, CancellationToken ct) =>
            h.Run(new GetPermissionCatalogQuery(), ct));
        g.MapGet("/role-templates/{id:guid}/usage", (Guid id, IHandler<GetRoleTemplateUsageQuery, IReadOnlyList<TemplateAdminDto>> h, CancellationToken ct) =>
            h.Run(new GetRoleTemplateUsageQuery(id), ct));
        g.MapGet("/permissions", (IHandler<ListPermissionsQuery, IReadOnlyList<PermissionInfo>> h, CancellationToken ct) => h.Run(new ListPermissionsQuery(), ct));
        g.MapGet("/role-templates", (IHandler<ListRoleTemplatesQuery, IReadOnlyList<RoleTemplateDto>> h, CancellationToken ct) => h.Run(new ListRoleTemplatesQuery(), ct));
        g.MapPost("/role-templates", (RoleTemplateBody b, IHandler<SaveRoleTemplateCommand, RoleTemplateDto> h, CancellationToken ct) =>
            h.Run(new SaveRoleTemplateCommand(null, b.Name, b.Description, b.Permissions), ct));
        g.MapPut("/role-templates/{id:guid}", (Guid id, RoleTemplateBody b, IHandler<SaveRoleTemplateCommand, RoleTemplateDto> h, CancellationToken ct) =>
            h.Run(new SaveRoleTemplateCommand(id, b.Name, b.Description, b.Permissions), ct));
        g.MapDelete("/role-templates/{id:guid}", (Guid id, IHandler<DeleteRoleTemplateCommand, Unit> h, CancellationToken ct) =>
            h.Run(new DeleteRoleTemplateCommand(id), ct));

        // ---- Запросы на подтверждение ----
        g.MapGet("/approval-requests", (ApprovalStatus? status, IHandler<ListApprovalsQuery, IReadOnlyList<ApprovalDto>> h, CancellationToken ct) =>
            h.Run(new ListApprovalsQuery(status), ct));
        g.MapPost("/approval-requests/{id:guid}/decision", (Guid id, DecisionBody b, IHandler<DecideApprovalCommand, Unit> h, CancellationToken ct) =>
            h.Run(new DecideApprovalCommand(id, b.Approve, b.Comment), ct));

        // ---- Настройки магазина ----
        g.MapGet("/settings", (IHandler<GetSettingsQuery, IReadOnlyList<SettingDto>> h, CancellationToken ct) => h.Run(new GetSettingsQuery(), ct));
        g.MapPut("/settings", (UpdateSettingsCommand c, IHandler<UpdateSettingsCommand, IReadOnlyList<SettingDto>> h, CancellationToken ct) => h.Run(c, ct));

        // ---- Журнал аудита ----
        g.MapGet("/audit-log", ([AsParameters] ListAuditLogQuery q, IHandler<ListAuditLogQuery, PagedResult<AuditLogDto>> h, CancellationToken ct) => h.Run(q, ct));
        g.MapGet("/audit-log/export", async ([AsParameters] ExportAuditLogQuery q, IHandler<ExportAuditLogQuery, FileDto> h, CancellationToken ct) =>
        {
            var result = await h.Handle(q, ct);
            return result.IsSuccess
                ? Results.File(result.Value!.Content, result.Value.ContentType, result.Value.FileName)
                : Http.ToProblem(result.Error!);
        });

        // ---- Уведомления сотрудника (доступны любому админу, не только супер-админу) ----
        var staff = app.MapGroup("/api/staff/notifications").WithTags("Staff").RequireAuthorization(Policies.Admin);
        staff.MapGet("/", (bool? unreadOnly, int? limit, IHandler<ListMyNotificationsQuery, NotificationsDto> h, CancellationToken ct) =>
            h.Run(new ListMyNotificationsQuery(unreadOnly ?? false, limit ?? 50), ct));
        staff.MapPost("/read", (MarkReadBody? b, IHandler<MarkNotificationsReadCommand, Unit> h, CancellationToken ct) =>
            h.Run(new MarkNotificationsReadCommand(b?.Ids), ct));
    }
}
