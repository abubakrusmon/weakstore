using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Catalog;
using Shop.Domain.Catalog;
using Shop.Domain.Common;

namespace Shop.Application.Features.Admin;

// ---------- Бренды ----------

public sealed record SaveBrandCommand(Guid? Id, string Name);

public sealed class SaveBrandHandler(IAppDbContext db, IAuditLogger audit) : IHandler<SaveBrandCommand, BrandDto>
{
    public async Task<Result<BrandDto>> Handle(SaveBrandCommand c, CancellationToken ct)
    {
        try
        {
            var name = (c.Name ?? "").Trim();
            var lower = name.ToLower();
            if (await db.Brands.AnyAsync(b => b.Name.ToLower() == lower && b.Id != c.Id, ct)) return Errors.Conflict("Такой бренд уже есть.");

            Brand brand;
            if (c.Id is { } id)
            {
                brand = await db.Brands.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new KeyNotFoundException();
                var before = brand.Name;
                brand.Rename(name);
                audit.Log("catalog.rename_brand", "Brand", brand.Id.ToString(), new { Name = before }, new { brand.Name });
            }
            else
            {
                brand = Brand.Create(name);
                db.Brands.Add(brand);
                audit.Log("catalog.create_brand", "Brand", brand.Id.ToString(), after: new { brand.Name });
            }
            await db.SaveChangesAsync(ct);
            return new BrandDto(brand.Id, brand.Name);
        }
        catch (KeyNotFoundException) { return Errors.NotFound("Бренд не найден."); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeleteBrandCommand(Guid Id);

public sealed class DeleteBrandHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeleteBrandCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteBrandCommand c, CancellationToken ct)
    {
        var brand = await db.Brands.FirstOrDefaultAsync(b => b.Id == c.Id, ct);
        if (brand is null) return Errors.NotFound("Бренд не найден.");
        if (await db.Products.AnyAsync(p => p.BrandId == c.Id, ct)) return Errors.Conflict("У бренда есть товары: сначала смените им бренд.", "brand_has_products");
        db.Brands.Remove(brand);
        audit.Log("catalog.delete_brand", "Brand", brand.Id.ToString(), new { brand.Name });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Характеристики категории ----------

public sealed record AttributeDefinitionDto(Guid Id, Guid CategoryId, string Code, string Name, AttributeType Type, string? Unit,
    bool IsFilterable, bool IsComparable, int SortOrder, IReadOnlyList<string> Options);

internal static class AttributeMapper
{
    public static AttributeDefinitionDto ToDto(AttributeDefinition d) =>
        new(d.Id, d.CategoryId, d.Code, d.Name, d.Type, d.Unit, d.IsFilterable, d.IsComparable, d.SortOrder, d.Options);
}

public sealed record ListAttributeDefinitionsQuery(Guid CategoryId);

public sealed class ListAttributeDefinitionsHandler(IAppDbContext db) : IHandler<ListAttributeDefinitionsQuery, IReadOnlyList<AttributeDefinitionDto>>
{
    public async Task<Result<IReadOnlyList<AttributeDefinitionDto>>> Handle(ListAttributeDefinitionsQuery q, CancellationToken ct)
    {
        var list = await db.AttributeDefinitions.AsNoTracking().Where(d => d.CategoryId == q.CategoryId)
            .OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync(ct);
        return Result<IReadOnlyList<AttributeDefinitionDto>>.Success(list.Select(AttributeMapper.ToDto).ToList());
    }
}

public sealed record SaveAttributeDefinitionCommand(Guid? Id, Guid CategoryId, string Code, string Name, AttributeType Type, string? Unit,
    bool IsFilterable, bool IsComparable, int SortOrder, IReadOnlyList<string>? Options);

public sealed class SaveAttributeDefinitionHandler(IAppDbContext db, IAuditLogger audit) : IHandler<SaveAttributeDefinitionCommand, AttributeDefinitionDto>
{
    public async Task<Result<AttributeDefinitionDto>> Handle(SaveAttributeDefinitionCommand c, CancellationToken ct)
    {
        if (!await db.Categories.AnyAsync(x => x.Id == c.CategoryId, ct)) return Errors.NotFound("Категория не найдена.");
        try
        {
            var code = (c.Code ?? "").Trim().ToLowerInvariant();
            if (await db.AttributeDefinitions.AnyAsync(d => d.CategoryId == c.CategoryId && d.Code == code && d.Id != c.Id, ct))
                return Errors.Conflict("Характеристика с таким кодом уже есть в категории.");

            AttributeDefinition def;
            if (c.Id is { } id)
            {
                def = await db.AttributeDefinitions.FirstOrDefaultAsync(d => d.Id == id && d.CategoryId == c.CategoryId, ct) ?? throw new KeyNotFoundException();
                // Смена типа сломала бы уже сохранённые значения.
                if (def.Type != c.Type && await db.ProductAttributeValues.AnyAsync(v => v.AttributeId == def.Id, ct))
                    return Errors.Conflict("Тип нельзя менять, пока у товаров есть значения этой характеристики.", "attribute_type_locked");
                def.Update(code, c.Name, c.Type, c.Unit, c.IsFilterable, c.IsComparable, c.SortOrder, c.Options);
                audit.Log("catalog.update_attribute", "AttributeDefinition", def.Id.ToString(), after: new { def.Code, def.Name });
            }
            else
            {
                def = AttributeDefinition.Create(c.CategoryId, code, c.Name, c.Type, c.Unit, c.IsFilterable, c.IsComparable, c.SortOrder, c.Options);
                db.AttributeDefinitions.Add(def);
                audit.Log("catalog.create_attribute", "AttributeDefinition", def.Id.ToString(), after: new { def.Code, def.Name });
            }
            await db.SaveChangesAsync(ct);
            return AttributeMapper.ToDto(def);
        }
        catch (KeyNotFoundException) { return Errors.NotFound("Характеристика не найдена."); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record DeleteAttributeDefinitionCommand(Guid Id);

public sealed class DeleteAttributeDefinitionHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeleteAttributeDefinitionCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteAttributeDefinitionCommand c, CancellationToken ct)
    {
        var def = await db.AttributeDefinitions.FirstOrDefaultAsync(d => d.Id == c.Id, ct);
        if (def is null) return Errors.NotFound("Характеристика не найдена.");
        db.ProductAttributeValues.RemoveRange(await db.ProductAttributeValues.Where(v => v.AttributeId == c.Id).ToListAsync(ct));
        db.AttributeDefinitions.Remove(def);
        audit.Log("catalog.delete_attribute", "AttributeDefinition", def.Id.ToString(), new { def.Code, def.Name });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Данные товара: характеристики, гарантия, комплектация, опции, совместимость ----------

internal static class ProductAccess
{
    /// <summary>Загружает товар и проверяет, что он в области доступа админа.</summary>
    public static async Task<(Product? Product, Error? Error)> LoadAsync(IAppDbContext db, IPermissionService permissions, ICurrentUser current, Guid id, bool withVariants, CancellationToken ct)
    {
        IQueryable<Product> query = db.Products;
        if (withVariants) query = query.Include(p => p.Variants);
        var product = await query.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (product is null) return (null, Errors.NotFound("Товар не найден."));
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(product.CategoryId)) return (null, Errors.Forbidden("Товар вне вашей области доступа."));
        return (product, null);
    }
}

/// <param name="Values">Код характеристики → значение. Пустое значение удаляет характеристику у товара.</param>
public sealed record SetProductAttributesCommand(Guid ProductId, IReadOnlyDictionary<string, string?> Values);

public sealed class SetProductAttributesHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<SetProductAttributesCommand, IReadOnlyList<ProductAttributeDto>>
{
    public async Task<Result<IReadOnlyList<ProductAttributeDto>>> Handle(SetProductAttributesCommand c, CancellationToken ct)
    {
        var (product, error) = await ProductAccess.LoadAsync(db, permissions, current, c.ProductId, false, ct);
        if (product is null) return error!;
        if (c.Values is null || c.Values.Count == 0) return Errors.Validation("Нет значений для сохранения.");

        var attributeError = await AttributeWriter.ApplyAsync(db, product, c.Values, ct);
        if (attributeError is not null) return attributeError;

        audit.Log("catalog.set_attributes", "Product", product.Id.ToString(), after: c.Values);
        await db.SaveChangesAsync(ct);

        var saved = await (from v in db.ProductAttributeValues.AsNoTracking()
                           join d in db.AttributeDefinitions.AsNoTracking() on v.AttributeId equals d.Id
                           where v.ProductId == product.Id
                           orderby d.SortOrder, d.Name
                           select new ProductAttributeDto(d.Code, d.Name, v.Value, d.Unit)).ToListAsync(ct);
        return Result<IReadOnlyList<ProductAttributeDto>>.Success(saved);
    }
}

public sealed record SetProductDetailsCommand(Guid ProductId, int WarrantyMonths, IReadOnlyList<string>? PackageContents);

public sealed record ProductDetailsDto(int WarrantyMonths, IReadOnlyList<string> PackageContents);

public sealed class SetProductDetailsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<SetProductDetailsCommand, ProductDetailsDto>
{
    public async Task<Result<ProductDetailsDto>> Handle(SetProductDetailsCommand c, CancellationToken ct)
    {
        var (product, error) = await ProductAccess.LoadAsync(db, permissions, current, c.ProductId, false, ct);
        if (product is null) return error!;
        try
        {
            var before = new { product.WarrantyMonths, product.PackageContents };
            product.SetDetails(c.WarrantyMonths, c.PackageContents ?? []);
            audit.Log("catalog.set_details", "Product", product.Id.ToString(), before, new { product.WarrantyMonths, product.PackageContents });
            await db.SaveChangesAsync(ct);
            return new ProductDetailsDto(product.WarrantyMonths, product.PackageContents);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record AddVariantCommand(Guid ProductId, string Sku, string Name, decimal Price, decimal? OldPrice, int WeightGrams,
    int InitialQuantity, IReadOnlyDictionary<string, string>? Options);

public sealed class AddVariantHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<AddVariantCommand, AdminVariantDto>
{
    public async Task<Result<AdminVariantDto>> Handle(AddVariantCommand c, CancellationToken ct)
    {
        var (product, error) = await ProductAccess.LoadAsync(db, permissions, current, c.ProductId, true, ct);
        if (product is null) return error!;

        var sku = (c.Sku ?? "").Trim();
        if (await db.ProductVariants.AnyAsync(v => v.Sku == sku, ct)) return Errors.Conflict("Артикул уже используется.");

        // Две одинаковые комбинации «память × цвет» у одного товара — это ошибка заполнения.
        if (c.Options is { Count: > 0 })
        {
            var clean = c.Options.Where(o => !string.IsNullOrWhiteSpace(o.Value)).ToDictionary(o => o.Key.Trim(), o => o.Value.Trim());
            if (product.Variants.Any(v => v.Options.Count == clean.Count && clean.All(o => v.Options.TryGetValue(o.Key, out var x) && x == o.Value)))
                return Errors.Conflict("Вариант с такой комбинацией опций уже есть.", "variant_options_duplicate");
        }

        try
        {
            var variant = product.AddVariant(sku, c.Name, c.Price, c.OldPrice, c.WeightGrams, c.Options);
            db.ProductVariants.Add(variant);
            var warehouse = await db.Warehouses.OrderBy(w => w.Name).FirstOrDefaultAsync(w => w.IsActive, ct);
            if (c.InitialQuantity > 0 && warehouse is not null) db.Stocks.Add(Stock.Create(variant.Id, warehouse.Id, c.InitialQuantity));
            audit.Log("catalog.add_variant", "ProductVariant", variant.Id.ToString(), after: new { variant.Sku, variant.Name, variant.Price, c.Options });
            await db.SaveChangesAsync(ct);
            return new AdminVariantDto(variant.Id, variant.Sku, variant.Name, variant.Price, variant.OldPrice, variant.IsActive, Math.Max(0, c.InitialQuantity), 0);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record SetVariantOptionsCommand(Guid VariantId, IReadOnlyDictionary<string, string> Options);

public sealed class SetVariantOptionsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<SetVariantOptionsCommand, IReadOnlyDictionary<string, string>>
{
    public async Task<Result<IReadOnlyDictionary<string, string>>> Handle(SetVariantOptionsCommand c, CancellationToken ct)
    {
        var variant = await db.ProductVariants.FirstOrDefaultAsync(v => v.Id == c.VariantId, ct);
        if (variant is null) return Errors.NotFound("Вариант не найден.");
        var (product, error) = await ProductAccess.LoadAsync(db, permissions, current, variant.ProductId, false, ct);
        if (product is null) return error!;

        variant.SetOptions(c.Options ?? new Dictionary<string, string>());
        audit.Log("catalog.set_variant_options", "ProductVariant", variant.Id.ToString(), after: variant.Options);
        await db.SaveChangesAsync(ct);
        return Result<IReadOnlyDictionary<string, string>>.Success(variant.Options);
    }
}

public sealed record SetCompatibilityCommand(Guid AccessoryId, IReadOnlyList<Guid> ModelIds);

/// <summary>Полностью заменяет список моделей, к которым подходит аксессуар.</summary>
public sealed class SetCompatibilityHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<SetCompatibilityCommand, IReadOnlyList<Guid>>
{
    public async Task<Result<IReadOnlyList<Guid>>> Handle(SetCompatibilityCommand c, CancellationToken ct)
    {
        var (accessory, error) = await ProductAccess.LoadAsync(db, permissions, current, c.AccessoryId, false, ct);
        if (accessory is null) return error!;

        var ids = (c.ModelIds ?? []).Distinct().ToList();
        if (ids.Contains(accessory.Id)) return Errors.Validation("Товар не может быть совместим сам с собой.");
        var found = await db.Products.AsNoTracking().Where(p => ids.Contains(p.Id)).Select(p => p.Id).ToListAsync(ct);
        if (found.Count != ids.Count) return Errors.NotFound("Одна из моделей не найдена.");

        var current0 = await db.ProductCompatibilities.Where(x => x.AccessoryId == accessory.Id).ToListAsync(ct);
        db.ProductCompatibilities.RemoveRange(current0.Where(x => !ids.Contains(x.ModelId)));
        foreach (var id in ids.Where(id => current0.All(x => x.ModelId != id)))
            db.ProductCompatibilities.Add(ProductCompatibility.Create(accessory.Id, id));

        audit.Log("catalog.set_compatibility", "Product", accessory.Id.ToString(), after: new { Models = ids });
        await db.SaveChangesAsync(ct);
        return Result<IReadOnlyList<Guid>>.Success(ids);
    }
}
