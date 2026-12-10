using Shop.Domain.Common;

namespace Shop.Domain.Access;

/// <summary>Уведомление сотруднику внутри панели (например, «вам изменили права»).</summary>
public class AdminNotification : Entity
{
    private AdminNotification() { }

    public Guid UserId { get; private set; }
    /// <summary>Тип: permissions_changed, restrictions_changed, blocked, unblocked, password_reset, two_factor_reset, role_template_changed.</summary>
    public string Kind { get; private set; } = default!;
    public string Title { get; private set; } = default!;
    public string Text { get; private set; } = default!;
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? ReadAt { get; private set; }

    public static AdminNotification Create(Guid userId, string kind, string title, string text) =>
        new() { UserId = userId, Kind = kind, Title = title, Text = text };

    public bool IsRead => ReadAt is not null;
    public void MarkRead() => ReadAt ??= DateTime.UtcNow;
}
