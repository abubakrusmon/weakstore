namespace Shop.Domain.Access;

/// <summary>Раздел бокового меню админки и права, при наличии любого из которых он виден.</summary>
public sealed record SectionRule(string Key, string Title, IReadOnlyList<string> AnyOf);

/// <summary>Правила между правами: зависимости («чтобы менять заказы, нужно их видеть») и итоговый набор.</summary>
public static class PermissionRules
{
    /// <summary>Право → права, без которых оно не имеет смысла.</summary>
    public static readonly IReadOnlyDictionary<string, string[]> Requires = new Dictionary<string, string[]>
    {
        [Permissions.Orders.Edit] = [Permissions.Orders.View],
        [Permissions.Orders.Cancel] = [Permissions.Orders.View],
        [Permissions.Orders.AssignCourier] = [Permissions.Orders.View],
        [Permissions.Orders.ChangeStatusManual] = [Permissions.Orders.View],
        [Permissions.Payments.Refund] = [Permissions.Payments.View, Permissions.Orders.View],
        [Permissions.Payments.ChangeStatusManual] = [Permissions.Payments.View, Permissions.Orders.View],
        [Permissions.Products.Create] = [Permissions.Products.View],
        [Permissions.Products.Edit] = [Permissions.Products.View],
        [Permissions.Products.Delete] = [Permissions.Products.View],
        [Permissions.Products.Import] = [Permissions.Products.View],
        [Permissions.Products.ManageCategories] = [Permissions.Products.View],
        [Permissions.Products.EditPrices] = [Permissions.Products.View],
        [Permissions.Stock.Adjust] = [Permissions.Stock.View],
        [Permissions.Stock.Inventory] = [Permissions.Stock.View],
        [Permissions.Couriers.Manage] = [Permissions.Couriers.View],
        [Permissions.Couriers.Tariffs] = [Permissions.Couriers.View],
        [Permissions.Couriers.Payouts] = [Permissions.Couriers.View],
        [Permissions.Couriers.Chat] = [Permissions.Couriers.View],
        [Permissions.Customers.Block] = [Permissions.Customers.View],
        [Permissions.Customers.ViewPersonalData] = [Permissions.Customers.View],
    };

    public static readonly IReadOnlyList<SectionRule> Sections =
    [
        new("orders", "Заказы", [Permissions.Orders.View]),
        new("payments", "Платежи", [Permissions.Payments.View]),
        new("catalog", "Каталог", [Permissions.Products.View, Permissions.Products.ManageCategories]),
        new("stock", "Склад", [Permissions.Stock.View]),
        new("delivery", "Зоны и слоты доставки", [Permissions.Delivery.ManageZones, Permissions.Delivery.ManageSlots]),
        new("couriers", "Курьеры", [Permissions.Couriers.View]),
        new("marketing", "Маркетинг", [Permissions.Marketing.ManagePromo, Permissions.Marketing.ManageDiscounts,
            Permissions.Marketing.ManageBonuses, Permissions.Marketing.ManageBanners]),
        new("customers", "Покупатели", [Permissions.Customers.View]),
        new("content", "Контент", [Permissions.Content.ModerateReviews, Permissions.Content.ManagePages,
            Permissions.Content.ManageTemplates]),
        new("reports", "Отчёты", [Permissions.Reports.Sales, Permissions.Reports.Delivery, Permissions.Reports.Finance, Permissions.Reports.Export]),
    ];

    /// <summary>Итог: объединение шаблонов и разрешений минус запреты (запрет сильнее). Неизвестные коды отбрасываются.</summary>
    public static HashSet<string> Effective(IEnumerable<IEnumerable<string>> templates,
        IEnumerable<string> allow, IEnumerable<string> deny)
    {
        var set = new HashSet<string>();
        foreach (var t in templates) foreach (var p in t) set.Add(p);
        foreach (var p in allow) set.Add(p);
        foreach (var p in deny) set.Remove(p);
        set.RemoveWhere(p => !Permissions.IsValid(p));
        return set;
    }

    /// <summary>Пары «право → чего не хватает» для итогового набора. Пустой список — набор согласован.</summary>
    public static List<(string Permission, string Missing)> FindMissing(IReadOnlySet<string> effective)
    {
        var result = new List<(string, string)>();
        foreach (var p in effective.OrderBy(x => x, StringComparer.Ordinal))
        {
            if (!Requires.TryGetValue(p, out var needed)) continue;
            foreach (var n in needed.Where(n => !effective.Contains(n))) result.Add((p, n));
        }
        return result;
    }

    public static string DescribeMissing(IEnumerable<(string Permission, string Missing)> missing)
    {
        var first = missing.First();
        string Name(string code) => Permissions.All.FirstOrDefault(p => p.Code == code)?.Description ?? code;
        return $"Право «{Name(first.Permission)}» требует права «{Name(first.Missing)}».";
    }

    public static IReadOnlyList<SectionRule> VisibleSections(IReadOnlySet<string> effective, bool isSuperAdmin) =>
        Sections.Where(s => isSuperAdmin || s.AnyOf.Any(effective.Contains)).ToList();
}
