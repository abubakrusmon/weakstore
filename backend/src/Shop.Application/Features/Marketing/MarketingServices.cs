using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Marketing;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Marketing;

/// <summary>Дерево категорий: для проверки «товар лежит в категории или в её подкатегории».</summary>
public sealed class CategoryTree
{
    private readonly Dictionary<Guid, Guid?> _parents;
    private CategoryTree(Dictionary<Guid, Guid?> parents) => _parents = parents;

    public static async Task<CategoryTree> LoadAsync(IAppDbContext db, CancellationToken ct) =>
        new(await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.ParentId, ct));

    /// <summary>Сама категория и все её родители.</summary>
    public IReadOnlyCollection<Guid> Chain(Guid categoryId)
    {
        var result = new List<Guid>();
        Guid? current = categoryId;
        while (current is { } id && !result.Contains(id))
        {
            result.Add(id);
            current = _parents.TryGetValue(id, out var parent) ? parent : null;
        }
        return result;
    }
}

public sealed record EffectivePrice(decimal Price, decimal? OldPrice, string? PromotionName);

/// <summary>Действующие акции и расчёт цены с их учётом (берётся самая выгодная акция).</summary>
public sealed class PriceBook(IReadOnlyList<Promotion> promotions, CategoryTree tree)
{
    public EffectivePrice For(Product product, ProductVariant variant) => For(product.Id, product.CategoryId, variant);

    public EffectivePrice For(Guid productId, Guid categoryId, ProductVariant variant)
    {
        var chain = tree.Chain(categoryId);
        var best = promotions.Where(p => p.Matches(productId, chain)).OrderByDescending(p => p.Percent).FirstOrDefault();
        if (best is null) return new EffectivePrice(variant.Price, variant.OldPrice, null);
        return new EffectivePrice(best.Apply(variant.Price), variant.Price, best.Name);
    }
}

public sealed class PricingService(IAppDbContext db)
{
    public async Task<PriceBook> LoadAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var all = await db.Promotions.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct);
        return new PriceBook(all.Where(p => p.IsRunning(now)).ToList(), await CategoryTree.LoadAsync(db, ct));
    }
}

public sealed record PromoLine(Guid ProductId, Guid CategoryId, decimal LineTotal);
public sealed record PromoEvaluation(PromoCode? Promo, decimal Discount, bool FreeDelivery, string? Error);

public sealed class PromoService(IAppDbContext db)
{
    public async Task<PromoEvaluation> EvaluateAsync(string code, Guid? userId, IReadOnlyList<PromoLine> lines, CategoryTree tree, CancellationToken ct)
    {
        var promo = await db.PromoCodes.FirstOrDefaultAsync(p => p.Code == code, ct);
        if (promo is null) return new(null, 0, false, "Промокод не найден.");

        var eligible = lines.Where(l => promo.Matches(l.ProductId, tree.Chain(l.CategoryId))).Sum(l => l.LineTotal);
        var error = promo.CheckApplicable(eligible, DateTime.UtcNow);
        if (error is null && (promo.FirstOrderOnly || promo.PerUserLimit is not null))
        {
            if (userId is not { } uid) error = "Войдите в аккаунт, чтобы применить этот промокод.";
            else if (promo.FirstOrderOnly && await db.Orders.AnyAsync(o => o.UserId == uid && o.Status != OrderStatus.Cancelled, ct))
                error = "Промокод действует только на первый заказ.";
            else if (promo.PerUserLimit is { } limit && await db.PromoUsages.CountAsync(u => u.PromoCodeId == promo.Id && u.UserId == uid, ct) >= limit)
                error = "Вы уже использовали этот промокод.";
        }
        if (error is not null) return new(promo, 0, false, error);

        var discount = Math.Min(promo.CalculateDiscount(eligible), eligible);
        return new(promo, discount, promo.Type == PromoType.FreeDelivery, null);
    }
}

public sealed class BonusService(IAppDbContext db)
{
    public async Task<BonusSettings> GetSettingsAsync(CancellationToken ct) =>
        await db.BonusSettings.FirstOrDefaultAsync(s => s.Id == BonusSettings.SingletonId, ct) ?? BonusSettings.Default();

    public async Task<int> GetBalanceAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return await db.BonusTransactions
            .Where(t => t.UserId == userId && t.Remaining > 0 && (t.ExpiresAt == null || t.ExpiresAt > now))
            .SumAsync(t => t.Remaining, ct);
    }

    /// <summary>Сколько баллов реально можно списать: не больше запроса, баланса и доли от суммы к оплате.</summary>
    public static int MaxSpendable(BonusSettings settings, int balance, int requested, decimal payable)
    {
        if (!settings.IsEnabled || requested <= 0 || balance <= 0 || payable <= 0) return 0;
        var cap = (int)Math.Floor(payable * settings.MaxSpendPercent / 100m);
        return Math.Max(0, Math.Min(requested, Math.Min(balance, cap)));
    }

    public static int WillEarn(BonusSettings settings, decimal paidForGoods) =>
        settings.IsEnabled && paidForGoods > 0 ? (int)Math.Floor(paidForGoods * settings.AccrualPercent / 100m) : 0;

    /// <summary>Списывает баллы, начиная с тех, что сгорают раньше.</summary>
    public async Task SpendAsync(Guid userId, int amount, Guid? orderId, CancellationToken ct, BonusType type = BonusType.Spend, string comment = "Оплата заказа")
    {
        if (amount <= 0) return;
        var now = DateTime.UtcNow;
        var lots = (await db.BonusTransactions
                .Where(t => t.UserId == userId && t.Remaining > 0 && (t.ExpiresAt == null || t.ExpiresAt > now))
                .ToListAsync(ct))
            .OrderBy(t => t.ExpiresAt ?? DateTime.MaxValue).ThenBy(t => t.CreatedAt).ToList();

        var left = amount;
        foreach (var lot in lots)
        {
            if (left == 0) break;
            var take = Math.Min(left, lot.Remaining);
            lot.Remaining -= take;
            left -= take;
        }
        if (left > 0) throw new DomainException("Недостаточно бонусных баллов.");
        db.BonusTransactions.Add(BonusTransaction.Debit(userId, type, amount, orderId, comment));
    }

    /// <summary>Начисляет баллы за доставленный заказ (один раз).</summary>
    public async Task AccrueAsync(Order order, CancellationToken ct)
    {
        if (order.BonusAccrued > 0) return;
        var settings = await GetSettingsAsync(ct);
        var amount = WillEarn(settings, order.Subtotal - order.Discount);
        if (amount <= 0) return;
        db.BonusTransactions.Add(BonusTransaction.Credit(order.UserId, BonusType.Accrual, amount,
            DateTime.UtcNow.AddDays(settings.LifetimeDays), order.Id, $"Начисление за заказ №{order.Number}"));
        order.RecordBonusAccrued(amount);
    }

    /// <summary>Отмена или возврат заказа: списанные баллы возвращаются (с новым сроком жизни).</summary>
    public async Task RefundSpentAsync(Order order, CancellationToken ct)
    {
        if (order.BonusSpent <= 0) return;
        if (await db.BonusTransactions.AnyAsync(t => t.OrderId == order.Id && t.Type == BonusType.Refund, ct)) return;
        var settings = await GetSettingsAsync(ct);
        db.BonusTransactions.Add(BonusTransaction.Credit(order.UserId, BonusType.Refund, order.BonusSpent,
            DateTime.UtcNow.AddDays(settings.LifetimeDays), order.Id, $"Возврат баллов по заказу №{order.Number}"));
    }

    /// <summary>Возврат доставленного заказа: начисленные за него баллы аннулируются (в пределах того, что осталось).</summary>
    public async Task RevokeAccrualAsync(Order order, CancellationToken ct)
    {
        if (order.BonusAccrued <= 0) return;
        var lots = await db.BonusTransactions.Where(t => t.OrderId == order.Id && t.Type == BonusType.Accrual && t.Remaining > 0).ToListAsync(ct);
        var revoked = lots.Sum(l => l.Remaining);
        foreach (var l in lots) l.Remaining = 0;
        if (revoked > 0) db.BonusTransactions.Add(BonusTransaction.Debit(order.UserId, BonusType.Revoke, revoked, order.Id, $"Аннулирование баллов по заказу №{order.Number}"));
    }
}
