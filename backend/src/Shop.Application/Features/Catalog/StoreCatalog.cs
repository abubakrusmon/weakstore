using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Marketing;
using Shop.Domain.Catalog;

namespace Shop.Application.Features.Catalog;

public sealed record CategoryDto(Guid Id, Guid? ParentId, string Name, string Slug, int SortOrder);

public sealed record ListCategoriesQuery;

public sealed class ListCategoriesHandler(IAppDbContext db) : IHandler<ListCategoriesQuery, IReadOnlyList<CategoryDto>>
{
    public async Task<Result<IReadOnlyList<CategoryDto>>> Handle(ListCategoriesQuery q, CancellationToken ct)
    {
        var list = await db.Categories.AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.ParentId, c.Name, c.Slug, c.SortOrder))
            .ToListAsync(ct);
        return Result<IReadOnlyList<CategoryDto>>.Success(list);
    }
}

public sealed record ProductListItemDto(
    Guid Id, string Name, string Slug, string? Image, decimal PriceFrom, decimal? OldPriceFrom, bool InStock,
    Guid? BrandId = null, string? BrandName = null);

/// <param name="Brands">Бренды через запятую (Guid).</param>
/// <param name="Attrs">Значения характеристик: «ram:8;ram:12;color:Чёрный». Одна характеристика — ИЛИ между значениями, разные — И.</param>
public sealed record ListProductsQuery(
    string? CategorySlug, string? Search, decimal? MinPrice, decimal? MaxPrice, bool InStockOnly = false,
    string? Sort = null, int Page = 1, int PageSize = 24, string? Brands = null, string? Attrs = null);

internal static class CatalogQueries
{
    /// <summary>Категория и все её потомки.</summary>
    public static async Task<List<Guid>> CategoryTreeAsync(IAppDbContext db, Guid rootId, CancellationToken ct)
    {
        var ids = new List<Guid> { rootId };
        var frontier = new List<Guid> { rootId };
        for (var depth = 0; depth < 6 && frontier.Count > 0; depth++)
        {
            var current = frontier;
            frontier = await db.Categories.AsNoTracking()
                .Where(c => c.ParentId != null && current.Contains(c.ParentId.Value))
                .Select(c => c.Id).ToListAsync(ct);
            ids.AddRange(frontier.Where(f => !ids.Contains(f)));
        }
        return ids;
    }

    /// <summary>Поиск по названию и бренду: сначала по основам слов, при пустом результате — с исправлением опечаток.</summary>
    public static async Task<IQueryable<Product>> ApplySearchAsync(IAppDbContext db, IQueryable<Product> query, string? text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text)) return query;
        var stems = SearchText.Stems(text);
        if (stems.Count == 0) return query;

        var exact = query;
        foreach (var stem in stems)
        {
            var s = stem;
            var brandIds = await db.Brands.AsNoTracking().Where(b => b.Name.ToLower().Contains(s)).Select(b => b.Id).ToListAsync(ct);
            exact = exact.Where(p => p.Name.ToLower().Replace("ё", "е").Contains(s) || (p.BrandId != null && brandIds.Contains(p.BrandId.Value)));
        }
        if (await exact.AnyAsync(ct)) return exact;

        var candidates = await query.Select(p => new { p.Id, p.Name }).Take(5000).ToListAsync(ct);
        var matched = candidates.Where(c => SearchText.Matches(c.Name, stems, allowTypos: true)).Select(c => c.Id).ToList();
        return query.Where(p => matched.Contains(p.Id));
    }

    public static async Task<IQueryable<Product>> ApplyAttributesAsync(IAppDbContext db, IQueryable<Product> query, string? attrs, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(attrs)) return query;

        var pairs = attrs.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x.Split(':', 2))
            .Where(x => x.Length == 2 && x[0].Length > 0 && x[1].Length > 0)
            .Select(x => (Code: x[0].ToLowerInvariant(), Value: x[1]))
            .ToList();
        if (pairs.Count == 0) return query;

        var codes = pairs.Select(p => p.Code).Distinct().ToList();
        var defs = await db.AttributeDefinitions.AsNoTracking().Where(d => codes.Contains(d.Code)).ToListAsync(ct);

        foreach (var group in pairs.GroupBy(p => p.Code))
        {
            var groupDefs = defs.Where(d => d.Code == group.Key).ToList();
            // Неизвестная характеристика не должна молча показывать весь каталог: результат пуст.
            if (groupDefs.Count == 0) return query.Where(_ => false);

            var defIds = groupDefs.Select(d => d.Id).ToList();
            var values = new List<string>();
            foreach (var (_, raw) in group)
                foreach (var def in groupDefs)
                {
                    try { values.Add(def.NormalizeValue(raw)); } catch (Shop.Domain.Common.DomainException) { /* значение не подходит этому типу */ }
                }
            if (values.Count == 0) return query.Where(_ => false);

            var vs = values.Distinct().ToList();
            query = query.Where(p => db.ProductAttributeValues.Any(v => v.ProductId == p.Id && defIds.Contains(v.AttributeId) && vs.Contains(v.Value)));
        }
        return query;
    }

    public static async Task<List<ProductListItemDto>> ToListItemsAsync(IAppDbContext db, CartService carts, IReadOnlyList<Product> products, CancellationToken ct)
    {
        var variantIds = products.SelectMany(p => p.Variants).Select(v => v.Id).ToList();
        var availability = await carts.GetAvailabilityAsync(variantIds, ct);
        var brandIds = products.Where(p => p.BrandId != null).Select(p => p.BrandId!.Value).Distinct().ToList();
        var brands = await db.Brands.AsNoTracking().Where(b => brandIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        var book = await new PricingService(db).LoadAsync(ct);
        return products.Select(p =>
        {
            var active = p.Variants.Where(v => v.IsActive).ToList();
            var cheapest = active.Select(v => book.For(p, v)).OrderBy(x => x.Price).FirstOrDefault();
            return new ProductListItemDto(
                p.Id, p.Name, p.Slug, p.ImageUrls.FirstOrDefault(),
                cheapest?.Price ?? 0, cheapest?.OldPrice,
                active.Any(v => availability.GetValueOrDefault(v.Id) > 0),
                p.BrandId, p.BrandId is { } b && brands.TryGetValue(b, out var n) ? n : null);
        }).ToList();
    }
}

public sealed class ListProductsHandler(IAppDbContext db, CartService carts) : IHandler<ListProductsQuery, PagedResult<ProductListItemDto>>
{
    public async Task<Result<PagedResult<ProductListItemDto>>> Handle(ListProductsQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var pageSize = Math.Clamp(q.PageSize, 1, 100);

        var query = db.Products.AsNoTracking().Where(p => p.Status == ProductStatus.Published);

        if (!string.IsNullOrWhiteSpace(q.CategorySlug))
        {
            var slug = q.CategorySlug.Trim().ToLowerInvariant();
            var category = await db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.Slug == slug, ct);
            if (category is null) return Result<PagedResult<ProductListItemDto>>.Success(new([], 0, page, pageSize));
            var ids = await CatalogQueries.CategoryTreeAsync(db, category.Id, ct);
            query = query.Where(p => ids.Contains(p.CategoryId));
        }

        if (!string.IsNullOrWhiteSpace(q.Brands))
        {
            var brandIds = q.Brands.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => Guid.TryParse(x, out var g) ? g : (Guid?)null).Where(g => g is not null).Select(g => g!.Value).ToList();
            if (brandIds.Count > 0) query = query.Where(p => p.BrandId != null && brandIds.Contains(p.BrandId.Value));
        }

        query = await CatalogQueries.ApplySearchAsync(db, query, q.Search, ct);
        query = await CatalogQueries.ApplyAttributesAsync(db, query, q.Attrs, ct);

        if (q.MinPrice is { } min) query = query.Where(p => p.Variants.Any(v => v.IsActive && v.Price >= min));
        if (q.MaxPrice is { } max) query = query.Where(p => p.Variants.Any(v => v.IsActive && v.Price <= max));

        if (q.InStockOnly)
            query = query.Where(p => db.Stocks.Any(s => s.Quantity - s.Reserved > 0 && p.Variants.Any(v => v.Id == s.VariantId)));

        query = q.Sort switch
        {
            "price_asc" => query.OrderBy(p => p.Variants.Min(v => v.Price)),
            "price_desc" => query.OrderByDescending(p => p.Variants.Max(v => v.Price)),
            "name" => query.OrderBy(p => p.Name),
            _ => query.OrderByDescending(p => p.CreatedAt)
        };

        var total = await query.CountAsync(ct);
        var products = await query.Skip((page - 1) * pageSize).Take(pageSize).Include(p => p.Variants).ToListAsync(ct);
        var items = await CatalogQueries.ToListItemsAsync(db, carts, products, ct);
        return new PagedResult<ProductListItemDto>(items, total, page, pageSize);
    }
}

public sealed record VariantDto(
    Guid Id, string Sku, string Name, decimal Price, decimal? OldPrice, int Available, bool InStock,
    IReadOnlyDictionary<string, string>? Options = null);

public sealed record ProductAttributeDto(string Code, string Name, string Value, string? Unit);

/// <summary>Группа опций для переключателей на карточке: «Память» → 128 ГБ, 256 ГБ; «Цвет» → Чёрный, Белый.</summary>
public sealed record OptionGroupDto(string Name, IReadOnlyList<string> Values);

public sealed record ProductDto(
    Guid Id, Guid CategoryId, string Name, string Slug, string? Description,
    IReadOnlyList<string> Images, ProductStatus Status, IReadOnlyList<VariantDto> Variants,
    Guid? BrandId = null, string? BrandName = null, int WarrantyMonths = 0,
    IReadOnlyList<string>? PackageContents = null,
    IReadOnlyList<ProductAttributeDto>? Attributes = null,
    IReadOnlyList<OptionGroupDto>? OptionGroups = null);

public sealed record GetProductQuery(string Slug);

public sealed class GetProductHandler(IAppDbContext db, CartService carts) : IHandler<GetProductQuery, ProductDto>
{
    public async Task<Result<ProductDto>> Handle(GetProductQuery q, CancellationToken ct)
    {
        var slug = q.Slug.Trim().ToLowerInvariant();
        var product = await db.Products.AsNoTracking().Include(p => p.Variants)
            .FirstOrDefaultAsync(p => p.Slug == slug && p.Status == ProductStatus.Published, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");
        return await CatalogMapper.ToDtoAsync(db, product, carts, ct);
    }
}

internal static class CatalogMapper
{
    public static async Task<ProductDto> ToDtoAsync(IAppDbContext db, Product product, CartService carts, CancellationToken ct)
    {
        var active = product.Variants.Where(v => v.IsActive).ToList();
        var availability = await carts.GetAvailabilityAsync(active.Select(v => v.Id).ToList(), ct);

        var book = await new PricingService(db).LoadAsync(ct);
        var variants = active
            .Select(v => (Variant: v, Price: book.For(product, v)))
            .OrderBy(x => x.Price.Price)
            .Select(x =>
            {
                var v = x.Variant;
                var available = Math.Max(0, availability.GetValueOrDefault(v.Id));
                return new VariantDto(v.Id, v.Sku, v.Name, x.Price.Price, x.Price.OldPrice, available, available > 0, v.Options);
            })
            .ToList();

        var groups = active
            .SelectMany(v => v.Options)
            .GroupBy(o => o.Key)
            .Select(g => new OptionGroupDto(g.Key, g.Select(o => o.Value).Distinct().ToList()))
            .ToList();

        string? brandName = null;
        if (product.BrandId is { } bid) brandName = await db.Brands.AsNoTracking().Where(b => b.Id == bid).Select(b => b.Name).FirstOrDefaultAsync(ct);

        var attrs = await (from v in db.ProductAttributeValues.AsNoTracking()
                           join d in db.AttributeDefinitions.AsNoTracking() on v.AttributeId equals d.Id
                           where v.ProductId == product.Id
                           orderby d.SortOrder, d.Name
                           select new { d.Code, d.Name, d.Type, d.Unit, v.Value }).ToListAsync(ct);

        var attributes = attrs.Select(a => new ProductAttributeDto(a.Code, a.Name,
            a.Type == AttributeType.Bool ? (a.Value == "true" ? "да" : "нет") : a.Value, a.Unit)).ToList();

        return new ProductDto(product.Id, product.CategoryId, product.Name, product.Slug, product.Description,
            product.ImageUrls, product.Status, variants, product.BrandId, brandName, product.WarrantyMonths,
            product.PackageContents, attributes, groups);
    }
}
