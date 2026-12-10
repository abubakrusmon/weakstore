using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Shop.Application.Common;
using Shop.Application.Features.SuperAdmin;
using Shop.Domain.Access;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;

namespace Shop.UnitTests;

/// <summary>Минимальная конфигурация для сидера (без пакета Microsoft.Extensions.Configuration).</summary>
file sealed class FakeConfig(Dictionary<string, string?>? values = null) : IConfiguration, IConfigurationSection
{
    private readonly Dictionary<string, string?> _values = values ?? [];
    public string? this[string key] { get => _values.GetValueOrDefault(key); set => _values[key] = value; }
    public string Key => "";
    public string Path => "";
    public string? Value { get => null; set { } }
    public IConfigurationSection GetSection(string key) => new Section(key, _values.GetValueOrDefault(key));
    public IEnumerable<IConfigurationSection> GetChildren() => [];
    public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);

    private sealed class Section(string key, string? value) : IConfigurationSection
    {
        public string? this[string k] { get => null; set { } }
        public string Key => key;
        public string Path => key;
        public string? Value { get => value; set { } }
        public IConfigurationSection GetSection(string k) => new Section(k, null);
        public IEnumerable<IConfigurationSection> GetChildren() => [];
        public IChangeToken GetReloadToken() => new CancellationChangeToken(CancellationToken.None);
    }
}

public class PermissionRulesTests
{
    [Fact]
    public void RefundWithoutView_IsReportedAsMissing()
    {
        var missing = PermissionRules.FindMissing(new HashSet<string> { Permissions.Payments.Refund });
        Assert.Contains(missing, m => m.Missing == Permissions.Payments.View);
        Assert.Contains(missing, m => m.Missing == Permissions.Orders.View);
    }

    [Fact]
    public void ConsistentSet_HasNoMissing() =>
        Assert.Empty(PermissionRules.FindMissing(new HashSet<string> { Permissions.Orders.View, Permissions.Orders.Edit }));

    [Fact]
    public void Effective_DenyBeatsAllow_UnknownCodesDropped()
    {
        var set = PermissionRules.Effective(
            [[Permissions.Orders.View, Permissions.Orders.Edit]],
            [Permissions.Stock.View, "bogus.permission"],
            [Permissions.Orders.Edit]);
        Assert.Contains(Permissions.Orders.View, set);
        Assert.Contains(Permissions.Stock.View, set);
        Assert.DoesNotContain(Permissions.Orders.Edit, set);
        Assert.DoesNotContain("bogus.permission", set);
    }

    [Fact]
    public void EveryRule_ReferencesKnownPermissions()
    {
        foreach (var (permission, needed) in PermissionRules.Requires)
        {
            Assert.True(Permissions.IsValid(permission), permission);
            foreach (var n in needed) Assert.True(Permissions.IsValid(n), n);
        }
        foreach (var section in PermissionRules.Sections)
            foreach (var p in section.AnyOf) Assert.True(Permissions.IsValid(p), p);
    }

    [Fact]
    public void Sections_FollowPermissions()
    {
        var sections = PermissionRules.VisibleSections(new HashSet<string> { Permissions.Orders.View }, false);
        Assert.Equal(new[] { "orders" }, sections.Select(s => s.Key));
        Assert.Equal(PermissionRules.Sections.Count, PermissionRules.VisibleSections(new HashSet<string>(), true).Count);
    }

    [Fact]
    public async Task SeededRoleTemplates_SatisfyTheRules()
    {
        using var env = new Env();
        var seeder = new DbSeeder(env.Db, env.Hasher, new FakeConfig(), NullLogger<DbSeeder>.Instance);
        await seeder.SeedAsync();

        var templates = await env.Db.RoleTemplates.ToListAsync();
        Assert.NotEmpty(templates);
        foreach (var t in templates)
            Assert.Empty(PermissionRules.FindMissing(t.Permissions.ToHashSet()));
    }
}

public class AdminAccessHandlerTests
{
    private static async Task<(Env Env, User Super, User Admin)> Setup()
    {
        var env = new Env();
        var super = await env.AddUser(UserType.SuperAdmin, "boss@x.ru");
        var admin = await env.AddUser(UserType.Admin, "admin@x.ru");
        env.Current.UserId = super.Id;
        return (env, super, admin);
    }

    private static SetAdminPermissionsHandler SetPermissions(Env e) => new(e.Db, e.Current, new FakePermissions(), new AuditLogger(e.Db, e.Current));

    private static async Task<RoleTemplate> AddTemplate(Env env, string name, params string[] permissions)
    {
        var t = RoleTemplate.Create(name, null, permissions);
        env.Db.RoleTemplates.Add(t);
        await env.Db.SaveChangesAsync();
        return t;
    }

    [Fact]
    public async Task SetPermissions_RejectsInconsistentSet_AcceptsConsistent()
    {
        var (env, _, admin) = await Setup();
        using var _ = env;

        var bad = await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, null,
            [new OverrideDto(Permissions.Payments.Refund, PermissionEffect.Allow)]), default);
        Assert.Equal("permission_dependency", bad.Error!.Code);

        var good = await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, null,
        [
            new OverrideDto(Permissions.Payments.Refund, PermissionEffect.Allow),
            new OverrideDto(Permissions.Payments.View, PermissionEffect.Allow),
            new OverrideDto(Permissions.Orders.View, PermissionEffect.Allow)
        ]), default);
        Assert.True(good.IsSuccess);
    }

    [Fact]
    public async Task SetPermissions_DenyingViewBreaksDependentTemplate()
    {
        var (env, _, admin) = await Setup();
        using var _ = env;
        var t = await AddTemplate(env, "Менеджер", Permissions.Orders.View, Permissions.Orders.Edit);

        var r = await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, [t.Id],
            [new OverrideDto(Permissions.Orders.View, PermissionEffect.Deny)]), default);
        Assert.Equal("permission_dependency", r.Error!.Code);
    }

    [Fact]
    public async Task SaveRoleTemplate_ChecksDependencies_AndNotifiesAssignedAdmins()
    {
        var (env, _, admin) = await Setup();
        using var _ = env;
        var save = new SaveRoleTemplateHandler(env.Db, new FakePermissions(), new AuditLogger(env.Db, env.Current));

        var bad = await save.Handle(new SaveRoleTemplateCommand(null, "Плохой", null, [Permissions.Stock.Adjust]), default);
        Assert.Equal("permission_dependency", bad.Error!.Code);

        var ok = await save.Handle(new SaveRoleTemplateCommand(null, "Склад", null, [Permissions.Stock.View]), default);
        Assert.True(ok.IsSuccess);

        await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, [ok.Value!.Id], null), default);
        var before = await env.Db.AdminNotifications.CountAsync(n => n.UserId == admin.Id);

        await save.Handle(new SaveRoleTemplateCommand(ok.Value.Id, "Склад", null, [Permissions.Stock.View, Permissions.Stock.Adjust]), default);
        Assert.Equal(before + 1, await env.Db.AdminNotifications.CountAsync(n => n.UserId == admin.Id));
        Assert.Contains(await env.Db.AdminNotifications.ToListAsync(), n => n.Kind == "role_template_changed");
    }

    [Fact]
    public async Task Preview_ShowsSectionsSourcesAndWarnings()
    {
        var (env, _, admin) = await Setup();
        using var _ = env;
        var t = await AddTemplate(env, "Менеджер", Permissions.Orders.View, Permissions.Orders.Edit, Permissions.Orders.Cancel);
        await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, [t.Id],
        [
            new OverrideDto(Permissions.Orders.Cancel, PermissionEffect.Deny),
            new OverrideDto(Permissions.Reports.Sales, PermissionEffect.Allow)
        ]), default);

        var preview = (await new PreviewAdminHandler(env.Db).Handle(new PreviewAdminQuery(admin.Id), default)).Value!;
        Assert.Equal(new[] { "orders", "reports" }, preview.Sections.Select(s => s.Key).OrderBy(x => x));

        PreviewPermissionDto Row(string code) => preview.Permissions.Single(p => p.Code == code);
        Assert.Equal("template", Row(Permissions.Orders.Edit).Source);
        Assert.Contains("Менеджер", Row(Permissions.Orders.Edit).Templates);
        Assert.Equal("denied", Row(Permissions.Orders.Cancel).Source);
        Assert.False(Row(Permissions.Orders.Cancel).Granted);
        Assert.Equal("individual", Row(Permissions.Reports.Sales).Source);
        Assert.Equal("none", Row(Permissions.Stock.View).Source);
        Assert.True(preview.CanSignIn);
        Assert.Contains(preview.Warnings, w => w.Contains("Двухфакторная"));
    }

    [Fact]
    public async Task Preview_ForSuperAdmin_ShowsEverything_AndBlockedAdminIsFlagged()
    {
        var (env, super, admin) = await Setup();
        using var _ = env;

        var s = (await new PreviewAdminHandler(env.Db).Handle(new PreviewAdminQuery(super.Id), default)).Value!;
        Assert.All(s.Permissions, p => Assert.True(p.Granted));
        Assert.Equal(PermissionRules.Sections.Count, s.Sections.Count);

        var tracked = await env.Db.Users.SingleAsync(u => u.Id == admin.Id);
        tracked.Block();
        await env.Db.SaveChangesAsync();
        var a = (await new PreviewAdminHandler(env.Db).Handle(new PreviewAdminQuery(admin.Id), default)).Value!;
        Assert.False(a.CanSignIn);
        Assert.Equal("blocked", a.SignInBlockedReason);
        Assert.Contains(a.Warnings, w => w.Contains("ни одного права"));
    }

    [Fact]
    public async Task Preview_RejectsCustomersAndUnknown()
    {
        var (env, _, _) = await Setup();
        using var _ = env;
        var customer = await env.AddUser(UserType.Customer, "c@x.ru");
        Assert.False((await new PreviewAdminHandler(env.Db).Handle(new PreviewAdminQuery(customer.Id), default)).IsSuccess);
        Assert.False((await new PreviewAdminHandler(env.Db).Handle(new PreviewAdminQuery(Guid.NewGuid()), default)).IsSuccess);
    }

    [Fact]
    public async Task CopyPermissions_CopiesTemplatesOverridesAndRestrictions()
    {
        var (env, _, target) = await Setup();
        using var _ = env;
        var source = await env.AddUser(UserType.Admin, "source@x.ru");
        var t = await AddTemplate(env, "Менеджер", Permissions.Orders.View);

        await SetPermissions(env).Handle(new SetAdminPermissionsCommand(source.Id, [t.Id],
            [new OverrideDto(Permissions.Reports.Sales, PermissionEffect.Allow)]), default);
        await new SetAdminRestrictionsHandler(env.Db, new FakePermissions(), new AuditLogger(env.Db, env.Current)).Handle(
            new SetAdminRestrictionsCommand(source.Id, new RestrictionDto([], [], [], 5000m, 10, null, null, null, [])), default);

        var copy = new CopyAdminPermissionsHandler(env.Db, env.Current, new FakePermissions(), new AuditLogger(env.Db, env.Current));
        var r = await copy.Handle(new CopyAdminPermissionsCommand(target.Id, source.Id, true), default);

        Assert.True(r.IsSuccess);
        Assert.Equal(new[] { t.Id }, r.Value!.RoleTemplateIds);
        Assert.Contains(r.Value.Overrides, o => o.Permission == Permissions.Reports.Sales);
        Assert.Equal(5000m, r.Value.Restriction!.MaxRefundAmount);
        Assert.Contains(await env.Db.AdminNotifications.ToListAsync(), n => n.UserId == target.Id && n.Kind == "permissions_changed");
    }

    [Fact]
    public async Task CopyPermissions_RejectsSelfAndSuperAdmins()
    {
        var (env, super, admin) = await Setup();
        using var _ = env;
        var copy = new CopyAdminPermissionsHandler(env.Db, env.Current, new FakePermissions(), new AuditLogger(env.Db, env.Current));
        Assert.False((await copy.Handle(new CopyAdminPermissionsCommand(admin.Id, admin.Id, false), default)).IsSuccess);
        Assert.False((await copy.Handle(new CopyAdminPermissionsCommand(admin.Id, super.Id, false), default)).IsSuccess);
        Assert.False((await copy.Handle(new CopyAdminPermissionsCommand(super.Id, admin.Id, false), default)).IsSuccess);
    }

    [Fact]
    public async Task Notifications_AreCreatedForChanges_AndVisibleOnlyToOwner()
    {
        var (env, super, admin) = await Setup();
        using var _ = env;
        await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, null,
            [new OverrideDto(Permissions.Orders.View, PermissionEffect.Allow)]), default);
        await new BlockAdminHandler(env.Db, env.Current, new FakePermissions(), new AuditLogger(env.Db, env.Current))
            .Handle(new BlockAdminCommand(admin.Id, true), default);

        env.Current.UserId = admin.Id;
        var list = new ListMyNotificationsHandler(env.Db, env.Current);
        var mine = (await list.Handle(new ListMyNotificationsQuery(), default)).Value!;
        Assert.Equal(2, mine.Unread);
        Assert.Contains(mine.Items, n => n.Kind == "blocked");

        await new MarkNotificationsReadHandler(env.Db, env.Current).Handle(new MarkNotificationsReadCommand([mine.Items[0].Id]), default);
        Assert.Equal(1, (await list.Handle(new ListMyNotificationsQuery(), default)).Value!.Unread);

        await new MarkNotificationsReadHandler(env.Db, env.Current).Handle(new MarkNotificationsReadCommand(null), default);
        var after = (await list.Handle(new ListMyNotificationsQuery(UnreadOnly: true), default)).Value!;
        Assert.Equal(0, after.Unread);
        Assert.Empty(after.Items);

        env.Current.UserId = super.Id;
        Assert.Empty((await list.Handle(new ListMyNotificationsQuery(), default)).Value!.Items);
    }

    [Fact]
    public async Task TemplateUsage_ListsAssignedAdmins()
    {
        var (env, _, admin) = await Setup();
        using var _ = env;
        var t = await AddTemplate(env, "Менеджер", Permissions.Orders.View);
        await SetPermissions(env).Handle(new SetAdminPermissionsCommand(admin.Id, [t.Id], null), default);

        var usage = (await new GetRoleTemplateUsageHandler(env.Db).Handle(new GetRoleTemplateUsageQuery(t.Id), default)).Value!;
        Assert.Equal(new[] { admin.Id }, usage.Select(u => u.Id));
        Assert.False((await new GetRoleTemplateUsageHandler(env.Db).Handle(new GetRoleTemplateUsageQuery(Guid.NewGuid()), default)).IsSuccess);
    }

    [Fact]
    public void PermissionCatalog_GroupsByModule_WithRequirements()
    {
        var groups = new GetPermissionCatalogHandler().Handle(new GetPermissionCatalogQuery(), default).Result.Value!;
        Assert.Equal(Permissions.All.Count, groups.Sum(g => g.Items.Count));
        var refund = groups.SelectMany(g => g.Items).Single(i => i.Code == Permissions.Payments.Refund);
        Assert.Contains(Permissions.Payments.View, refund.Requires);
    }
}

public class AuditExportTests
{
    [Theory]
    [InlineData("обычный текст", "обычный текст")]
    [InlineData("a;b", "\"a;b\"")]
    [InlineData("say \"hi\"", "\"say \"\"hi\"\"\"")]
    [InlineData("line1\nline2", "\"line1\nline2\"")]
    [InlineData("=SUM(A1:A9)", "'=SUM(A1:A9)")]
    [InlineData("+7999", "'+7999")]
    [InlineData("@cmd", "'@cmd")]
    [InlineData(null, "")]
    public void Csv_EscapesValues(string? input, string expected) => Assert.Equal(expected, CsvWriter.Escape(input));

    [Fact]
    public async Task Export_ContainsFilteredRows_HasBom_AndIsItselfAudited()
    {
        using var env = new Env();
        var boss = await env.AddUser(UserType.SuperAdmin, "boss@x.ru");
        env.Current.UserId = boss.Id;
        var audit = new AuditLogger(env.Db, env.Current);
        audit.Log("superadmin.create_admin", "User", "u1", after: new { Name = "=evil()" });
        audit.Log("orders.cancel", "Order", "o1");
        await env.Db.SaveChangesAsync();

        var file = (await new ExportAuditLogHandler(env.Db, audit).Handle(
            new ExportAuditLogQuery(null, "superadmin.", null, null, null), default)).Value!;

        Assert.EndsWith(".csv", file.FileName);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, file.Content.Take(3).ToArray());
        var text = System.Text.Encoding.UTF8.GetString(file.Content);
        Assert.Contains("superadmin.create_admin", text);
        Assert.DoesNotContain("orders.cancel", text);
        Assert.DoesNotContain(";=evil", text); // формула обезврежена
        Assert.Contains(await env.Db.AuditLogs.ToListAsync(), l => l.Action == "audit.export");
    }

    [Fact]
    public async Task List_FiltersByEntityId()
    {
        using var env = new Env();
        var audit = new AuditLogger(env.Db, env.Current);
        audit.Log("a", "User", "u1");
        audit.Log("b", "User", "u2");
        await env.Db.SaveChangesAsync();

        var page = (await new ListAuditLogHandler(env.Db).Handle(new ListAuditLogQuery(null, null, "User", null, null, EntityId: "u2"), default)).Value!;
        Assert.Single(page.Items);
        Assert.Equal("b", page.Items[0].Action);
    }
}
