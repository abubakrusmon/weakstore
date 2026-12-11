using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Orders;

/// <summary>
/// Какие заказы доступны ограниченному админу. Зона берётся у заказа. Позиция «своя», если её склад и категория
/// товара входят в область. Видно заказ, где есть хотя бы одна своя позиция; менять заказ и видеть его деньги
/// можно, только если свои все позиции: сумму заказа нельзя поделить между складами.
/// </summary>
internal static class OrderVisibility
{
    public static Error ForeignItems => Errors.Forbidden("Заказ вне вашей области доступа (склад или категория).", "out_of_scope");

    public static bool LimitsItems(this AdminScope scope) => scope.Warehouses.Count > 0 || scope.Categories.Count > 0;

    /// <param name="whole">true — все позиции заказа должны быть своими.</param>
    public static IQueryable<Order> VisibleTo(this IQueryable<Order> orders, IAppDbContext db, AdminScope scope, bool whole = false)
    {
        var zones = scope.Zones;
        if (zones.Count > 0) orders = orders.Where(o => o.DeliveryZoneId != null && zones.Contains(o.DeliveryZoneId.Value));
        if (!scope.LimitsItems()) return orders;

        var warehouses = scope.Warehouses;
        var anyWarehouse = warehouses.Count == 0;
        var anyCategory = scope.Categories.Count == 0;
        var variants = VariantsIn(db, scope.Categories);

        return whole
            ? orders.Where(o => o.Items.Any() && !o.Items.Any(i =>
                (!anyWarehouse && !warehouses.Contains(i.WarehouseId)) || (!anyCategory && !variants.Contains(i.VariantId))))
            : orders.Where(o => o.Items.Any(i =>
                (anyWarehouse || warehouses.Contains(i.WarehouseId)) && (anyCategory || variants.Contains(i.VariantId))));
    }

    /// <summary>Проверка «своя позиция» для уже загруженных строк (выручка и топ товаров).</summary>
    public static async Task<Func<OrderItem, bool>> ItemFilterAsync(IAppDbContext db, AdminScope scope, IEnumerable<OrderItem> items, CancellationToken ct)
    {
        if (!scope.LimitsItems()) return _ => true;
        HashSet<Guid>? allowed = null;
        if (scope.Categories.Count > 0)
        {
            var ids = items.Select(i => i.VariantId).Distinct().ToList();
            allowed = (await VariantsIn(db, scope.Categories).Where(id => ids.Contains(id)).ToListAsync(ct)).ToHashSet();
        }
        return i => scope.AllowsWarehouse(i.WarehouseId) && (allowed is null || allowed.Contains(i.VariantId));
    }

    private static IQueryable<Guid> VariantsIn(IAppDbContext db, IReadOnlyList<Guid> categories) =>
        from v in db.ProductVariants
        join p in db.Products on v.ProductId equals p.Id
        where categories.Contains(p.CategoryId)
        select v.Id;
}
