using Shop.Domain.Common;

namespace Shop.Domain.Access;

/// <summary>Шаблон роли: именованный набор прав (например, «Менеджер заказов»).</summary>
public class RoleTemplate : Entity
{
    private RoleTemplate() { }

    public string Name { get; private set; } = default!;
    public string? Description { get; private set; }
    public bool IsSystem { get; private set; }
    public List<string> Permissions { get; private set; } = [];

    public static RoleTemplate Create(string name, string? description, IEnumerable<string> permissions, bool isSystem = false)
    {
        var t = new RoleTemplate { IsSystem = isSystem };
        t.Update(name, description, permissions);
        return t;
    }

    public void Update(string name, string? description, IEnumerable<string> permissions)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new DomainException("Название шаблона не может быть пустым.");
        var list = permissions.Distinct().ToList();
        var unknown = list.FirstOrDefault(p => !Access.Permissions.IsValid(p));
        if (unknown is not null) throw new DomainException($"Неизвестное право: {unknown}");

        Name = name.Trim();
        Description = description?.Trim();
        Permissions = list;
    }
}

public class UserRoleTemplate
{
    public Guid UserId { get; set; }
    public Guid RoleTemplateId { get; set; }
    public RoleTemplate RoleTemplate { get; set; } = default!;
}

public enum PermissionEffect
{
    Allow = 0,
    Deny = 1
}

/// <summary>Индивидуальное разрешение или запрет поверх шаблонов. Запрет сильнее разрешения.</summary>
public class UserPermissionOverride
{
    public Guid UserId { get; set; }
    public string PermissionCode { get; set; } = default!;
    public PermissionEffect Effect { get; set; }
    public Guid GrantedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
