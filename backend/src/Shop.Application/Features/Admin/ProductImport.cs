using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Common;

namespace Shop.Application.Features.Admin;

// ================= Импорт и экспорт товаров и цен =================
// Строка файла — это вариант товара (артикул). Пустая ячейка означает «не менять». Остатки не импортируются:
// они меняются только складскими операциями, чтобы сохранялась история движения.

internal static class ProductFile
{
    public static readonly string[] Columns =
        ["sku", "product_slug", "product_name", "category_slug", "brand", "variant_name", "price", "old_price", "weight_grams", "status"];

    private static bool Dangerous(char c) => c is '=' or '+' or '-' or '@' or '\t' or '\r';

    public static byte[] WriteCsv(IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var text = new StringBuilder();
        void Line(IEnumerable<string> cells) => text.Append(string.Join(';', cells)).Append("\r\n");
        Line(Columns);
        foreach (var row in rows) Line(row.Select(Cell));
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];

        static string Cell(object? value)
        {
            var s = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            // Excel выполнил бы такую строку как формулу.
            if (value is string && s.Length > 0 && Dangerous(s[0])) s = "'" + s;
            return s.IndexOfAny([';', ',', '"', '\n', '\r']) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }

    public static string Unescape(string value) => value.Length > 1 && value[0] == '\'' && Dangerous(value[1]) ? value[1..] : value;

    /// <summary>CSV с разделителем «;» или «,» (определяется по заголовку), с кавычками по RFC 4180.</summary>
    public static List<IReadOnlyList<string>> ReadCsv(byte[] content, int maxRows)
    {
        string text;
        try { text = new UTF8Encoding(false, true).GetString(content).TrimStart('﻿'); }
        catch (DecoderFallbackException) { throw new InvalidDataException("CSV должен быть в кодировке UTF-8."); }

        var end = text.IndexOf('\n');
        var header = end < 0 ? text : text[..end];
        var delimiter = header.Count(c => c == ';') >= header.Count(c => c == ',') ? ';' : ',';

        var rows = new List<IReadOnlyList<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        void EndRow()
        {
            row.Add(cell.ToString());
            cell.Clear();
            rows.Add(row);
            row = [];
            if (rows.Count > maxRows + 1) throw new InvalidDataException($"Строк больше {maxRows}.");
        }
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else quoted = false;
            }
            else if (c == '"' && cell.Length == 0) quoted = true;
            else if (c == delimiter) { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n') EndRow();
            else if (c != '\r') cell.Append(c);
        }
        if (quoted) throw new InvalidDataException("В CSV не закрыта кавычка.");
        if (cell.Length > 0 || row.Count > 0) EndRow();
        return rows;
    }
}

public sealed record ImportError(int Row, string? Column, string Message);

/// <param name="Applied">true — изменения сохранены. false — это предпросмотр или в файле есть ошибки.</param>
public sealed record ImportResultDto(bool Applied, int Rows, int ProductsCreated, int VariantsCreated, int VariantsUpdated, int Unchanged,
    IReadOnlyList<ImportError> Errors);

public sealed record ImportProductsCommand(byte[] Content, bool Apply);

public sealed class ImportProductsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
    ISpreadsheet spreadsheet, IAuditLogger audit) : IHandler<ImportProductsCommand, ImportResultDto>
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxRows = 5000;
    private const int MaxErrors = 200;
    private const decimal MaxPrice = 100_000_000;

    private sealed class Row(int number, IReadOnlyDictionary<string, string> cells)
    {
        public int Number { get; } = number;
        public string? Get(string column) => cells.TryGetValue(column, out var v) && v.Length > 0 ? v : null;
    }

    public async Task<Result<ImportResultDto>> Handle(ImportProductsCommand c, CancellationToken ct)
    {
        var snapshot = current.UserId is { } id ? await permissions.GetAsync(id, ct) : null;
        if (snapshot is null) return Errors.Unauthorized();
        if (c.Content.Length > MaxBytes) return Errors.Validation("Файл слишком большой (максимум 5 МБ).", "file_too_large");

        IReadOnlyList<IReadOnlyList<string>> table;
        try
        {
            table = c.Content is [0x50, 0x4B, ..] ? spreadsheet.ReadFirstSheet(c.Content, MaxRows) : ProductFile.ReadCsv(c.Content, MaxRows);
        }
        catch (InvalidDataException ex) { return Errors.Validation(ex.Message, "bad_file"); }
        if (table.Count < 2) return Errors.Validation("В файле нет строк с данными.", "bad_file");

        var headers = table[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        var unknown = headers.Where(h => h.Length > 0 && !ProductFile.Columns.Contains(h)).ToList();
        if (unknown.Count > 0) return Errors.Validation($"Неизвестные столбцы: {string.Join(", ", unknown)}.", "bad_columns");
        if (!headers.Contains("sku")) return Errors.Validation("Нет обязательного столбца sku.", "bad_columns");
        if (headers.Where(h => h.Length > 0).GroupBy(h => h).Any(g => g.Count() > 1)) return Errors.Validation("Столбцы повторяются.", "bad_columns");

        var rows = table.Skip(1).Select((cells, i) => new Row(i + 2, headers
                .Select((h, column) => (h, v: column < cells.Count ? ProductFile.Unescape(cells[column].Trim()) : ""))
                .Where(x => x.h.Length > 0).ToDictionary(x => x.h, x => x.v)))
            .Where(r => headers.Any(h => h.Length > 0 && r.Get(h) is not null)).ToList();

        var skus = rows.Select(r => r.Get("sku")).OfType<string>().ToList();
        var slugs = rows.Select(r => r.Get("product_slug")?.ToLowerInvariant()).OfType<string>().Distinct().ToList();
        var ownerIds = await db.ProductVariants.AsNoTracking().Where(v => skus.Contains(v.Sku)).Select(v => v.ProductId).ToListAsync(ct);
        var products = await db.Products.Include(p => p.Variants).Where(p => ownerIds.Contains(p.Id) || slugs.Contains(p.Slug)).ToListAsync(ct);
        var bySku = products.SelectMany(p => p.Variants.Select(v => (v.Sku, Product: p, Variant: v)))
            .ToDictionary(x => x.Sku, x => (x.Product, x.Variant));
        var bySlug = products.ToDictionary(p => p.Slug);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(x => x.Slug, x => x.Id, ct);
        var brands = (await db.Brands.ToListAsync(ct)).GroupBy(b => b.Name.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);

        var errors = new List<ImportError>();
        var seen = new HashSet<string>();
        // Значения уровня товара не должны противоречить друг другу в строках одного товара.
        var productValues = new Dictionary<(Guid, string), string>();
        var createdProducts = new List<Product>();
        int variantsCreated = 0, variantsUpdated = 0, unchanged = 0;

        foreach (var row in rows)
        {
            var failed = false;
            void Fail(string? column, string message) { failed = true; errors.Add(new ImportError(row.Number, column, message)); }

            var sku = row.Get("sku");
            if (sku is null) { Fail("sku", "Укажите артикул."); continue; }
            if (sku.Length > 100) { Fail("sku", "Артикул длиннее 100 символов."); continue; }
            if (!seen.Add(sku)) { Fail("sku", "Артикул повторяется в файле."); continue; }

            decimal? Amount(string column)
            {
                if (row.Get(column) is not { } text) return null;
                if (decimal.TryParse(text.Replace(" ", "").Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                    && value >= 0 && value <= MaxPrice) return Math.Round(value, 2);
                Fail(column, "Нужно неотрицательное число.");
                return null;
            }
            var price = Amount("price");
            var oldPrice = Amount("old_price");
            int? weight = null;
            if (row.Get("weight_grams") is { } w)
            {
                if (int.TryParse(w, NumberStyles.None, CultureInfo.InvariantCulture, out var grams) && grams <= 1_000_000) weight = grams;
                else Fail("weight_grams", "Вес — целое число граммов.");
            }
            ProductStatus? status = null;
            if (row.Get("status") is { } s)
            {
                if (Enum.TryParse<ProductStatus>(s, true, out var parsed) && Enum.IsDefined(parsed) && !char.IsDigit(s[0])) status = parsed;
                else Fail("status", "status: Draft, Published или Hidden.");
            }
            Guid? categoryId = null;
            if (row.Get("category_slug") is { } cs)
            {
                if (categories.TryGetValue(cs.ToLowerInvariant(), out var found)) categoryId = found;
                else Fail("category_slug", "Категория не найдена.");
            }
            var name = row.Get("product_name");
            var variantName = row.Get("variant_name");
            if (name is { Length: > 300 }) Fail("product_name", "Название длиннее 300 символов.");
            if (variantName is { Length: > 200 }) Fail("variant_name", "Название варианта длиннее 200 символов.");
            var brandName = row.Get("brand");
            if (brandName is { Length: > 200 }) Fail("brand", "Название бренда длиннее 200 символов.");
            var slug = row.Get("product_slug")?.ToLowerInvariant();
            if (slug is { Length: > 300 }) Fail("product_slug", "Slug длиннее 300 символов.");
            if (failed) continue;

            Brand? brand = null;
            if (brandName is not null && !brands.TryGetValue(brandName.ToLowerInvariant(), out brand))
            {
                brand = Brand.Create(brandName);
                brands[brandName.ToLowerInvariant()] = brand;
                db.Brands.Add(brand);
            }

            try
            {
                if (bySku.TryGetValue(sku, out var found))
                {
                    var (product, variant) = found;
                    if (slug is not null && slug != product.Slug) { Fail("product_slug", "Артикул принадлежит другому товару."); continue; }
                    if (allowed is not null && (!allowed.Contains(product.CategoryId) || (categoryId is { } nc && !allowed.Contains(nc))))
                    {
                        Fail(null, "Товар или категория вне вашей области доступа.");
                        continue;
                    }

                    var priceChanges = (price is { } p && p != variant.Price) || (oldPrice is { } op && op != variant.OldPrice);
                    var variantChanges = (variantName is not null && variantName != variant.Name) || (weight is { } g && g != variant.WeightGrams);
                    var productChanges = (name is not null && name != product.Name) || (categoryId is { } cat && cat != product.CategoryId)
                        || (brand is not null && brand.Id != product.BrandId) || (status is { } st && st != product.Status);

                    if (priceChanges && !snapshot.Has(Permissions.Products.EditPrices)) { Fail("price", "Нет права на изменение цен (prices.edit)."); continue; }
                    if ((variantChanges || productChanges) && !snapshot.Has(Permissions.Products.Edit))
                    {
                        Fail(null, "Нет права на изменение товаров (products.edit).");
                        continue;
                    }
                    if (Conflicting(product.Id, ("product_name", name), ("category_slug", categoryId?.ToString()),
                            ("brand", brand?.Id.ToString()), ("status", status?.ToString())) is { } column)
                    {
                        Fail(column, "Строки одного товара задают разные значения.");
                        continue;
                    }

                    if (priceChanges) variant.ChangePrice(price ?? variant.Price, oldPrice ?? variant.OldPrice);
                    if (variantChanges) variant.Update(variant.Sku, variantName ?? variant.Name, weight ?? variant.WeightGrams);
                    if (productChanges)
                    {
                        product.Update(categoryId ?? product.CategoryId, brand?.Id ?? product.BrandId, name ?? product.Name,
                            product.Description, product.ImageUrls.ToList());
                        if (status is { } newStatus) product.SetStatus(newStatus);
                    }
                    if (priceChanges || variantChanges || productChanges) variantsUpdated++;
                    else unchanged++;
                }
                else
                {
                    if (!snapshot.Has(Permissions.Products.Create)) { Fail("sku", "Нет права на создание товаров (products.create)."); continue; }
                    if (slug is null) { Fail("product_slug", "Для нового артикула укажите product_slug."); continue; }
                    if (price is null) { Fail("price", "Для нового артикула укажите цену."); continue; }
                    if (variantName is null) { Fail("variant_name", "Для нового артикула укажите название варианта."); continue; }

                    if (!bySlug.TryGetValue(slug, out var product))
                    {
                        if (name is null) { Fail("product_name", "Для нового товара укажите название."); continue; }
                        if (categoryId is null) { Fail("category_slug", "Для нового товара укажите категорию."); continue; }
                        if (allowed is not null && !allowed.Contains(categoryId.Value)) { Fail("category_slug", "Категория вне вашей области доступа."); continue; }
                        product = Product.Create(categoryId.Value, brand?.Id, name, slug, null);
                        bySlug[slug] = product;
                        createdProducts.Add(product);
                        db.Products.Add(product);
                        Conflicting(product.Id, ("product_name", name), ("category_slug", categoryId.ToString()),
                            ("brand", brand?.Id.ToString()), ("status", status?.ToString()));
                    }
                    else
                    {
                        if (allowed is not null && !allowed.Contains(product.CategoryId)) { Fail(null, "Товар вне вашей области доступа."); continue; }
                        if (Conflicting(product.Id, ("product_name", name), ("category_slug", categoryId?.ToString()),
                                ("brand", brand?.Id.ToString()), ("status", status?.ToString())) is { } column)
                        {
                            Fail(column, "Строки одного товара задают разные значения.");
                            continue;
                        }
                    }
                    var variant = product.AddVariant(sku, variantName, price.Value, oldPrice, weight ?? 0);
                    // Товар уже отслеживается: новый вариант с заданным в коде ключом добавляется явно.
                    if (!createdProducts.Contains(product)) db.ProductVariants.Add(variant);
                    bySku[sku] = (product, variant);
                    if (status is { } newStatus) product.SetStatus(newStatus);
                    variantsCreated++;
                }
            }
            catch (DomainException ex) { Fail(null, ex.Message); }
        }

        var applied = c.Apply && errors.Count == 0;
        if (applied)
        {
            audit.Log("catalog.import", "Product", null, after: new
            {
                Rows = rows.Count, ProductsCreated = createdProducts.Count, VariantsCreated = variantsCreated, VariantsUpdated = variantsUpdated
            });
            await db.SaveChangesAsync(ct);
        }
        return new ImportResultDto(applied, rows.Count, createdProducts.Count, variantsCreated, variantsUpdated, unchanged,
            errors.Take(MaxErrors).ToList());

        string? Conflicting(Guid productId, params (string Column, string? Value)[] values)
        {
            foreach (var (column, value) in values)
            {
                if (value is null) continue;
                if (productValues.TryGetValue((productId, column), out var previous) && previous != value) return column;
                productValues[(productId, column)] = value;
            }
            return null;
        }
    }
}

/// <param name="Format">xlsx или csv.</param>
public sealed record ExportProductsQuery(string? Format);

public sealed class ExportProductsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
    ISpreadsheet spreadsheet, IAuditLogger audit) : IHandler<ExportProductsQuery, FileResult>
{
    public async Task<Result<FileResult>> Handle(ExportProductsQuery q, CancellationToken ct)
    {
        var format = q.Format?.ToLowerInvariant() ?? "xlsx";
        if (format is not ("xlsx" or "csv")) return Errors.Validation("format: xlsx или csv.", "bad_format");

        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        var query = db.Products.AsNoTracking().Include(p => p.Variants).AsQueryable();
        if (allowed is not null) query = query.Where(p => allowed.Contains(p.CategoryId));
        var products = await query.OrderBy(p => p.Name).ToListAsync(ct);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Slug, ct);
        var brands = await db.Brands.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var rows = products.SelectMany(p => p.Variants.OrderBy(v => v.Sku).Select(v => (IReadOnlyList<object?>)
        [
            v.Sku, p.Slug, p.Name, categories.GetValueOrDefault(p.CategoryId), p.BrandId is { } b ? brands.GetValueOrDefault(b) : null,
            v.Name, v.Price, v.OldPrice, v.WeightGrams, p.Status.ToString()
        ])).ToList();

        audit.Log("catalog.export", "Product", null, after: new { Rows = rows.Count, Format = format });
        await db.SaveChangesAsync(ct);
        var name = $"products-{StoreTime.Today:yyyyMMdd}.{format}";
        return format == "csv"
            ? new FileResult(ProductFile.WriteCsv(rows), FileResult.Csv, name)
            : new FileResult(spreadsheet.Write([new SheetData("products", ProductFile.Columns, rows)]), FileResult.Xlsx, name);
    }
}
