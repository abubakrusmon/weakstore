using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Catalog;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Marketing;

namespace Shop.Application.Features.Admin;

internal static class Scope
{
    /// <summary>Админ ограничен по категориям? Возвращает null, если ограничений нет.</summary>
    public static async Task<IReadOnlyList<Guid>?> AllowedCategoriesAsync(IPermissionService permissions, ICurrentUser current, CancellationToken ct)
    {
        if (current.UserId is not { } id) return [];
        var snapshot = await permissions.GetAsync(id, ct);
        if (snapshot is null) return [];
        if (snapshot.IsSuperAdmin || snapshot.Restriction is null || snapshot.Restriction.CategoryIds.Count == 0) return null;
        return snapshot.Restriction.CategoryIds;
    }
}

// ---------- Категории ----------

public sealed record SaveCategoryCommand(Guid? Id, Guid? ParentId, string Name, string Slug, int SortOrder);

public sealed class SaveCategoryHandler(IAppDbContext db, IAuditLogger audit) : IHandler<SaveCategoryCommand, CategoryDto>
{
    public async Task<Result<CategoryDto>> Handle(SaveCategoryCommand c, CancellationToken ct)
    {
        try
        {
            var slug = c.Slug?.Trim().ToLowerInvariant() ?? "";
            if (await db.Categories.AnyAsync(x => x.Slug == slug && x.Id != c.Id, ct)) return Errors.Conflict("Категория с таким slug уже есть.");
            if (c.ParentId is { } p && !await db.Categories.AnyAsync(x => x.Id == p, ct)) return Errors.NotFound("Родительская категория не найдена.");

            Category category;
            if (c.Id is { } id)
            {
                category = await db.Categories.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException();
                var before = new { category.Name, category.Slug, category.ParentId, category.SortOrder };

                // Перенос: новый родитель не должен быть самой категорией или её потомком (иначе получится цикл).
                if (c.ParentId is { } newParent && newParent != category.ParentId)
                {
                    var subtree = await CatalogQueries.CategoryTreeAsync(db, category.Id, ct);
                    if (subtree.Contains(newParent)) return Errors.Validation("Нельзя перенести категорию внутрь самой себя или своей подкатегории.", "category_cycle");
                }

                category.Update(c.Name, slug, c.SortOrder);
                category.MoveTo(c.ParentId);
                audit.Log("catalog.update_category", "Category", category.Id.ToString(), before, new { category.Name, category.Slug, category.ParentId, category.SortOrder });
            }
            else
            {
                category = Category.Create(c.Name, slug, c.ParentId, c.SortOrder);
                db.Categories.Add(category);
                audit.Log("catalog.create_category", "Category", category.Id.ToString(), after: new { category.Name, category.Slug });
            }

            await db.SaveChangesAsync(ct);
            return new CategoryDto(category.Id, category.ParentId, category.Name, category.Slug, category.SortOrder);
        }
        catch (KeyNotFoundException) { return Errors.NotFound("Категория не найдена."); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeleteCategoryCommand(Guid Id);

/// <summary>Удалить можно только пустую категорию: без подкатегорий и товаров (товары не теряем молча).</summary>
public sealed class DeleteCategoryHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeleteCategoryCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteCategoryCommand c, CancellationToken ct)
    {
        var category = await db.Categories.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (category is null) return Errors.NotFound("Категория не найдена.");
        if (await db.Categories.AnyAsync(x => x.ParentId == c.Id, ct)) return Errors.Conflict("Сначала перенесите или удалите подкатегории.", "category_has_children");
        if (await db.Products.AnyAsync(x => x.CategoryId == c.Id, ct)) return Errors.Conflict("В категории есть товары: перенесите их в другую категорию.", "category_has_products");

        var defs = await db.AttributeDefinitions.Where(d => d.CategoryId == c.Id).ToListAsync(ct);
        var defIds = defs.Select(d => d.Id).ToList();
        db.ProductAttributeValues.RemoveRange(await db.ProductAttributeValues.Where(v => defIds.Contains(v.AttributeId)).ToListAsync(ct));
        db.AttributeDefinitions.RemoveRange(defs);
        db.Categories.Remove(category);
        audit.Log("catalog.delete_category", "Category", category.Id.ToString(), new { category.Name, category.Slug });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Товары ----------

public sealed record AdminVariantDto(Guid Id, string Sku, string Name, decimal Price, decimal? OldPrice, bool IsActive, int Quantity, int Reserved,
    int WeightGrams = 0, IReadOnlyDictionary<string, string>? Options = null);

public sealed record AdminProductDto(
    Guid Id, Guid CategoryId, Guid? BrandId, string Name, string Slug, string? Description,
    IReadOnlyList<string> Images, ProductStatus Status, IReadOnlyList<AdminVariantDto> Variants,
    int WarrantyMonths = 0, IReadOnlyList<string>? PackageContents = null, IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>Значения характеристик товара (код → значение) с проверкой по характеристикам категории и её предков.</summary>
internal static class AttributeWriter
{
    public static async Task<Error?> ApplyAsync(IAppDbContext db, Product product, IReadOnlyDictionary<string, string?> values, CancellationToken ct)
    {
        var chain = new List<Guid>();
        for (Guid? cur = product.CategoryId; cur is { } id && chain.Count < 8;)
        {
            chain.Add(id);
            cur = await db.Categories.AsNoTracking().Where(x => x.Id == id).Select(x => x.ParentId).FirstOrDefaultAsync(ct);
        }
        var defs = await db.AttributeDefinitions.Where(d => chain.Contains(d.CategoryId)).ToListAsync(ct);
        var existing = await db.ProductAttributeValues.Where(v => v.ProductId == product.Id).ToListAsync(ct);

        try
        {
            foreach (var (rawCode, rawValue) in values)
            {
                var code = rawCode.Trim().ToLowerInvariant();
                var def = defs.FirstOrDefault(d => d.Code == code);
                if (def is null) return Errors.Validation($"Характеристики «{rawCode}» нет в этой категории.", "unknown_attribute");

                var current = existing.FirstOrDefault(v => v.AttributeId == def.Id);
                if (string.IsNullOrWhiteSpace(rawValue))
                {
                    if (current is not null) db.ProductAttributeValues.Remove(current);
                    continue;
                }
                var value = def.NormalizeValue(rawValue);
                if (current is null) db.ProductAttributeValues.Add(ProductAttributeValue.Create(product.Id, def.Id, value));
                else current.Set(value);
            }
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        return null;
    }
}

internal static class ProductMapper
{
    public static async Task<AdminProductDto> ToDtoAsync(IAppDbContext db, Product p, CancellationToken ct)
    {
        var ids = p.Variants.Select(v => v.Id).ToList();
        var stocks = await db.Stocks.AsNoTracking().Where(s => ids.Contains(s.VariantId)).ToListAsync(ct);
        var attributes = await (from v in db.ProductAttributeValues.AsNoTracking()
                                join d in db.AttributeDefinitions.AsNoTracking() on v.AttributeId equals d.Id
                                where v.ProductId == p.Id
                                select new { d.Code, v.Value }).ToListAsync(ct);
        return new AdminProductDto(p.Id, p.CategoryId, p.BrandId, p.Name, p.Slug, p.Description, p.ImageUrls, p.Status,
            p.Variants.Select(v => new AdminVariantDto(v.Id, v.Sku, v.Name, v.Price, v.OldPrice, v.IsActive,
                stocks.Where(s => s.VariantId == v.Id).Sum(s => s.Quantity),
                stocks.Where(s => s.VariantId == v.Id).Sum(s => s.Reserved), v.WeightGrams, v.Options)).ToList(),
            p.WarrantyMonths, p.PackageContents, attributes.GroupBy(a => a.Code).ToDictionary(g => g.Key, g => g.First().Value));
    }
}

public sealed record AdminListProductsQuery(string? Search, ProductStatus? Status, int Page = 1, int PageSize = 30);

public sealed class AdminListProductsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminListProductsQuery, PagedResult<AdminProductDto>>
{
    public async Task<Result<PagedResult<AdminProductDto>>> Handle(AdminListProductsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Products.AsNoTracking().Include(p => p.Variants).AsQueryable();
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null) query = query.Where(p => allowed.Contains(p.CategoryId));
        if (q.Status is { } s) query = query.Where(p => p.Status == s);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var term = q.Search.Trim().ToLower();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Variants.Any(v => v.Sku.ToLower().Contains(term)));
        }

        var total = await query.CountAsync(ct);
        var products = await query.OrderByDescending(p => p.CreatedAt).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        var items = new List<AdminProductDto>();
        foreach (var p in products) items.Add(await ProductMapper.ToDtoAsync(db, p, ct));
        return new PagedResult<AdminProductDto>(items, total, page, pageSize);
    }
}

public sealed record AdminGetProductQuery(Guid Id);

public sealed class AdminGetProductHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminGetProductQuery, AdminProductDto>
{
    public async Task<Result<AdminProductDto>> Handle(AdminGetProductQuery q, CancellationToken ct)
    {
        var p = await db.Products.AsNoTracking().Include(x => x.Variants).FirstOrDefaultAsync(x => x.Id == q.Id, ct);
        if (p is null) return Errors.NotFound("Товар не найден.");
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(p.CategoryId)) return Errors.Forbidden("Товар вне вашей области доступа.");
        return await ProductMapper.ToDtoAsync(db, p, ct);
    }
}

public sealed record VariantInput(string Sku, string Name, decimal Price, decimal? OldPrice, int WeightGrams, int InitialQuantity,
    Dictionary<string, string>? Options = null);

/// <summary>Изменение варианта при редактировании товара. Без Id — новый вариант. Не перечисленные варианты не меняются.</summary>
public sealed record VariantUpsert(Guid? Id, string Sku, string Name, decimal Price, decimal? OldPrice, int WeightGrams = 0,
    bool IsActive = true, Dictionary<string, string>? Options = null);

public sealed record CreateProductCommand(
    Guid CategoryId, Guid? BrandId, string Name, string Slug, string? Description,
    IReadOnlyList<string>? Images, IReadOnlyList<VariantInput> Variants, bool Publish,
    ProductStatus? Status = null, int? WarrantyMonths = null, IReadOnlyList<string>? PackageContents = null,
    Dictionary<string, string?>? Attributes = null);

public sealed class CreateProductHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<CreateProductCommand, AdminProductDto>
{
    public async Task<Result<AdminProductDto>> Handle(CreateProductCommand c, CancellationToken ct)
    {
        if (!await db.Categories.AnyAsync(x => x.Id == c.CategoryId, ct)) return Errors.NotFound("Категория не найдена.");
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(c.CategoryId)) return Errors.Forbidden("Эта категория вне вашей области доступа.");
        if (c.Variants is null || c.Variants.Count == 0) return Errors.Validation("Добавьте хотя бы один вариант товара.");

        var slug = c.Slug?.Trim().ToLowerInvariant() ?? "";
        if (await db.Products.AnyAsync(p => p.Slug == slug, ct)) return Errors.Conflict("Товар с таким slug уже есть.");
        var skus = c.Variants.Select(v => v.Sku.Trim()).ToList();
        if (await db.ProductVariants.AnyAsync(v => skus.Contains(v.Sku), ct)) return Errors.Conflict("Артикул уже используется.");

        try
        {
            var product = Product.Create(c.CategoryId, c.BrandId, c.Name, slug, c.Description);
            product.Update(c.CategoryId, c.BrandId, c.Name, c.Description, c.Images ?? []);
            product.SetDetails(c.WarrantyMonths ?? 0, c.PackageContents ?? []);
            db.Products.Add(product);

            var warehouse = await db.Warehouses.OrderBy(w => w.Name).FirstOrDefaultAsync(w => w.IsActive, ct);
            foreach (var v in c.Variants)
            {
                var variant = product.AddVariant(v.Sku, v.Name, v.Price, v.OldPrice, v.WeightGrams, v.Options);
                if (v.InitialQuantity > 0 && warehouse is not null)
                    db.Stocks.Add(Stock.Create(variant.Id, warehouse.Id, v.InitialQuantity));
            }
            if (c.Status is { } status) product.SetStatus(status);
            else if (c.Publish) product.SetStatus(ProductStatus.Published);
            if (c.Attributes is { Count: > 0 })
            {
                var attributeError = await AttributeWriter.ApplyAsync(db, product, c.Attributes, ct);
                if (attributeError is not null) return attributeError;
            }

            audit.Log("catalog.create_product", "Product", product.Id.ToString(), after: new { product.Name, product.Slug, product.Status });
            await db.SaveChangesAsync(ct);
            return await ProductMapper.ToDtoAsync(db, product, ct);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

/// <param name="Images">null — фото не меняются; список (в том числе пустой) заменяет их.</param>
public sealed record UpdateProductCommand(Guid Id, Guid CategoryId, Guid? BrandId, string Name, string? Description, IReadOnlyList<string>? Images, ProductStatus Status,
    string? Slug = null, int? WarrantyMonths = null, IReadOnlyList<string>? PackageContents = null,
    Dictionary<string, string?>? Attributes = null, IReadOnlyList<VariantUpsert>? Variants = null);

public sealed class UpdateProductHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<UpdateProductCommand, AdminProductDto>
{
    public async Task<Result<AdminProductDto>> Handle(UpdateProductCommand c, CancellationToken ct)
    {
        var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == c.Id, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");

        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && (!allowed.Contains(product.CategoryId) || !allowed.Contains(c.CategoryId)))
            return Errors.Forbidden("Товар или категория вне вашей области доступа.");

        try
        {
            var before = new { product.Name, product.CategoryId, product.Status };
            if (!await db.Categories.AnyAsync(x => x.Id == c.CategoryId, ct)) return Errors.NotFound("Категория не найдена.");
            product.Update(c.CategoryId, c.BrandId, c.Name, c.Description, c.Images ?? product.ImageUrls.ToList());
            if (!string.IsNullOrWhiteSpace(c.Slug) && c.Slug.Trim().ToLowerInvariant() != product.Slug)
            {
                var slug = c.Slug.Trim().ToLowerInvariant();
                if (await db.Products.AnyAsync(p => p.Slug == slug && p.Id != product.Id, ct)) return Errors.Conflict("Товар с таким slug уже есть.");
                product.ChangeSlug(slug);
            }
            if (c.WarrantyMonths is not null || c.PackageContents is not null)
                product.SetDetails(c.WarrantyMonths ?? product.WarrantyMonths, c.PackageContents ?? product.PackageContents.ToList());
            if (c.Variants is { Count: > 0 })
            {
                var variantError = await ApplyVariantsAsync(product, c.Variants, ct);
                if (variantError is not null) return variantError;
            }
            product.SetStatus(c.Status);
            if (c.Attributes is { Count: > 0 })
            {
                var attributeError = await AttributeWriter.ApplyAsync(db, product, c.Attributes, ct);
                if (attributeError is not null) return attributeError;
            }
            audit.Log("catalog.update_product", "Product", product.Id.ToString(), before, new { product.Name, product.CategoryId, product.Status });
            await db.SaveChangesAsync(ct);
            return await ProductMapper.ToDtoAsync(db, product, ct);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }

    /// <summary>Правит и добавляет варианты. Изменение цены существующего варианта требует отдельного права prices.edit.</summary>
    private async Task<Error?> ApplyVariantsAsync(Product product, IReadOnlyList<VariantUpsert> inputs, CancellationToken ct)
    {
        if (inputs.GroupBy(v => v.Sku?.Trim()).Any(g => g.Count() > 1)) return Errors.Validation("Артикулы вариантов повторяются.");
        var snapshot = await permissions.GetAsync(current.UserId ?? Guid.Empty, ct);

        foreach (var input in inputs)
        {
            var sku = input.Sku?.Trim() ?? "";
            if (await db.ProductVariants.AnyAsync(v => v.Sku == sku && v.Id != (input.Id ?? Guid.Empty), ct))
                return Errors.Conflict($"Артикул {sku} уже используется.", "sku_taken");

            ProductVariant variant;
            if (input.Id is { } id)
            {
                var found = product.Variants.FirstOrDefault(v => v.Id == id);
                if (found is null) return Errors.NotFound("Вариант не найден.");
                variant = found;
                if (variant.Price != input.Price || variant.OldPrice != input.OldPrice)
                {
                    if (snapshot is null || !snapshot.Has(Domain.Access.Permissions.Products.EditPrices))
                        return Errors.Forbidden("Нет права менять цены.", "prices_forbidden");
                    var before = new { variant.Price, variant.OldPrice };
                    variant.ChangePrice(input.Price, input.OldPrice);
                    audit.Log("catalog.change_price", "ProductVariant", variant.Id.ToString(), before, new { variant.Price, variant.OldPrice });
                }
                variant.Update(sku, input.Name, input.WeightGrams);
                if (input.Options is not null) variant.SetOptions(input.Options);
            }
            else variant = product.AddVariant(sku, input.Name, input.Price, input.OldPrice, input.WeightGrams, input.Options);

            variant.SetActive(input.IsActive);
        }
        return null;
    }
}

public sealed record DeleteProductCommand(Guid Id);

/// <summary>Товар не удаляется физически (он может быть в старых заказах) — скрывается.</summary>
public sealed class DeleteProductHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<DeleteProductCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteProductCommand c, CancellationToken ct)
    {
        var product = await db.Products.FirstOrDefaultAsync(p => p.Id == c.Id, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(product.CategoryId)) return Errors.Forbidden("Товар вне вашей области доступа.");

        product.SetStatus(ProductStatus.Hidden);
        audit.Log("catalog.delete_product", "Product", product.Id.ToString(), new { product.Name });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Цены (отдельное право prices.edit) ----------

public sealed record ChangePriceCommand(Guid VariantId, decimal Price, decimal? OldPrice);

public sealed class ChangePriceHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<ChangePriceCommand, AdminVariantDto>
{
    public async Task<Result<AdminVariantDto>> Handle(ChangePriceCommand c, CancellationToken ct)
    {
        var variant = await db.ProductVariants.FirstOrDefaultAsync(v => v.Id == c.VariantId, ct);
        if (variant is null) return Errors.NotFound("Вариант не найден.");

        var product = await db.Products.AsNoTracking().FirstAsync(p => p.Id == variant.ProductId, ct);
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(product.CategoryId)) return Errors.Forbidden("Товар вне вашей области доступа.");

        try
        {
            var before = new { variant.Price, variant.OldPrice };
            variant.ChangePrice(c.Price, c.OldPrice);
            audit.Log("catalog.change_price", "ProductVariant", variant.Id.ToString(), before, new { variant.Price, variant.OldPrice });
            await db.SaveChangesAsync(ct);
            return new AdminVariantDto(variant.Id, variant.Sku, variant.Name, variant.Price, variant.OldPrice, variant.IsActive, 0, 0);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

// ---------- Склад ----------

public sealed record WarehouseDto(Guid Id, string Name, string? Address);

public sealed record ListWarehousesQuery;

public sealed class ListWarehousesHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<ListWarehousesQuery, IReadOnlyList<WarehouseDto>>
{
    public async Task<Result<IReadOnlyList<WarehouseDto>>> Handle(ListWarehousesQuery q, CancellationToken ct)
    {
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        var warehouses = db.Warehouses.AsNoTracking().Where(w => w.IsActive);
        if (scope.Warehouses.Count > 0) warehouses = warehouses.Where(w => scope.Warehouses.Contains(w.Id));
        var list = await warehouses.OrderBy(w => w.Name)
            .Select(w => new WarehouseDto(w.Id, w.Name, w.Address)).ToListAsync(ct);
        return Result<IReadOnlyList<WarehouseDto>>.Success(list);
    }
}

public sealed record AdjustStockCommand(Guid VariantId, Guid WarehouseId, int Delta, string? Reason);

public sealed record StockDto(Guid VariantId, Guid WarehouseId, int Quantity, int Reserved, int Available);

public sealed class AdjustStockHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<AdjustStockCommand, StockDto>
{
    public async Task<Result<StockDto>> Handle(AdjustStockCommand c, CancellationToken ct)
    {
        if (c.Delta == 0) return Errors.Validation("Изменение количества не может быть нулевым.");
        if (!await db.ProductVariants.AnyAsync(v => v.Id == c.VariantId, ct)) return Errors.NotFound("Вариант не найден.");
        if (!await db.Warehouses.AnyAsync(w => w.Id == c.WarehouseId, ct)) return Errors.NotFound("Склад не найден.");

        if (current.UserId is { } uid)
        {
            var snapshot = await permissions.GetAsync(uid, ct);
            if (snapshot is { IsSuperAdmin: false, Restriction: { WarehouseIds.Count: > 0 } r } && !r.WarehouseIds.Contains(c.WarehouseId))
                return Errors.Forbidden("Этот склад вне вашей области доступа.");
        }

        var stock = await db.Stocks.FirstOrDefaultAsync(s => s.VariantId == c.VariantId && s.WarehouseId == c.WarehouseId, ct);
        if (stock is null)
        {
            if (c.Delta < 0) return Errors.Validation("На складе нет такого товара.");
            stock = Stock.Create(c.VariantId, c.WarehouseId, 0);
            db.Stocks.Add(stock);
        }

        var before = new { stock.Quantity };
        try
        {
            if (c.Delta > 0) stock.Receive(c.Delta);
            else
            {
                if (stock.Available < -c.Delta) return Errors.Conflict("Нельзя списать больше свободного остатка (часть товара в резерве).");
                stock.WriteOff(-c.Delta);
            }
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        audit.Log("stock.adjust", "Stock", stock.Id.ToString(), before, new { stock.Quantity, c.Delta, c.Reason });
        await db.SaveChangesAsync(ct);
        return new StockDto(stock.VariantId, stock.WarehouseId, stock.Quantity, stock.Reserved, stock.Available);
    }
}

// ---------- Промокоды (с лимитом процента скидки админа) ----------

public sealed record PromoDto(Guid Id, string Code, PromoType Type, decimal Value, decimal MinOrderAmount,
    DateTime? ValidFrom, DateTime? ValidTo, int? UsageLimit, int UsedCount, bool IsActive,
    decimal? MaxDiscountAmount = null, int? PerUserLimit = null, bool FirstOrderOnly = false,
    IReadOnlyList<Guid>? CategoryIds = null, IReadOnlyList<Guid>? ProductIds = null)
{
    public static PromoDto From(PromoCode p) => new(p.Id, p.Code, p.Type, p.Value, p.MinOrderAmount, p.ValidFrom, p.ValidTo, p.UsageLimit,
        p.UsedCount, p.IsActive, p.MaxDiscountAmount, p.PerUserLimit, p.FirstOrderOnly, p.CategoryIds, p.ProductIds);
}

public sealed record ListPromoCodesQuery;

public sealed class ListPromoCodesHandler(IAppDbContext db) : IHandler<ListPromoCodesQuery, IReadOnlyList<PromoDto>>
{
    public async Task<Result<IReadOnlyList<PromoDto>>> Handle(ListPromoCodesQuery q, CancellationToken ct)
    {
        var all = await db.PromoCodes.AsNoTracking().ToListAsync(ct);
        IReadOnlyList<PromoDto> list = all.OrderByDescending(p => p.ValidFrom).Select(PromoDto.From).ToList();
        return Result<IReadOnlyList<PromoDto>>.Success(list);
    }
}

public sealed record CreatePromoCodeCommand(string Code, PromoType Type, decimal Value, decimal MinOrderAmount,
    DateTime? ValidFrom, DateTime? ValidTo, int? UsageLimit,
    decimal? MaxDiscountAmount = null, int? PerUserLimit = null, bool FirstOrderOnly = false,
    IReadOnlyList<Guid>? CategoryIds = null, IReadOnlyList<Guid>? ProductIds = null);

public sealed class CreatePromoCodeHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions, IAuditLogger audit)
    : IHandler<CreatePromoCodeCommand, PromoDto>
{
    public async Task<Result<PromoDto>> Handle(CreatePromoCodeCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } uid) return Errors.Unauthorized();

        var snapshot = await permissions.GetAsync(uid, ct);
        if (c.Type == PromoType.Percent && snapshot is { IsSuperAdmin: false, Restriction.MaxDiscountPercent: { } max } && c.Value > max)
            return Errors.Forbidden($"Ваш лимит скидки — {max}%. Обратитесь к супер-админу.", "discount_limit_exceeded");

        var code = c.Code?.Trim().ToUpperInvariant() ?? "";
        if (await db.PromoCodes.AnyAsync(p => p.Code == code, ct)) return Errors.Conflict("Такой промокод уже есть.");

        try
        {
            var promo = PromoCode.Create(code, c.Type, c.Value, c.MinOrderAmount, c.ValidFrom, c.ValidTo, c.UsageLimit, uid,
                c.PerUserLimit, c.MaxDiscountAmount, c.FirstOrderOnly, c.CategoryIds, c.ProductIds);
            db.PromoCodes.Add(promo);
            audit.Log("marketing.create_promo", "PromoCode", promo.Id.ToString(), after: new { promo.Code, promo.Type, promo.Value });
            await db.SaveChangesAsync(ct);
            return PromoDto.From(promo);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeactivatePromoCodeCommand(Guid Id);

public sealed class DeactivatePromoCodeHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeactivatePromoCodeCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeactivatePromoCodeCommand c, CancellationToken ct)
    {
        var promo = await db.PromoCodes.FirstOrDefaultAsync(p => p.Id == c.Id, ct);
        if (promo is null) return Errors.NotFound("Промокод не найден.");
        promo.Deactivate();
        audit.Log("marketing.deactivate_promo", "PromoCode", promo.Id.ToString());
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
