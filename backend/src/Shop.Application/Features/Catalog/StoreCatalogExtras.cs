using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Domain.Catalog;

namespace Shop.Application.Features.Catalog;

// ---------- Фильтры категории ----------

public sealed record FilterValueDto(string Value, string Label, int Count);
public sealed record BrandFilterDto(Guid Id, string Name, int Count);
public sealed record AttributeFilterDto(string Code, string Name, AttributeType Type, string? Unit, IReadOnlyList<FilterValueDto> Values);
public sealed record CategoryFiltersDto(
    IReadOnlyList<BrandFilterDto> Brands, decimal? PriceMin, decimal? PriceMax, IReadOnlyList<AttributeFilterDto> Attributes);

/// <summary>Какие фильтры показать для категории (с учётом вложенных) и сколько товаров под каждым значением.</summary>
public sealed record GetCategoryFiltersQuery(string Slug);

public sealed class GetCategoryFiltersHandler(IAppDbContext db) : IHandler<GetCategoryFiltersQuery, CategoryFiltersDto>
{
    public async Task<Result<CategoryFiltersDto>> Handle(GetCategoryFiltersQuery q, CancellationToken ct)
    {
        var slug = q.Slug.Trim().ToLowerInvariant();
        var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
        if (category is null) return Errors.NotFound("Категория не найдена.");

        var tree = await CatalogQueries.CategoryTreeAsync(db, category.Id, ct);
        var products = await db.Products.AsNoTracking()
            .Where(p => p.Status == ProductStatus.Published && tree.Contains(p.CategoryId))
            .Select(p => new { p.Id, p.BrandId }).ToListAsync(ct);
        var productIds = products.Select(p => p.Id).ToList();

        // Бренды
        var brandIds = products.Where(p => p.BrandId != null).Select(p => p.BrandId!.Value).Distinct().ToList();
        var brandNames = await db.Brands.AsNoTracking().Where(b => brandIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var brands = products.Where(p => p.BrandId != null).GroupBy(p => p.BrandId!.Value)
            .Select(g => new BrandFilterDto(g.Key, brandNames.GetValueOrDefault(g.Key, "—"), g.Count()))
            .OrderBy(b => b.Name).ToList();

        // Цена
        var prices = await db.ProductVariants.AsNoTracking()
            .Where(v => v.IsActive && productIds.Contains(v.ProductId)).Select(v => v.Price).ToListAsync(ct);

        // Характеристики: определения берём у самой категории и её предков (общие «Бренд/Гарантия» живут выше).
        var chain = new List<Guid>();
        for (Guid? cur = category.Id; cur is { } id && chain.Count < 8;)
        {
            chain.Add(id);
            cur = await db.Categories.AsNoTracking().Where(c => c.Id == id).Select(c => c.ParentId).FirstOrDefaultAsync(ct);
        }
        var defs = await db.AttributeDefinitions.AsNoTracking()
            .Where(d => chain.Contains(d.CategoryId) && d.IsFilterable).OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync(ct);
        var defIds = defs.Select(d => d.Id).ToList();
        var values = await db.ProductAttributeValues.AsNoTracking()
            .Where(v => defIds.Contains(v.AttributeId) && productIds.Contains(v.ProductId)).ToListAsync(ct);

        var attributes = new List<AttributeFilterDto>();
        foreach (var d in defs)
        {
            var counts = values.Where(v => v.AttributeId == d.Id).GroupBy(v => v.Value).ToDictionary(g => g.Key, g => g.Count());
            if (counts.Count == 0) continue;

            IEnumerable<string> order = d.Type == AttributeType.Choice
                ? d.Options.Where(counts.ContainsKey)
                : d.Type == AttributeType.Number
                    ? counts.Keys.OrderBy(k => decimal.Parse(k, System.Globalization.CultureInfo.InvariantCulture))
                    : counts.Keys.OrderBy(k => k);

            attributes.Add(new AttributeFilterDto(d.Code, d.Name, d.Type, d.Unit,
                order.Select(v => new FilterValueDto(v, d.Type == AttributeType.Bool ? (v == "true" ? "да" : "нет") : v, counts[v])).ToList()));
        }

        return new CategoryFiltersDto(brands, prices.Count == 0 ? null : prices.Min(), prices.Count == 0 ? null : prices.Max(), attributes);
    }
}

// ---------- Сравнение ----------

public sealed record CompareProductDto(Guid Id, string Name, string Slug, string? Image, decimal PriceFrom, string? BrandName, int WarrantyMonths);
public sealed record CompareRowDto(string Code, string Name, string? Unit, IReadOnlyList<string?> Values, bool Differs);
public sealed record CompareDto(IReadOnlyList<CompareProductDto> Products, IReadOnlyList<CompareRowDto> Rows);

/// <summary>Сравнение 2–4 товаров одной категории по характеристикам с флагом «значения различаются».</summary>
public sealed record CompareProductsQuery(string Slugs);

public sealed class CompareProductsHandler(IAppDbContext db) : IHandler<CompareProductsQuery, CompareDto>
{
    public const int Max = 4;

    public async Task<Result<CompareDto>> Handle(CompareProductsQuery q, CancellationToken ct)
    {
        var slugs = (q.Slugs ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => s.ToLowerInvariant()).Distinct().ToList();
        if (slugs.Count < 2) return Errors.Validation("Для сравнения нужно минимум два товара.");
        if (slugs.Count > Max) return Errors.Validation($"Сравнивать можно не больше {Max} товаров.");

        var found = await db.Products.AsNoTracking().Include(p => p.Variants)
            .Where(p => slugs.Contains(p.Slug) && p.Status == ProductStatus.Published).ToListAsync(ct);
        if (found.Count != slugs.Count) return Errors.NotFound("Один из товаров не найден.");

        // Порядок как в запросе.
        var products = slugs.Select(s => found.First(p => p.Slug == s)).ToList();
        if (products.Select(p => p.CategoryId).Distinct().Count() > 1)
            return Errors.Validation("Сравнивать можно только товары одной категории.", "compare_mixed_categories");

        var brandIds = products.Where(p => p.BrandId != null).Select(p => p.BrandId!.Value).Distinct().ToList();
        var brands = await db.Brands.AsNoTracking().Where(b => brandIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var categoryId = products[0].CategoryId;
        var defs = await db.AttributeDefinitions.AsNoTracking()
            .Where(d => d.CategoryId == categoryId && d.IsComparable).OrderBy(d => d.SortOrder).ThenBy(d => d.Name).ToListAsync(ct);
        var defIds = defs.Select(d => d.Id).ToList();
        var productIds = products.Select(p => p.Id).ToList();
        var values = await db.ProductAttributeValues.AsNoTracking()
            .Where(v => defIds.Contains(v.AttributeId) && productIds.Contains(v.ProductId)).ToListAsync(ct);

        var rows = new List<CompareRowDto>();
        foreach (var d in defs)
        {
            var cells = products.Select(p =>
            {
                var v = values.FirstOrDefault(x => x.ProductId == p.Id && x.AttributeId == d.Id)?.Value;
                return v is null ? null : d.Type == AttributeType.Bool ? (v == "true" ? "да" : "нет") : v;
            }).ToList();
            rows.Add(new CompareRowDto(d.Code, d.Name, d.Unit, cells, cells.Distinct().Count() > 1));
        }

        var dtos = products.Select(p => new CompareProductDto(p.Id, p.Name, p.Slug, p.ImageUrls.FirstOrDefault(),
            p.Variants.Where(v => v.IsActive).Select(v => v.Price).DefaultIfEmpty(0).Min(),
            p.BrandId is { } b ? brands.GetValueOrDefault(b) : null, p.WarrantyMonths)).ToList();
        return new CompareDto(dtos, rows);
    }
}

// ---------- Совместимость ----------

public sealed record CompatibilityDto(IReadOnlyList<ProductListItemDto> Accessories, IReadOnlyList<ProductListItemDto> Models);

/// <summary>Для модели — подходящие аксессуары; для аксессуара — модели, к которым он подходит.</summary>
public sealed record GetCompatibilityQuery(string Slug);

public sealed class GetCompatibilityHandler(IAppDbContext db, CartService carts) : IHandler<GetCompatibilityQuery, CompatibilityDto>
{
    public async Task<Result<CompatibilityDto>> Handle(GetCompatibilityQuery q, CancellationToken ct)
    {
        var slug = q.Slug.Trim().ToLowerInvariant();
        var product = await db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug && p.Status == ProductStatus.Published, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");

        var accessoryIds = await db.ProductCompatibilities.AsNoTracking().Where(c => c.ModelId == product.Id).Select(c => c.AccessoryId).ToListAsync(ct);
        var modelIds = await db.ProductCompatibilities.AsNoTracking().Where(c => c.AccessoryId == product.Id).Select(c => c.ModelId).ToListAsync(ct);

        var accessories = await db.Products.AsNoTracking().Include(p => p.Variants)
            .Where(p => accessoryIds.Contains(p.Id) && p.Status == ProductStatus.Published).OrderBy(p => p.Name).ToListAsync(ct);
        var models = await db.Products.AsNoTracking().Include(p => p.Variants)
            .Where(p => modelIds.Contains(p.Id) && p.Status == ProductStatus.Published).OrderBy(p => p.Name).ToListAsync(ct);

        return new CompatibilityDto(
            await CatalogQueries.ToListItemsAsync(db, carts, accessories, ct),
            await CatalogQueries.ToListItemsAsync(db, carts, models, ct));
    }
}

// ---------- Бренды (публично) ----------

public sealed record BrandDto(Guid Id, string Name);
public sealed record ListBrandsQuery;

public sealed class ListBrandsHandler(IAppDbContext db) : IHandler<ListBrandsQuery, IReadOnlyList<BrandDto>>
{
    public async Task<Result<IReadOnlyList<BrandDto>>> Handle(ListBrandsQuery q, CancellationToken ct)
    {
        var list = await db.Brands.AsNoTracking().OrderBy(b => b.Name).Select(b => new BrandDto(b.Id, b.Name)).ToListAsync(ct);
        return Result<IReadOnlyList<BrandDto>>.Success(list);
    }
}
