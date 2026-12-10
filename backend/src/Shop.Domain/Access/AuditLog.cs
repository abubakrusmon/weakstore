using Shop.Domain.Common;

namespace Shop.Domain.Access;

/// <summary>Запись журнала аудита. Только добавление, изменение и удаление не предусмотрены.</summary>
public class AuditLog : Entity
{
    private AuditLog() { }

    public Guid? UserId { get; private set; }
    public string Action { get; private set; } = default!;
    public string Entity { get; private set; } = default!;
    public string? EntityId { get; private set; }
    public string? Before { get; private set; }
    public string? After { get; private set; }
    public string? Ip { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;

    public static AuditLog Create(Guid? userId, string action, string entity, string? entityId, string? before, string? after, string? ip) =>
        new() { UserId = userId, Action = action, Entity = entity, EntityId = entityId, Before = before, After = after, Ip = ip };
}
