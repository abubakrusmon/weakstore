using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Domain.Common;
using Shop.Domain.Marketing;

namespace Shop.Application.Features.Marketing;

// ================= Бонусный счёт =================

public sealed record BonusTxDto(Guid Id, BonusType Type, int Amount, string? Comment, DateTime CreatedAt, DateTime? ExpiresAt);

public sealed record BonusAccountDto(
    int Balance, bool IsEnabled, decimal AccrualPercent, decimal MaxSpendPercent, int LifetimeDays,
    int ExpiringSoon, DateTime? ExpiringAt, IReadOnlyList<BonusTxDto> Transactions);

internal static class BonusAccountBuilder
{
    public static async Task<BonusAccountDto> BuildAsync(IAppDbContext db, Guid userId, CancellationToken ct)
    {
        var bonuses = new BonusService(db);
        var settings = await bonuses.GetSettingsAsync(ct);
        var now = DateTime.UtcNow;
        var balance = await bonuses.GetBalanceAsync(userId, ct);

        var soonLimit = now.AddDays(30);
        var soon = await db.BonusTransactions.AsNoTracking()
            .Where(t => t.UserId == userId && t.Remaining > 0 && t.ExpiresAt != null && t.ExpiresAt > now && t.ExpiresAt <= soonLimit)
            .ToListAsync(ct);

        var txs = await db.BonusTransactions.AsNoTracking().Where(t => t.UserId == userId)
            .OrderByDescending(t => t.CreatedAt).Take(50).ToListAsync(ct);

        return new BonusAccountDto(balance, settings.IsEnabled, settings.AccrualPercent, settings.MaxSpendPercent, settings.LifetimeDays,
            soon.Sum(t => t.Remaining), soon.Count == 0 ? null : soon.Min(t => t.ExpiresAt),
            txs.Select(t => new BonusTxDto(t.Id, t.Type, t.Amount, t.Comment, t.CreatedAt, t.ExpiresAt)).ToList());
    }
}

public sealed record GetMyBonusesQuery;

public sealed class GetMyBonusesHandler(IAppDbContext db, ICurrentUser current) : IHandler<GetMyBonusesQuery, BonusAccountDto>
{
    public async Task<Result<BonusAccountDto>> Handle(GetMyBonusesQuery q, CancellationToken ct) =>
        current.UserId is { } uid ? await BonusAccountBuilder.BuildAsync(db, uid, ct) : Errors.Unauthorized();
}

public sealed record GetUserBonusesQuery(Guid UserId);

public sealed class GetUserBonusesHandler(IAppDbContext db) : IHandler<GetUserBonusesQuery, BonusAccountDto>
{
    public async Task<Result<BonusAccountDto>> Handle(GetUserBonusesQuery q, CancellationToken ct) =>
        await db.Users.AnyAsync(u => u.Id == q.UserId, ct)
            ? await BonusAccountBuilder.BuildAsync(db, q.UserId, ct)
            : Errors.NotFound("Покупатель не найден.");
}

public sealed record BonusSettingsDto(bool IsEnabled, decimal AccrualPercent, decimal MaxSpendPercent, int LifetimeDays);

public sealed record GetBonusSettingsQuery;

public sealed class GetBonusSettingsHandler(IAppDbContext db) : IHandler<GetBonusSettingsQuery, BonusSettingsDto>
{
    public async Task<Result<BonusSettingsDto>> Handle(GetBonusSettingsQuery q, CancellationToken ct)
    {
        var s = await new BonusService(db).GetSettingsAsync(ct);
        return new BonusSettingsDto(s.IsEnabled, s.AccrualPercent, s.MaxSpendPercent, s.LifetimeDays);
    }
}

public sealed record UpdateBonusSettingsCommand(bool IsEnabled, decimal AccrualPercent, decimal MaxSpendPercent, int LifetimeDays);

public sealed class UpdateBonusSettingsHandler(IAppDbContext db, IAuditLogger audit) : IHandler<UpdateBonusSettingsCommand, BonusSettingsDto>
{
    public async Task<Result<BonusSettingsDto>> Handle(UpdateBonusSettingsCommand c, CancellationToken ct)
    {
        var s = await db.BonusSettings.FirstOrDefaultAsync(x => x.Id == BonusSettings.SingletonId, ct);
        if (s is null) { s = BonusSettings.Default(); db.BonusSettings.Add(s); }
        var before = new { s.IsEnabled, s.AccrualPercent, s.MaxSpendPercent, s.LifetimeDays };
        try { s.Update(c.IsEnabled, c.AccrualPercent, c.MaxSpendPercent, c.LifetimeDays); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        audit.Log("marketing.update_bonus_settings", "BonusSettings", s.Id.ToString(), before, c);
        await db.SaveChangesAsync(ct);
        return new BonusSettingsDto(s.IsEnabled, s.AccrualPercent, s.MaxSpendPercent, s.LifetimeDays);
    }
}

/// <summary>Ручная корректировка баланса: «+» начисляет (со сроком жизни), «−» списывает.</summary>
public sealed record AdjustBonusCommand(Guid UserId, int Amount, string Comment);

public sealed class AdjustBonusHandler(IAppDbContext db, IAuditLogger audit) : IHandler<AdjustBonusCommand, BonusAccountDto>
{
    public async Task<Result<BonusAccountDto>> Handle(AdjustBonusCommand c, CancellationToken ct)
    {
        if (c.Amount == 0) return Errors.Validation("Укажите количество баллов.");
        if (Math.Abs(c.Amount) > 100_000) return Errors.Validation("Слишком большая корректировка.");
        if (string.IsNullOrWhiteSpace(c.Comment)) return Errors.Validation("Укажите причину корректировки.");
        if (!await db.Users.AnyAsync(u => u.Id == c.UserId, ct)) return Errors.NotFound("Покупатель не найден.");

        var bonuses = new BonusService(db);
        if (c.Amount > 0)
        {
            var settings = await bonuses.GetSettingsAsync(ct);
            db.BonusTransactions.Add(BonusTransaction.Credit(c.UserId, BonusType.Adjust, c.Amount, DateTime.UtcNow.AddDays(settings.LifetimeDays), null, c.Comment.Trim()));
        }
        else
        {
            var balance = await bonuses.GetBalanceAsync(c.UserId, ct);
            if (-c.Amount > balance) return Errors.Conflict($"На счёте только {balance} баллов.", "not_enough_bonus");
            await bonuses.SpendAsync(c.UserId, -c.Amount, null, ct, BonusType.Adjust, c.Comment.Trim());
        }
        audit.Log("marketing.adjust_bonus", "User", c.UserId.ToString(), after: new { c.Amount, c.Comment });
        await db.SaveChangesAsync(ct);
        return await BonusAccountBuilder.BuildAsync(db, c.UserId, ct);
    }
}

// ================= Акции (скидки на цены) =================

public sealed record PromotionDto(Guid Id, string Name, decimal Percent, DateTime? StartsAt, DateTime? EndsAt, bool IsActive, bool IsRunning,
    IReadOnlyList<Guid> CategoryIds, IReadOnlyList<Guid> ProductIds);

internal static class PromotionMapper
{
    public static PromotionDto ToDto(Promotion p) =>
        new(p.Id, p.Name, p.Percent, p.StartsAt, p.EndsAt, p.IsActive, p.IsRunning(DateTime.UtcNow), p.CategoryIds, p.ProductIds);
}

public sealed record ListPromotionsQuery;

public sealed class ListPromotionsHandler(IAppDbContext db) : IHandler<ListPromotionsQuery, IReadOnlyList<PromotionDto>>
{
    public async Task<Result<IReadOnlyList<PromotionDto>>> Handle(ListPromotionsQuery q, CancellationToken ct)
    {
        var all = await db.Promotions.AsNoTracking().ToListAsync(ct);
        IReadOnlyList<PromotionDto> list = all.OrderByDescending(p => p.IsRunning(DateTime.UtcNow)).ThenBy(p => p.Name).Select(PromotionMapper.ToDto).ToList();
        return Result<IReadOnlyList<PromotionDto>>.Success(list);
    }
}

/// <summary>Область админа: ограниченный по категориям не может менять цены вне своих категорий.</summary>
internal static class DiscountScope
{
    public static async Task<Error?> CheckAsync(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
        decimal percent, IReadOnlyCollection<Guid> categoryIds, IReadOnlyCollection<Guid> productIds, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();
        var snapshot = await permissions.GetAsync(uid, ct);
        if (snapshot is { IsSuperAdmin: false, Restriction.MaxDiscountPercent: { } max } && percent > max)
            return Errors.Forbidden($"Ваш лимит скидки — {max}%. Обратитесь к супер-админу.", "discount_limit_exceeded");

        var allowed = await Admin.Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is null) return null;
        if (categoryIds.Count == 0 && productIds.Count == 0)
            return Errors.Forbidden("Скидка на весь каталог вам недоступна: выберите свои категории или товары.", "out_of_scope");
        var productCategories = await db.Products.AsNoTracking().Where(p => productIds.Contains(p.Id)).Select(p => p.CategoryId).ToListAsync(ct);
        return categoryIds.Concat(productCategories).All(allowed.Contains)
            ? null
            : Errors.Forbidden("Скидка выходит за пределы ваших категорий.", "out_of_scope");
    }
}

public sealed record GetPromotionQuery(Guid Id);

public sealed class GetPromotionHandler(IAppDbContext db) : IHandler<GetPromotionQuery, PromotionDto>
{
    public async Task<Result<PromotionDto>> Handle(GetPromotionQuery q, CancellationToken ct)
    {
        var p = await db.Promotions.AsNoTracking().FirstOrDefaultAsync(x => x.Id == q.Id, ct);
        return p is null ? Errors.NotFound("Скидка не найдена.") : PromotionMapper.ToDto(p);
    }
}

public sealed record UpdatePromotionCommand(Guid Id, string Name, decimal Percent, DateTime? StartsAt, DateTime? EndsAt,
    IReadOnlyList<Guid>? CategoryIds, IReadOnlyList<Guid>? ProductIds, bool IsActive);

public sealed class UpdatePromotionHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<UpdatePromotionCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> Handle(UpdatePromotionCommand c, CancellationToken ct)
    {
        var p = await db.Promotions.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (p is null) return Errors.NotFound("Скидка не найдена.");
        // Проверяется и прежняя область, и новая: нельзя ни забрать чужую скидку, ни вынести свою за свои пределы.
        var error = await DiscountScope.CheckAsync(db, permissions, current, p.Percent, p.CategoryIds, p.ProductIds, ct)
                    ?? await DiscountScope.CheckAsync(db, permissions, current, c.Percent, c.CategoryIds ?? [], c.ProductIds ?? [], ct);
        if (error is not null) return error;

        var before = new { p.Name, p.Percent, p.StartsAt, p.EndsAt, p.IsActive };
        try { p.Update(c.Name, c.Percent, c.StartsAt, c.EndsAt, c.CategoryIds, c.ProductIds, c.IsActive); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        audit.Log("marketing.update_promotion", "Promotion", p.Id.ToString(), before, new { p.Name, p.Percent, p.StartsAt, p.EndsAt, p.IsActive });
        await db.SaveChangesAsync(ct);
        return PromotionMapper.ToDto(p);
    }
}

public sealed record DeletePromotionCommand(Guid Id);

public sealed class DeletePromotionHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<DeletePromotionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeletePromotionCommand c, CancellationToken ct)
    {
        var p = await db.Promotions.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (p is null) return Errors.NotFound("Скидка не найдена.");
        if (await DiscountScope.CheckAsync(db, permissions, current, p.Percent, p.CategoryIds, p.ProductIds, ct) is { } error) return error;
        db.Promotions.Remove(p);
        audit.Log("marketing.delete_promotion", "Promotion", p.Id.ToString(), new { p.Name, p.Percent });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record CreatePromotionCommand(string Name, decimal Percent, DateTime? StartsAt, DateTime? EndsAt,
    IReadOnlyList<Guid>? CategoryIds, IReadOnlyList<Guid>? ProductIds);

public sealed class CreatePromotionHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<CreatePromotionCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> Handle(CreatePromotionCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();

        if (await DiscountScope.CheckAsync(db, permissions, current, c.Percent, c.CategoryIds ?? [], c.ProductIds ?? [], ct) is { } denied)
            return denied;

        try
        {
            var promotion = Promotion.Create(c.Name, c.Percent, c.StartsAt, c.EndsAt, c.CategoryIds, c.ProductIds, uid);
            db.Promotions.Add(promotion);
            audit.Log("marketing.create_promotion", "Promotion", promotion.Id.ToString(), after: new { promotion.Name, promotion.Percent });
            await db.SaveChangesAsync(ct);
            return PromotionMapper.ToDto(promotion);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record SetPromotionActiveCommand(Guid Id, bool Active);

public sealed class SetPromotionActiveHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<SetPromotionActiveCommand, PromotionDto>
{
    public async Task<Result<PromotionDto>> Handle(SetPromotionActiveCommand c, CancellationToken ct)
    {
        var p = await db.Promotions.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (p is null) return Errors.NotFound("Акция не найдена.");
        if (await DiscountScope.CheckAsync(db, permissions, current, p.Percent, p.CategoryIds, p.ProductIds, ct) is { } denied) return denied;
        p.SetActive(c.Active);
        audit.Log(c.Active ? "marketing.enable_promotion" : "marketing.disable_promotion", "Promotion", p.Id.ToString());
        await db.SaveChangesAsync(ct);
        return PromotionMapper.ToDto(p);
    }
}

// ================= Баннеры =================

public sealed record BannerDto(Guid Id, string Title, string ImageUrl, string? LinkUrl, int SortOrder, bool IsActive, DateTime? StartsAt, DateTime? EndsAt);

internal static class BannerMapper
{
    public static BannerDto ToDto(Banner b) => new(b.Id, b.Title, b.ImageUrl, b.LinkUrl, b.SortOrder, b.IsActive, b.StartsAt, b.EndsAt);
}

public sealed record ListBannersQuery;

public sealed class ListBannersHandler(IAppDbContext db) : IHandler<ListBannersQuery, IReadOnlyList<BannerDto>>
{
    public async Task<Result<IReadOnlyList<BannerDto>>> Handle(ListBannersQuery q, CancellationToken ct)
    {
        var all = await db.Banners.AsNoTracking().ToListAsync(ct);
        IReadOnlyList<BannerDto> list = all.OrderBy(b => b.SortOrder).Select(BannerMapper.ToDto).ToList();
        return Result<IReadOnlyList<BannerDto>>.Success(list);
    }
}

/// <summary>Публичный список: только включённые баннеры, у которых идёт период показа.</summary>
public sealed record ListStoreBannersQuery;

public sealed class ListStoreBannersHandler(IAppDbContext db) : IHandler<ListStoreBannersQuery, IReadOnlyList<BannerDto>>
{
    public async Task<Result<IReadOnlyList<BannerDto>>> Handle(ListStoreBannersQuery q, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var all = await db.Banners.AsNoTracking().Where(b => b.IsActive).ToListAsync(ct);
        IReadOnlyList<BannerDto> list = all.Where(b => b.IsShown(now)).OrderBy(b => b.SortOrder).Select(BannerMapper.ToDto).ToList();
        return Result<IReadOnlyList<BannerDto>>.Success(list);
    }
}

public sealed record SaveBannerCommand(Guid? Id, string Title, string ImageUrl, string? LinkUrl, int SortOrder, DateTime? StartsAt, DateTime? EndsAt, bool IsActive = true);

public sealed class SaveBannerHandler(IAppDbContext db, IAuditLogger audit) : IHandler<SaveBannerCommand, BannerDto>
{
    public async Task<Result<BannerDto>> Handle(SaveBannerCommand c, CancellationToken ct)
    {
        try
        {
            Banner banner;
            if (c.Id is { } id)
            {
                var existing = await db.Banners.FirstOrDefaultAsync(b => b.Id == id, ct);
                if (existing is null) return Errors.NotFound("Баннер не найден.");
                banner = existing;
                banner.Update(c.Title, c.ImageUrl, c.LinkUrl, c.SortOrder, c.StartsAt, c.EndsAt, c.IsActive);
            }
            else
            {
                banner = Banner.Create(c.Title, c.ImageUrl, c.LinkUrl, c.SortOrder, c.StartsAt, c.EndsAt);
                if (!c.IsActive) banner.Update(c.Title, c.ImageUrl, c.LinkUrl, c.SortOrder, c.StartsAt, c.EndsAt, false);
                db.Banners.Add(banner);
            }
            audit.Log("marketing.save_banner", "Banner", banner.Id.ToString(), after: new { banner.Title, banner.IsActive });
            await db.SaveChangesAsync(ct);
            return BannerMapper.ToDto(banner);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeleteBannerCommand(Guid Id);

public sealed class DeleteBannerHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeleteBannerCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteBannerCommand c, CancellationToken ct)
    {
        var banner = await db.Banners.FirstOrDefaultAsync(b => b.Id == c.Id, ct);
        if (banner is null) return Errors.NotFound("Баннер не найден.");
        db.Banners.Remove(banner);
        audit.Log("marketing.delete_banner", "Banner", banner.Id.ToString(), before: new { banner.Title });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ================= Подборки товаров =================

public sealed record CollectionDto(Guid Id, string Title, string Slug, string? Description, int SortOrder, bool IsActive, IReadOnlyList<Guid> ProductIds);
public sealed record StoreCollectionDto(string Title, string Slug, string? Description, IReadOnlyList<ProductCardDto> Products);

internal static class CollectionMapper
{
    public static CollectionDto ToDto(Collection c) => new(c.Id, c.Title, c.Slug, c.Description, c.SortOrder, c.IsActive, c.ProductIds);
}

public sealed record ListCollectionsQuery;

public sealed class ListCollectionsHandler(IAppDbContext db) : IHandler<ListCollectionsQuery, IReadOnlyList<CollectionDto>>
{
    public async Task<Result<IReadOnlyList<CollectionDto>>> Handle(ListCollectionsQuery q, CancellationToken ct)
    {
        var all = await db.Collections.AsNoTracking().ToListAsync(ct);
        IReadOnlyList<CollectionDto> list = all.OrderBy(c => c.SortOrder).Select(CollectionMapper.ToDto).ToList();
        return Result<IReadOnlyList<CollectionDto>>.Success(list);
    }
}

public sealed record SaveCollectionCommand(Guid? Id, string Title, string Slug, string? Description, int SortOrder, IReadOnlyList<Guid>? ProductIds, bool IsActive = true);

public sealed class SaveCollectionHandler(IAppDbContext db, IAuditLogger audit) : IHandler<SaveCollectionCommand, CollectionDto>
{
    public async Task<Result<CollectionDto>> Handle(SaveCollectionCommand c, CancellationToken ct)
    {
        var slug = c.Slug?.Trim().ToLowerInvariant() ?? "";
        if (await db.Collections.AnyAsync(x => x.Slug == slug && x.Id != (c.Id ?? Guid.Empty), ct)) return Errors.Conflict("Подборка с таким slug уже есть.");
        try
        {
            Collection col;
            if (c.Id is { } id)
            {
                var existing = await db.Collections.FirstOrDefaultAsync(x => x.Id == id, ct);
                if (existing is null) return Errors.NotFound("Подборка не найдена.");
                col = existing;
                col.Update(c.Title, slug, c.Description, c.SortOrder, c.ProductIds ?? [], c.IsActive);
            }
            else
            {
                col = Collection.Create(c.Title, slug, c.Description, c.SortOrder, c.ProductIds ?? []);
                if (!c.IsActive) col.Update(c.Title, slug, c.Description, c.SortOrder, c.ProductIds ?? [], false);
                db.Collections.Add(col);
            }
            audit.Log("marketing.save_collection", "Collection", col.Id.ToString(), after: new { col.Title, col.Slug, Count = col.ProductIds.Count });
            await db.SaveChangesAsync(ct);
            return CollectionMapper.ToDto(col);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeleteCollectionCommand(Guid Id);

public sealed class DeleteCollectionHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeleteCollectionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteCollectionCommand c, CancellationToken ct)
    {
        var col = await db.Collections.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (col is null) return Errors.NotFound("Подборка не найдена.");
        db.Collections.Remove(col);
        audit.Log("marketing.delete_collection", "Collection", col.Id.ToString(), before: new { col.Title });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record ListStoreCollectionsQuery;

public sealed class ListStoreCollectionsHandler(IAppDbContext db, CartService carts) : IHandler<ListStoreCollectionsQuery, IReadOnlyList<StoreCollectionDto>>
{
    public async Task<Result<IReadOnlyList<StoreCollectionDto>>> Handle(ListStoreCollectionsQuery q, CancellationToken ct)
    {
        var all = (await db.Collections.AsNoTracking().Where(c => c.IsActive).ToListAsync(ct)).OrderBy(c => c.SortOrder).ToList();
        var result = new List<StoreCollectionDto>();
        foreach (var c in all)
        {
            var cards = await ProductCards.BuildAsync(db, carts, c.ProductIds.Take(12).ToList(), ct);
            if (cards.Count > 0) result.Add(new StoreCollectionDto(c.Title, c.Slug, c.Description, cards));
        }
        return Result<IReadOnlyList<StoreCollectionDto>>.Success(result);
    }
}

public sealed record GetStoreCollectionQuery(string Slug);

public sealed class GetStoreCollectionHandler(IAppDbContext db, CartService carts) : IHandler<GetStoreCollectionQuery, StoreCollectionDto>
{
    public async Task<Result<StoreCollectionDto>> Handle(GetStoreCollectionQuery q, CancellationToken ct)
    {
        var slug = q.Slug.Trim().ToLowerInvariant();
        var c = await db.Collections.AsNoTracking().FirstOrDefaultAsync(x => x.Slug == slug && x.IsActive, ct);
        if (c is null) return Errors.NotFound("Подборка не найдена.");
        return new StoreCollectionDto(c.Title, c.Slug, c.Description, await ProductCards.BuildAsync(db, carts, c.ProductIds, ct));
    }
}

// ================= Брошенные корзины =================

public sealed record AbandonedCartDto(Guid CartId, Guid UserId, string UserName, int ItemsCount, decimal Total, DateTime UpdatedAt);

public sealed record ListAbandonedCartsQuery(int Hours = 24, int Page = 1, int PageSize = 50);

public sealed class ListAbandonedCartsHandler(IAppDbContext db) : IHandler<ListAbandonedCartsQuery, PagedResult<AbandonedCartDto>>
{
    public async Task<Result<PagedResult<AbandonedCartDto>>> Handle(ListAbandonedCartsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var border = DateTime.UtcNow.AddHours(-Math.Clamp(q.Hours, 1, 24 * 30));

        var query = db.Carts.AsNoTracking().Where(c => c.UserId != null && c.UpdatedAt < border && c.Items.Any());
        var total = await query.CountAsync(ct);
        var carts = await query.Include(c => c.Items).OrderByDescending(c => c.UpdatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);

        var userIds = carts.Select(c => c.UserId!.Value).ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        var variantIds = carts.SelectMany(c => c.Items).Select(i => i.VariantId).Distinct().ToList();
        var prices = await db.ProductVariants.AsNoTracking().Where(v => variantIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, v => v.Price, ct);

        var items = carts.Select(c => new AbandonedCartDto(c.Id, c.UserId!.Value, names.GetValueOrDefault(c.UserId!.Value) ?? "—",
            c.Items.Sum(i => i.Quantity), c.Items.Sum(i => prices.GetValueOrDefault(i.VariantId) * i.Quantity), c.UpdatedAt)).ToList();
        return new PagedResult<AbandonedCartDto>(items, total, page, size);
    }
}
