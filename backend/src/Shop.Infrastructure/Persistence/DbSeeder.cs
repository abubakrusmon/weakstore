using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Delivery;
using Shop.Domain.Marketing;
using Shop.Domain.Users;

namespace Shop.Infrastructure.Persistence;

public sealed class DbSeeder(AppDbContext db, IPasswordHasher hasher, IConfiguration config, ILogger<DbSeeder> logger,
    IHostEnvironment? environment = null)
{
    /// <summary>Пароль из appsettings.Development.json: он есть в репозитории.</summary>
    private const string DefaultDevPassword = "ChangeMe-Dev-12345";

    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedSuperAdminAsync(ct);
        await SeedRoleTemplatesAsync(ct);
        await SeedWarehouseAsync(ct);
        await SeedBonusSettingsAsync(ct);
        if (config.GetValue<bool>("Seed:DemoData"))
        {
            await SeedDemoDataAsync(ct);
            await SeedExtraDemoProductsAsync(ct);
        }
    }

    /// <summary>Первый супер-админ создаётся из конфигурации (Seed:SuperAdmin:Email / Password).</summary>
    private async Task SeedSuperAdminAsync(CancellationToken ct)
    {
        if (await db.Users.AnyAsync(u => u.Type == UserType.SuperAdmin, ct)) return;

        var email = config["Seed:SuperAdmin:Email"];
        var password = config["Seed:SuperAdmin:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Супер-админа нет в базе, а Seed:SuperAdmin:Email / Password не заданы. Войти в панель будет невозможно.");
            return;
        }
        var production = environment?.IsProduction() == true;
        if (production)
        {
            // В Production пароль берётся только из переменной окружения: в файлах настроек секретов быть не должно.
            if (Environment.GetEnvironmentVariable("Seed__SuperAdmin__Password") != password)
                throw new InvalidOperationException("В Production пароль супер-админа задаётся переменной окружения Seed__SuperAdmin__Password.");
            if (password.Contains("change", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Пароль супер-админа оставлен значением из примера.");
        }
        if (password.Length < 12) throw new InvalidOperationException("Пароль супер-админа в Seed:SuperAdmin:Password должен быть не короче 12 символов.");

        var user = User.Create(UserType.SuperAdmin, config["Seed:SuperAdmin:Name"] ?? "Супер-админ", email, null, hasher.Hash(password),
            // Временным считается любой пароль из настроек в Production и пароль по умолчанию где угодно.
            mustChangePassword: production || password == DefaultDevPassword);
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("Создан первый супер-админ: {Email}", email);
    }

    private async Task SeedRoleTemplatesAsync(CancellationToken ct)
    {
        if (await db.RoleTemplates.AnyAsync(ct)) return;

        db.RoleTemplates.AddRange(
            RoleTemplate.Create("Менеджер заказов", "Работа с заказами и диспетчеризация курьеров",
            [
                Permissions.Orders.View, Permissions.Orders.Edit, Permissions.Orders.Cancel, Permissions.Orders.AssignCourier,
                Permissions.Payments.View, Permissions.Couriers.View, Permissions.Customers.View
            ]),
            RoleTemplate.Create("Контент-менеджер", "Каталог и контент без доступа к ценам",
            [
                Permissions.Products.View, Permissions.Products.Create, Permissions.Products.Edit,
                Permissions.Products.ManageCategories, Permissions.Content.ManagePages, Permissions.Content.ModerateReviews,
                Permissions.Marketing.ManageBanners
            ]),
            RoleTemplate.Create("Маркетолог", "Промокоды, скидки, бонусы и отчёты по продажам",
            [
                Permissions.Marketing.ManagePromo, Permissions.Marketing.ManageDiscounts, Permissions.Marketing.ManageBonuses,
                Permissions.Marketing.ManageBanners, Permissions.Reports.Sales
            ]),
            RoleTemplate.Create("Логист", "Курьеры, зоны и слоты доставки, склад",
            [
                Permissions.Couriers.View, Permissions.Couriers.Manage, Permissions.Couriers.Tariffs,
                Permissions.Delivery.ManageZones, Permissions.Delivery.ManageSlots, Permissions.Orders.View,
                Permissions.Orders.AssignCourier, Permissions.Stock.View, Permissions.Stock.Adjust, Permissions.Reports.Delivery
            ]));
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedBonusSettingsAsync(CancellationToken ct)
    {
        if (await db.BonusSettings.AnyAsync(ct)) return;
        db.BonusSettings.Add(BonusSettings.Default());
        await db.SaveChangesAsync(ct);
    }

    private async Task SeedWarehouseAsync(CancellationToken ct)
    {
        if (await db.Warehouses.AnyAsync(ct)) return;
        db.Warehouses.Add(Warehouse.Create("Основной склад", null));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Тестовые данные для разработки: категория, товар, зона доставки и слоты на ближайшие дни.</summary>
    private async Task SeedDemoDataAsync(CancellationToken ct)
    {
        if (await db.Categories.AnyAsync(ct)) return;

        var warehouse = await db.Warehouses.FirstAsync(ct);

        var phones = Category.Create("Смартфоны", "phones", null, 1);
        var watches = Category.Create("Умные часы", "watches", null, 2);
        var audio = Category.Create("Наушники", "headphones", null, 3);
        var power = Category.Create("Зарядные устройства", "chargers", null, 4);
        var accessories = Category.Create("Аксессуары", "accessories", null, 5);
        db.Categories.AddRange(phones, watches, audio, power, accessories);

        // (категория, название, slug, [(sku, вариант, цена, старая цена, остаток)])
        var demo = new (Category Cat, string Name, string Slug, (string Sku, string Variant, decimal Price, decimal? Old, int Qty)[] Variants)[]
        {
            (phones, "Смартфон WeakPhone X", "weakphone-x", [("WPX-128-BLK", "128 ГБ, чёрный", 29990m, 34990m, 25), ("WPX-256-WHT", "256 ГБ, белый", 34990m, null, 10)]),
            (phones, "Смартфон WeakPhone Pro", "weakphone-pro", [("WPP-256-BLU", "256 ГБ, синий", 64990m, 69990m, 12), ("WPP-512-BLK", "512 ГБ, чёрный", 79990m, null, 6)]),
            (phones, "Смартфон WeakPhone Lite", "weakphone-lite", [("WPL-64-GRY", "64 ГБ, серый", 12990m, null, 40)]),
            (phones, "Смартфон Nova S5", "nova-s5", [("NS5-128-GRN", "128 ГБ, зелёный", 21990m, 24990m, 18)]),
            (phones, "Смартфон Nova S5 Ultra", "nova-s5-ultra", [("NS5U-256-BLK", "256 ГБ, чёрный", 54990m, null, 0)]),
            (phones, "Кнопочный телефон Classic 2", "classic-2", [("CL2-BLK", "чёрный", 2490m, null, 60)]),
            (watches, "Умные часы WeakWatch 3", "weakwatch-3", [("WW3-42-BLK", "42 мм, чёрные", 15990m, 18990m, 20), ("WW3-46-SLV", "46 мм, серебро", 17990m, null, 14)]),
            (watches, "Фитнес-браслет Band 9", "band-9", [("B9-BLK", "чёрный", 3990m, null, 50)]),
            (audio, "Наушники WeakBuds", "weakbuds", [("WB-WHT", "белые", 5990m, 7490m, 35)]),
            (audio, "Наушники WeakBuds Max", "weakbuds-max", [("WBM-BLK", "чёрные", 12990m, null, 9)]),
            (power, "Зарядное устройство 65 Вт", "charger-65w", [("CH65", "USB-C, 65 Вт", 2290m, null, 80)]),
            (power, "Внешний аккумулятор 20000 мАч", "powerbank-20k", [("PB20K", "20000 мАч", 2990m, 3490m, 45)]),
            (accessories, "Защитное стекло для WeakPhone X", "glass-wpx", [("GL-WPX", "прозрачное", 790m, null, 120)]),
            (accessories, "Чехол для WeakPhone Pro", "case-wpp", [("CS-WPP-BLK", "чёрный", 1290m, 1590m, 70), ("CS-WPP-BLU", "синий", 1290m, null, 30)]),
            (accessories, "Кабель USB-C 1 м", "cable-usbc", [("CB-C1", "1 м", 490m, null, 200)]),
        };

        var weak = Brand.Create("Weak");
        var nova = Brand.Create("Nova");
        db.Brands.AddRange(weak, nova);

        // Характеристики категории «Смартфоны»: по ним работают фильтры и сравнение.
        var ram = AttributeDefinition.Create(phones.Id, "ram", "Оперативная память", AttributeType.Choice, "ГБ", true, true, 1, ["4", "6", "8", "12"]);
        var screen = AttributeDefinition.Create(phones.Id, "screen", "Диагональ экрана", AttributeType.Number, "\"", true, true, 2, null);
        var nfc = AttributeDefinition.Create(phones.Id, "nfc", "NFC", AttributeType.Bool, null, true, true, 3, null);
        db.AttributeDefinitions.AddRange(ram, screen, nfc);
        var phoneSpecs = new Dictionary<string, (string Ram, string Screen, string Nfc)>
        {
            ["weakphone-x"] = ("8", "6.4", "true"),
            ["weakphone-pro"] = ("12", "6.7", "true"),
            ["weakphone-lite"] = ("4", "6.1", "false"),
            ["nova-s5"] = ("8", "6.5", "true"),
            ["nova-s5-ultra"] = ("12", "6.8", "true"),
        };

        Product? wpx = null, wpp = null;
        foreach (var d in demo)
        {
            var brand = d.Name.Contains("Nova") ? nova : d.Name.Contains("Weak") ? weak : null;
            var product = Product.Create(d.Cat.Id, brand?.Id, d.Name, d.Slug, "Демонстрационный товар");
            product.SetDetails(d.Cat == phones || d.Cat == watches ? 12 : 6, d.Cat == phones ? ["Смартфон", "Кабель USB-C", "Скрепка для SIM", "Документация"] : []);
            db.Products.Add(product);
            if (d.Slug == "weakphone-x") wpx = product;
            if (d.Slug == "weakphone-pro") wpp = product;
            if (phoneSpecs.TryGetValue(d.Slug, out var s))
            {
                db.ProductAttributeValues.Add(ProductAttributeValue.Create(product.Id, ram.Id, s.Ram));
                db.ProductAttributeValues.Add(ProductAttributeValue.Create(product.Id, screen.Id, s.Screen));
                db.ProductAttributeValues.Add(ProductAttributeValue.Create(product.Id, nfc.Id, s.Nfc));
            }
            foreach (var v in d.Variants)
            {
                // «Память × цвет» из названия варианта: «128 ГБ, чёрный».
                var parts = v.Variant.Split(", ");
                var options = d.Cat == phones && parts.Length == 2
                    ? new Dictionary<string, string> { ["memory"] = parts[0], ["color"] = parts[1] }
                    : null;
                var variant = product.AddVariant(v.Sku, v.Variant, v.Price, v.Old, 190, options);
                if (v.Qty > 0) db.Stocks.Add(Stock.Create(variant.Id, warehouse.Id, v.Qty, 3));
            }
            product.SetStatus(ProductStatus.Published);
        }

        // Аксессуары подходят к конкретным моделям.
        var byslug = db.Products.Local.ToDictionary(p => p.Slug);
        if (wpx is not null) db.ProductCompatibilities.Add(ProductCompatibility.Create(byslug["glass-wpx"].Id, wpx.Id));
        if (wpp is not null) db.ProductCompatibilities.Add(ProductCompatibility.Create(byslug["case-wpp"].Id, wpp.Id));
        foreach (var acc in new[] { "charger-65w", "cable-usbc", "powerbank-20k" })
            foreach (var model in new[] { wpx, wpp })
                if (model is not null) db.ProductCompatibilities.Add(ProductCompatibility.Create(byslug[acc].Id, model.Id));

        var zone = DeliveryZone.Create("Центр", 300m, 5000m, 500m);
        db.DeliveryZones.Add(zone);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        for (var d = 0; d < 5; d++)
            foreach (var (from, to) in new[] { (10, 12), (12, 14), (14, 16), (16, 18), (18, 20) })
                db.DeliverySlots.Add(DeliverySlot.Create(zone.Id, today.AddDays(d), new TimeOnly(from, 0), new TimeOnly(to, 0), 5));

        // Маркетинг: промокоды, акция, подборка и баннер
        db.PromoCodes.Add(PromoCode.Create("WELCOME10", PromoType.Percent, 10, 3000m, null, null, null, Guid.Empty,
            perUserLimit: 1, maxDiscountAmount: 3000m, firstOrderOnly: true));
        db.PromoCodes.Add(PromoCode.Create("FREESHIP", PromoType.FreeDelivery, 0, 1000m, null, null, null, Guid.Empty));
        db.Promotions.Add(Promotion.Create("Неделя аксессуаров", 15, null, DateTime.UtcNow.AddDays(14), null,
            new[] { "cable-usbc", "charger-65w" }.Where(byslug.ContainsKey).Select(s => byslug[s].Id), Guid.Empty));
        db.Collections.Add(Collection.Create("Хиты продаж", "hits", "Самое популярное в WeakStore", 1,
            new[] { "weakphone-x", "weakphone-pro", "charger-65w" }.Where(byslug.ContainsKey).Select(s => byslug[s].Id)));
        db.Banners.Add(Banner.Create("Новая линейка WeakPhone", "/banners/weakphone.jpg", "/catalog/phones", 1, null, null));

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Добавлены демонстрационные данные");
    }

    /// <summary>
    /// Ещё 50 демонстрационных товаров, чтобы каталог выглядел наполненным. Работает и на уже созданной базе:
    /// если товары уже добавлены (есть slug «orbit-a1») — ничего не делает.
    /// </summary>
    private async Task SeedExtraDemoProductsAsync(CancellationToken ct)
    {
        if (await db.Products.AnyAsync(p => p.Slug == "orbit-a1", ct)) return;

        var cats = await db.Categories.ToDictionaryAsync(c => c.Slug, ct);
        foreach (var slug in new[] { "phones", "watches", "headphones", "chargers", "accessories" })
            if (!cats.ContainsKey(slug)) return;
        var warehouse = await db.Warehouses.FirstAsync(ct);
        var rnd = new Random(2026);

        void Add(string catSlug, string name, string slug, string sku, string variant, decimal price, bool sale, bool phone)
        {
            var cat = cats[catSlug];
            var product = Product.Create(cat.Id, null, name, slug, "Демонстрационный товар");
            product.SetDetails(phone || catSlug == "watches" ? 12 : 6, phone ? ["Смартфон", "Кабель USB-C", "Скрепка для SIM", "Документация"] : []);
            db.Products.Add(product);
            var parts = variant.Split(", ");
            var options = phone && parts.Length == 2 ? new Dictionary<string, string> { ["memory"] = parts[0], ["color"] = parts[1] } : null;
            var old = sale ? Math.Round(price * 1.15m / 10m) * 10m : (decimal?)null;
            var v = product.AddVariant(sku, variant, price, old, 190, options);
            db.Stocks.Add(Stock.Create(v.Id, warehouse.Id, rnd.Next(5, 80), 3));
            product.SetStatus(ProductStatus.Published);
        }

        for (var i = 1; i <= 14; i++)
            Add("phones", $"Смартфон Orbit A{i}", $"orbit-a{i}", $"ORB-A{i}", i % 2 == 0 ? "256 ГБ, синий" : "128 ГБ, чёрный", 7990m + i * 2300m, i % 3 == 0, true);
        for (var i = 1; i <= 6; i++)
            Add("watches", $"Умные часы Pulse P{i}", $"pulse-p{i}", $"PLS-P{i}", i % 2 == 0 ? "46 мм, серебро" : "42 мм, чёрные", 3490m + i * 1800m, i % 2 == 1, false);
        for (var i = 1; i <= 8; i++)
            Add("headphones", $"Наушники Echo E{i}", $"echo-e{i}", $"ECH-E{i}", i % 2 == 0 ? "чёрные" : "белые", 1490m + i * 700m, i % 3 == 1, false);
        for (var i = 1; i <= 8; i++)
            Add("chargers", $"Зарядное устройство Volt V{i}", $"volt-v{i}", $"VLT-V{i}", $"USB-C, {20 + i * 10} Вт", 690m + i * 260m, i % 4 == 0, false);
        for (var i = 1; i <= 14; i++)
            Add("accessories", i % 2 == 0 ? $"Чехол Shell S{i}" : $"Защитное стекло Guard G{i}", i % 2 == 0 ? $"shell-s{i}" : $"guard-g{i}", i % 2 == 0 ? $"SHL-S{i}" : $"GRD-G{i}", i % 2 == 0 ? "чёрный" : "прозрачное", 390m + i * 85m, i % 5 == 0, false);

        await db.SaveChangesAsync(ct);
        logger.LogInformation("Добавлены 50 дополнительных демонстрационных товаров");
    }
}
