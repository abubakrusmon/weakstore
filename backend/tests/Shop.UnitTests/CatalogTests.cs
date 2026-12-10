using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Catalog;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;
using Shop.Infrastructure.Services;

namespace Shop.UnitTests;

internal sealed class SuperPermissions(Guid userId) : IPermissionService
{
    public Task<PermissionSnapshot?> GetAsync(Guid id, CancellationToken ct = default) =>
        Task.FromResult<PermissionSnapshot?>(new PermissionSnapshot(userId, UserType.SuperAdmin, true, new HashSet<string>(), null));
    public void Invalidate(Guid id) { }
}

public class CatalogTests
{
    private sealed class Ctx : IDisposable
    {
        public Env E { get; } = new();
        public SuperPermissions Perm { get; }
        public Guid AdminId { get; } = Guid.NewGuid();
        public Ctx()
        {
            Perm = new SuperPermissions(AdminId);
            E.Current.UserId = AdminId;
            E.Current.Type = UserType.SuperAdmin;
        }
        public AuditLogger Audit => new(E.Db, E.Current);
        public CartService Carts => new(E.Db, E.Current);
        public AppDbContext Db => E.Db;

        public async Task<Category> Cat(string name, string slug, Guid? parent = null)
        {
            var c = Category.Create(name, slug, parent);
            Db.Categories.Add(c);
            await Db.SaveChangesAsync();
            return c;
        }

        public async Task<Product> Prod(Category cat, string name, string slug, Brand? brand = null, decimal price = 1000m, int qty = 5)
        {
            var wh = Db.Warehouses.FirstOrDefault();
            if (wh is null) { wh = Warehouse.Create("Склад", null); Db.Warehouses.Add(wh); }
            var p = Product.Create(cat.Id, brand?.Id, name, slug, null);
            Db.Products.Add(p);
            var v = p.AddVariant("SKU-" + slug, "стандарт", price, null);
            Db.Stocks.Add(Stock.Create(v.Id, wh.Id, qty));
            p.SetStatus(ProductStatus.Published);
            await Db.SaveChangesAsync();
            return p;
        }

        public async Task<IReadOnlyList<ProductListItemDto>> Search(string text)
        {
            var r = await new ListProductsHandler(Db, Carts).Handle(new ListProductsQuery(null, text, null, null, false, null), default);
            Assert.True(r.IsSuccess);
            return r.Value!.Items;
        }

        public void Dispose() => E.Dispose();
    }

    // ---------- Категории ----------

    [Fact]
    public async Task Category_can_be_edited_and_moved()
    {
        using var c = new Ctx();
        var a = await c.Cat("Аксессуары", "acc");
        var b = await c.Cat("Чехлы", "cases");
        var h = new SaveCategoryHandler(c.Db, c.Audit);

        var r = await h.Handle(new SaveCategoryCommand(b.Id, a.Id, "Чехлы и бамперы", "cases", 3), default);
        Assert.True(r.IsSuccess);
        Assert.Equal(a.Id, r.Value!.ParentId);
        Assert.Equal("Чехлы и бамперы", r.Value.Name);
    }

    [Fact]
    public async Task Category_cannot_move_into_own_subtree()
    {
        using var c = new Ctx();
        var a = await c.Cat("A", "a");
        var b = await c.Cat("B", "b", a.Id);
        var h = new SaveCategoryHandler(c.Db, c.Audit);

        var r = await h.Handle(new SaveCategoryCommand(a.Id, b.Id, "A", "a", 0), default);
        Assert.False(r.IsSuccess);
        Assert.Equal("category_cycle", r.Error!.Code);

        var self = await h.Handle(new SaveCategoryCommand(a.Id, a.Id, "A", "a", 0), default);
        Assert.False(self.IsSuccess);
    }

    [Fact]
    public async Task Category_slug_must_be_unique_on_edit()
    {
        using var c = new Ctx();
        await c.Cat("A", "a");
        var b = await c.Cat("B", "b");
        var r = await new SaveCategoryHandler(c.Db, c.Audit).Handle(new SaveCategoryCommand(b.Id, null, "B", "a", 0), default);
        Assert.Equal(ErrorType.Conflict, r.Error!.Type);
    }

    [Fact]
    public async Task Category_delete_requires_empty()
    {
        using var c = new Ctx();
        var a = await c.Cat("A", "a");
        var child = await c.Cat("B", "b", a.Id);
        await c.Prod(child, "Товар", "tovar");
        var h = new DeleteCategoryHandler(c.Db, c.Audit);

        Assert.Equal("category_has_children", (await h.Handle(new DeleteCategoryCommand(a.Id), default)).Error!.Code);
        Assert.Equal("category_has_products", (await h.Handle(new DeleteCategoryCommand(child.Id), default)).Error!.Code);

        var empty = await c.Cat("Пустая", "empty");
        Assert.True((await h.Handle(new DeleteCategoryCommand(empty.Id), default)).IsSuccess);
        Assert.Null(c.Db.Categories.FirstOrDefault(x => x.Id == empty.Id));
    }

    // ---------- Бренды ----------

    [Fact]
    public async Task Brand_create_rename_and_duplicates()
    {
        using var c = new Ctx();
        var h = new SaveBrandHandler(c.Db, c.Audit);
        var created = await h.Handle(new SaveBrandCommand(null, "Apple"), default);
        Assert.True(created.IsSuccess);
        Assert.Equal(ErrorType.Conflict, (await h.Handle(new SaveBrandCommand(null, "apple"), default)).Error!.Type);

        var renamed = await h.Handle(new SaveBrandCommand(created.Value!.Id, "Samsung"), default);
        Assert.Equal("Samsung", renamed.Value!.Name);
        Assert.False((await h.Handle(new SaveBrandCommand(null, "  "), default)).IsSuccess);
    }

    [Fact]
    public async Task Brand_with_products_cannot_be_deleted()
    {
        using var c = new Ctx();
        var brand = Brand.Create("Nova");
        c.Db.Brands.Add(brand);
        var cat = await c.Cat("Телефоны", "phones");
        await c.Prod(cat, "Nova 1", "nova-1", brand);

        var r = await new DeleteBrandHandler(c.Db, c.Audit).Handle(new DeleteBrandCommand(brand.Id), default);
        Assert.Equal("brand_has_products", r.Error!.Code);
    }

    // ---------- Характеристики ----------

    private static SaveAttributeDefinitionCommand Attr(Guid cat, string code, AttributeType type, IReadOnlyList<string>? options = null) =>
        new(null, cat, code, code, type, null, true, true, 0, options);

    [Fact]
    public async Task Attribute_values_are_validated_by_type()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        var p = await c.Prod(cat, "Phone", "phone");
        var save = new SaveAttributeDefinitionHandler(c.Db, c.Audit);
        Assert.True((await save.Handle(Attr(cat.Id, "ram", AttributeType.Choice, ["4", "8"]), default)).IsSuccess);
        Assert.True((await save.Handle(Attr(cat.Id, "screen", AttributeType.Number), default)).IsSuccess);
        Assert.True((await save.Handle(Attr(cat.Id, "nfc", AttributeType.Bool), default)).IsSuccess);

        var set = new SetProductAttributesHandler(c.Db, c.Perm, c.E.Current, c.Audit);
        var ok = await set.Handle(new SetProductAttributesCommand(p.Id,
            new Dictionary<string, string?> { ["ram"] = "8", ["screen"] = "6,5", ["nfc"] = "да" }), default);
        Assert.True(ok.IsSuccess, ok.Error?.Message);
        Assert.Equal(3, ok.Value!.Count);

        var badChoice = await set.Handle(new SetProductAttributesCommand(p.Id, new Dictionary<string, string?> { ["ram"] = "16" }), default);
        Assert.Equal(ErrorType.Validation, badChoice.Error!.Type);
        var badNumber = await set.Handle(new SetProductAttributesCommand(p.Id, new Dictionary<string, string?> { ["screen"] = "большой" }), default);
        Assert.False(badNumber.IsSuccess);
        var unknown = await set.Handle(new SetProductAttributesCommand(p.Id, new Dictionary<string, string?> { ["zzz"] = "1" }), default);
        Assert.False(unknown.IsSuccess);

        // пустое значение убирает характеристику
        var cleared = await set.Handle(new SetProductAttributesCommand(p.Id, new Dictionary<string, string?> { ["nfc"] = "" }), default);
        Assert.Equal(2, cleared.Value!.Count);
    }

    [Fact]
    public async Task Attribute_code_unique_and_type_locked_when_used()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        var p = await c.Prod(cat, "Phone", "phone");
        var save = new SaveAttributeDefinitionHandler(c.Db, c.Audit);
        var def = (await save.Handle(Attr(cat.Id, "ram", AttributeType.Text), default)).Value!;
        Assert.Equal(ErrorType.Conflict, (await save.Handle(Attr(cat.Id, "ram", AttributeType.Text), default)).Error!.Type);

        await new SetProductAttributesHandler(c.Db, c.Perm, c.E.Current, c.Audit)
            .Handle(new SetProductAttributesCommand(p.Id, new Dictionary<string, string?> { ["ram"] = "8 ГБ" }), default);

        var change = await save.Handle(new SaveAttributeDefinitionCommand(def.Id, cat.Id, "ram", "ram", AttributeType.Number, null, true, true, 0, null), default);
        Assert.Equal("attribute_type_locked", change.Error!.Code);
    }

    // ---------- Фильтры и поиск ----------

    [Fact]
    public async Task Filters_by_brand_attribute_and_price()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        var weak = Brand.Create("Weak"); var nova = Brand.Create("Nova");
        c.Db.Brands.AddRange(weak, nova);
        await new SaveAttributeDefinitionHandler(c.Db, c.Audit).Handle(Attr(cat.Id, "ram", AttributeType.Choice, ["4", "8", "12"]), default);
        var p1 = await c.Prod(cat, "Weak X", "weak-x", weak, 20000m);
        var p2 = await c.Prod(cat, "Nova S", "nova-s", nova, 40000m);
        var p3 = await c.Prod(cat, "Nova Pro", "nova-pro", nova, 60000m);
        var set = new SetProductAttributesHandler(c.Db, c.Perm, c.E.Current, c.Audit);
        foreach (var (p, ram) in new[] { (p1, "4"), (p2, "8"), (p3, "12") })
            await set.Handle(new SetProductAttributesCommand(p.Id, new Dictionary<string, string?> { ["ram"] = ram }), default);

        var list = new ListProductsHandler(c.Db, c.Carts);
        async Task<string[]> Run(ListProductsQuery q) => (await list.Handle(q, default)).Value!.Items.Select(i => i.Slug).OrderBy(x => x).ToArray();

        Assert.Equal(["nova-pro", "nova-s"], await Run(new ListProductsQuery("phones", null, null, null, false, null, Brands: nova.Id.ToString())));
        Assert.Equal(["nova-pro", "weak-x"], await Run(new ListProductsQuery("phones", null, null, null, false, null, Attrs: "ram:4;ram:12")));
        Assert.Equal(["nova-pro"], await Run(new ListProductsQuery("phones", null, null, null, false, null, Brands: nova.Id.ToString(), Attrs: "ram:12")));
        Assert.Equal(["nova-s"], await Run(new ListProductsQuery("phones", null, 30000m, 50000m, false, null)));

        var filters = (await new GetCategoryFiltersHandler(c.Db).Handle(new GetCategoryFiltersQuery("phones"), default)).Value!;
        Assert.Equal(2, filters.Brands.Count);
        Assert.Equal(20000m, filters.PriceMin);
        Assert.Equal(60000m, filters.PriceMax);
        Assert.Equal(3, filters.Attributes.Single(a => a.Code == "ram").Values.Count);
    }

    [Theory]
    [InlineData("смартфоны")]
    [InlineData("смартфона")]
    [InlineData("Смартфон")]
    [InlineData("смартфон  ")]
    public async Task Search_understands_russian_word_forms(string query)
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        await c.Prod(cat, "Смартфон WeakPhone X", "wpx");
        await c.Prod(cat, "Чехол для кабеля", "case");
        Assert.Equal(["wpx"], (await c.Search(query)).Select(i => i.Slug).ToArray());
    }

    [Fact]
    public async Task Search_tolerates_typos_but_not_wild_guesses()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Наушники", "audio");
        await c.Prod(cat, "Наушники WeakBuds", "buds");
        await c.Prod(cat, "Зарядное устройство", "charger");

        Assert.Contains("buds", (await c.Search("науишники")).Select(i => i.Slug));      // пропущена буква
        Assert.Contains("buds", (await c.Search("наушнеки")).Select(i => i.Slug));       // заменена буква
        Assert.Empty(await c.Search("холодильник"));
    }

    [Fact]
    public async Task Search_requires_all_words()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        await c.Prod(cat, "Смартфон Nova", "nova");
        await c.Prod(cat, "Смартфон Weak", "weak");
        Assert.Equal(["nova"], (await c.Search("смартфоны nova")).Select(i => i.Slug).ToArray());
    }

    [Fact]
    public void SearchText_stems_and_distance()
    {
        Assert.Equal(SearchText.Stem("смартфоны"), SearchText.Stem("смартфона"));
        Assert.Equal(1, SearchText.Distance("наушники", "науишники", 2));
        Assert.True(SearchText.Distance("кот", "слон", 1) > 1);
    }

    // ---------- Варианты, опции, карточка ----------

    [Fact]
    public async Task Variants_with_memory_and_color_make_option_groups()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        var p = await c.Prod(cat, "Phone", "phone");
        var add = new AddVariantHandler(c.Db, c.Perm, c.E.Current, c.Audit);
        Dictionary<string, string> O(string m, string col) => new() { ["memory"] = m, ["color"] = col };

        Assert.True((await add.Handle(new AddVariantCommand(p.Id, "P-128-B", "128, чёрный", 30000, null, 190, 5, O("128 ГБ", "Чёрный")), default)).IsSuccess);
        Assert.True((await add.Handle(new AddVariantCommand(p.Id, "P-256-B", "256, чёрный", 35000, null, 190, 5, O("256 ГБ", "Чёрный")), default)).IsSuccess);
        Assert.True((await add.Handle(new AddVariantCommand(p.Id, "P-128-W", "128, белый", 30000, null, 190, 0, O("128 ГБ", "Белый")), default)).IsSuccess);

        var dup = await add.Handle(new AddVariantCommand(p.Id, "P-DUP", "дубль", 1, null, 0, 0, O("128 ГБ", "Чёрный")), default);
        Assert.Equal("variant_options_duplicate", dup.Error!.Code);
        var sku = await add.Handle(new AddVariantCommand(p.Id, "P-128-B", "ещё", 1, null, 0, 0, null), default);
        Assert.Equal(ErrorType.Conflict, sku.Error!.Type);

        var dto = (await new GetProductHandler(c.Db, c.Carts).Handle(new GetProductQuery("phone"), default)).Value!;
        Assert.Equal(4, dto.Variants.Count);
        var memory = dto.OptionGroups!.Single(g => g.Name == "memory");
        Assert.Equal(["128 ГБ", "256 ГБ"], memory.Values.OrderBy(x => x).ToArray());
        Assert.Equal(2, dto.OptionGroups!.Single(g => g.Name == "color").Values.Count);
        Assert.Equal(1000m, (await new ListProductsHandler(c.Db, c.Carts).Handle(new ListProductsQuery(null, null, null, null, false, null), default)).Value!.Items[0].PriceFrom);
    }

    [Fact]
    public async Task Warranty_and_package_contents_are_saved()
    {
        using var c = new Ctx();
        var cat = await c.Cat("Телефоны", "phones");
        var p = await c.Prod(cat, "Phone", "phone");
        var h = new SetProductDetailsHandler(c.Db, c.Perm, c.E.Current, c.Audit);

        var r = await h.Handle(new SetProductDetailsCommand(p.Id, 24, ["Телефон", "Кабель", "Зарядка"]), default);
        Assert.True(r.IsSuccess);
        var dto = (await new GetProductHandler(c.Db, c.Carts).Handle(new GetProductQuery("phone"), default)).Value!;
        Assert.Equal(24, dto.WarrantyMonths);
        Assert.Equal(3, dto.PackageContents!.Count);
        Assert.False((await h.Handle(new SetProductDetailsCommand(p.Id, -1, null), default)).IsSuccess);
    }

    // ---------- Совместимость ----------

    [Fact]
    public async Task Accessory_compatibility_both_directions()
    {
        using var c = new Ctx();
        var phones = await c.Cat("Телефоны", "phones");
        var acc = await c.Cat("Аксессуары", "acc");
        var m1 = await c.Prod(phones, "Phone One", "one");
        var m2 = await c.Prod(phones, "Phone Two", "two");
        var glass = await c.Prod(acc, "Стекло", "glass");
        var set = new SetCompatibilityHandler(c.Db, c.Perm, c.E.Current, c.Audit);

        Assert.True((await set.Handle(new SetCompatibilityCommand(glass.Id, [m1.Id, m2.Id]), default)).IsSuccess);
        Assert.False((await set.Handle(new SetCompatibilityCommand(glass.Id, [glass.Id]), default)).IsSuccess);
        Assert.Equal(ErrorType.NotFound, (await set.Handle(new SetCompatibilityCommand(glass.Id, [Guid.NewGuid()]), default)).Error!.Type);

        var get = new GetCompatibilityHandler(c.Db, c.Carts);
        var forModel = (await get.Handle(new GetCompatibilityQuery("one"), default)).Value!;
        Assert.Equal(["glass"], forModel.Accessories.Select(a => a.Slug).ToArray());
        var forAcc = (await get.Handle(new GetCompatibilityQuery("glass"), default)).Value!;
        Assert.Equal(2, forAcc.Models.Count);

        // замена списка
        await set.Handle(new SetCompatibilityCommand(glass.Id, [m2.Id]), default);
        Assert.Empty((await get.Handle(new GetCompatibilityQuery("one"), default)).Value!.Accessories);
    }

    // ---------- Сравнение ----------

    [Fact]
    public async Task Compare_marks_differences_and_rejects_mixed_categories()
    {
        using var c = new Ctx();
        var phones = await c.Cat("Телефоны", "phones");
        var watches = await c.Cat("Часы", "watches");
        await new SaveAttributeDefinitionHandler(c.Db, c.Audit).Handle(Attr(phones.Id, "ram", AttributeType.Number), default);
        await new SaveAttributeDefinitionHandler(c.Db, c.Audit).Handle(Attr(phones.Id, "nfc", AttributeType.Bool), default);
        var a = await c.Prod(phones, "A", "a");
        var b = await c.Prod(phones, "B", "b");
        var w = await c.Prod(watches, "W", "w");
        var set = new SetProductAttributesHandler(c.Db, c.Perm, c.E.Current, c.Audit);
        await set.Handle(new SetProductAttributesCommand(a.Id, new Dictionary<string, string?> { ["ram"] = "8", ["nfc"] = "true" }), default);
        await set.Handle(new SetProductAttributesCommand(b.Id, new Dictionary<string, string?> { ["ram"] = "12", ["nfc"] = "true" }), default);

        var cmp = new CompareProductsHandler(c.Db);
        var ok = (await cmp.Handle(new CompareProductsQuery("a,b"), default)).Value!;
        Assert.Equal(2, ok.Products.Count);
        Assert.True(ok.Rows.Single(r => r.Code == "ram").Differs);
        Assert.False(ok.Rows.Single(r => r.Code == "nfc").Differs);

        Assert.Equal("compare_mixed_categories", (await cmp.Handle(new CompareProductsQuery("a,w"), default)).Error!.Code);
        Assert.False((await cmp.Handle(new CompareProductsQuery("a"), default)).IsSuccess);
        Assert.Equal(ErrorType.NotFound, (await cmp.Handle(new CompareProductsQuery("a,nope"), default)).Error!.Type);
    }

    // ---------- Права ----------

    [Fact]
    public async Task Restricted_admin_cannot_edit_product_outside_scope()
    {
        using var c = new Ctx();
        var phones = await c.Cat("Телефоны", "phones");
        var p = await c.Prod(phones, "Phone", "phone");
        // FakePermissions возвращает null → доступа нет
        var h = new SetProductDetailsHandler(c.Db, new FakePermissions(), c.E.Current, c.Audit);
        var r = await h.Handle(new SetProductDetailsCommand(p.Id, 12, null), default);
        Assert.Equal(ErrorType.Forbidden, r.Error!.Type);
    }
}
