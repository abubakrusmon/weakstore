using Shop.Domain.Common;

namespace Shop.Domain.Access;

public enum ApprovalStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2
}

/// <summary>Запрос админа на действие сверх его лимита; решает супер-админ.</summary>
public class ApprovalRequest : Entity
{
    private ApprovalRequest() { }

    public Guid RequestedBy { get; private set; }
    public string Action { get; private set; } = default!;
    public string PayloadJson { get; private set; } = "{}";
    public ApprovalStatus Status { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public string? DecisionComment { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime? DecidedAt { get; private set; }
    /// <summary>Когда одобрение было использовано админом (одно одобрение = одно действие).</summary>
    public DateTime? ConsumedAt { get; private set; }

    public static ApprovalRequest Create(Guid requestedBy, string action, string payloadJson) =>
        new() { RequestedBy = requestedBy, Action = action, PayloadJson = payloadJson };

    public void Approve(Guid superAdminId, string? comment) => Decide(ApprovalStatus.Approved, superAdminId, comment);
    public void Reject(Guid superAdminId, string? comment) => Decide(ApprovalStatus.Rejected, superAdminId, comment);

    public void Consume()
    {
        if (Status != ApprovalStatus.Approved || ConsumedAt is not null) throw new DomainException("Одобрение недоступно.");
        ConsumedAt = DateTime.UtcNow;
    }

    private void Decide(ApprovalStatus status, Guid by, string? comment)
    {
        if (Status != ApprovalStatus.Pending) throw new DomainException("Решение по запросу уже принято.");
        Status = status;
        DecidedBy = by;
        DecisionComment = comment;
        DecidedAt = DateTime.UtcNow;
    }
}
