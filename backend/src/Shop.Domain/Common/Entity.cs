namespace Shop.Domain.Common;

public abstract class Entity
{
    public Guid Id { get; protected set; } = Guid.CreateVersion7();
}

/// <summary>Нарушение бизнес-правила домена.</summary>
public class DomainException(string message) : Exception(message);
