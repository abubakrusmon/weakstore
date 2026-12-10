using Shop.Domain.Access;

namespace Shop.Application.Common;

/// <summary>Область данных админа. Пустой список — ограничения нет. Супер-админа ограничения не касаются.</summary>
public sealed record AdminScope(IReadOnlyList<Guid> Warehouses, IReadOnlyList<Guid> Zones, IReadOnlyList<Guid> Categories)
{
    public static readonly AdminScope Unlimited = new([], [], []);

    public bool AllowsWarehouse(Guid id) => Warehouses.Count == 0 || Warehouses.Contains(id);
    public bool AllowsZone(Guid? id) => Zones.Count == 0 || (id is { } z && Zones.Contains(z));

    public static Error ForeignWarehouse => Errors.Forbidden("Этот склад вне вашей области доступа.", "out_of_scope");
    public static Error ForeignZone => Errors.Forbidden("Эта зона вне вашей области доступа.", "out_of_zone");

    public static async Task<AdminScope> GetAsync(IPermissionService permissions, ICurrentUser current, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Unlimited;
        var snapshot = await permissions.GetAsync(id, ct);
        return snapshot is { IsSuperAdmin: false, Restriction: { } r } ? new AdminScope(r.WarehouseIds, r.ZoneIds, r.CategoryIds) : Unlimited;
    }
}
