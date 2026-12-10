using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Basket;
using Shop.Application.Features.Catalog;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Marketing;
using Shop.Domain.Orders;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Shop.UnitTests;

public class MarketingTests
{
    private sealed class Ctx : IDisposable
    {
        public Env E { get; } = new();
        public AppDbContext Db => E.Db;
        public Guid UserId { get; }
        public Category Electronics { get; } = Category.Create("Электроника", "electronics");
        public Category Phones { get; private set; } = default!;
        public Category Accessories { get; } = Category.Create("Аксессуары", "accessories");
        public Product Phone { get; private set; } = default!;
        public Product Cable { get; private set; } = default!;
        public ProductVariant PhoneVariant { get; private set; } = default!;
        public ProductVariant CableVariant { get; private set; } = default!;

        public Ctx()
        {
            var user = E.AddUser(UserType.Customer, "buyer@example.com").GetAwaiter().GetResult();
            UserId = user.Id;
            E.Current.UserId = UserId;
            E.Current.Type = UserType.Customer;
            E.PayOptions.HighValueThreshold = decimal.MaxValue; // правило дорогих заказов проверяется в PaymentTests

            Phones = Category.Create("Смартфоны", "phones", Electronics.Id);
            Db.Categories.AddRange(Electronics, Phones, Accessories);

            Phone = Product.Create(Phones.Id, null, "Phone", "phone", null);
            PhoneVariant = Phone.AddVariant("PH-1", "128", 30000m, null);
            Cable = Product.Create(Accessories.Id, null, "Cable", "cable", null);
            CableVariant = Cable.AddVariant("CB-1", "1 м", 1000m, null);
            Db.Products.AddRange(Phone, Cable);
            Phone.SetStatus(ProductStatus.Published);
            Cable.SetStatus(ProductStatus.Published);

            var wh = Warehouse.Create("Основной", null);
            Db.Warehouses.Add(wh);
            Db.Stocks.Add(Stock.Create(PhoneVariant.Id, wh.Id, 10));
            Db.Stocks.Add(Stock.Create(CableVariant.Id, wh.Id, 10));
            Db.SaveChanges();
        }

        public CartService Carts => new(Db, E.Current);

        public async Task<CartDto> Add(ProductVariant v, int qty = 1) =>
            (await new AddToCartHandler(Carts, Db).Handle(new AddToCartCommand(null, v.Id, qty), default)).Value!;

        public async Task<CartDto> Promo(string? code) =>
            (await new ApplyPromoHandler(Carts).Handle(new ApplyPromoCommand(null, code), default)).Value!;

        public async Task<CartDto> Bonus(int amount) =>
            (await new SetCartBonusHandler(Carts, E.Current).Handle(new SetCartBonusCommand(null, amount), default)).Value!;

        public void AddPromo(PromoCode p) { Db.PromoCodes.Add(p); Db.SaveChanges(); }

        public void GiveBonus(int amount, int expiresInDays = 365)
        {
            Db.BonusTransactions.Add(BonusTransaction.Credit(UserId, BonusType.Adjust, amount, DateTime.UtcNow.AddDays(expiresInDays), null, "тест"));
            Db.SaveChanges();
        }

        public OrderStatusService Statuses => E.Statuses;

        public async Task<Result<CheckoutResult>> Checkout() =>
            await E.Checkout.Handle(
                new CheckoutCommand(DeliveryType.Pickup, PaymentMethod.CashOnDelivery, "Али", "+992900123456", null, null, null, null, null, null), default);

        public void Dispose() => E.Dispose();
    }

    private static PromoCode Code(string code, PromoType type = PromoType.Percent, decimal value = 10, decimal min = 0,
        int? limit = null, int? perUser = null, decimal? cap = null, bool first = false, Guid[]? cats = null, Guid[]? prods = null) =>
        PromoCode.Create(code, type, value, min, null, null, limit, Guid.NewGuid(), perUser, cap, first, cats, prods);

    // ---------- Домен ----------

    [Fact]
    public void Promo_discount_is_capped_and_validated()
    {
        var p = Code("BIG", value: 50, cap: 1000);
        Assert.Equal(1000m, p.CalculateDiscount(10000m));
        Assert.Equal(500m, p.CalculateDiscount(1000m));
        Assert.Throws<DomainException>(() => Code("X", value: 150));
        Assert.Throws<DomainException>(() => Code("X", perUser: 0));
        Assert.Throws<DomainException>(() => PromoCode.Create("X", PromoType.Percent, 10, 0, DateTime.UtcNow, DateTime.UtcNow.AddDays(-1), null, Guid.NewGuid()));
    }

    [Fact]
    public void Promo_scope_matches_product_or_category_chain()
    {
        var cat = Guid.NewGuid(); var parent = Guid.NewGuid(); var prod = Guid.NewGuid();
        Assert.True(Code("ALL").Matches(prod, [cat]));
        Assert.True(Code("C", cats: [parent]).Matches(prod, [cat, parent]));
        Assert.False(Code("C", cats: [parent]).Matches(prod, [cat]));
        Assert.True(Code("P", prods: [prod]).Matches(prod, [cat]));
    }

    [Fact]
    public void Promotion_rules()
    {
        var p = Promotion.Create("Акция", 20, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(1), null, [Guid.NewGuid()], Guid.NewGuid());
        Assert.True(p.IsRunning(DateTime.UtcNow));
        Assert.False(p.IsRunning(DateTime.UtcNow.AddDays(2)));
        Assert.Equal(800m, p.Apply(1000m));
        p.SetActive(false);
        Assert.False(p.IsRunning(DateTime.UtcNow));
        Assert.Throws<DomainException>(() => Promotion.Create("A", 20, null, null, null, null, Guid.NewGuid()));
        Assert.Throws<DomainException>(() => Promotion.Create("A", 95, null, null, null, [Guid.NewGuid()], Guid.NewGuid()));
    }

    [Fact]
    public void Bonus_max_spendable_limits()
    {
        var s = BonusSettings.Default(); // 30 %
        Assert.Equal(300, BonusService.MaxSpendable(s, 1000, 1000, 1000m));
        Assert.Equal(100, BonusService.MaxSpendable(s, 1000, 100, 1000m));
        Assert.Equal(50, BonusService.MaxSpendable(s, 50, 1000, 1000m));
        Assert.Equal(0, BonusService.MaxSpendable(s, 1000, 0, 1000m));
        s.Update(false, 5, 30, 365);
        Assert.Equal(0, BonusService.MaxSpendable(s, 1000, 1000, 1000m));
        Assert.Throws<DomainException>(() => s.Update(true, 80, 30, 365));
    }

    // ---------- Акции и цены ----------

    [Fact]
    public async Task Best_promotion_wins_and_category_tree_is_respected()
    {
        using var c = new Ctx();
        c.Db.Promotions.Add(Promotion.Create("На электронику", 10, null, null, [c.Electronics.Id], null, Guid.NewGuid()));
        c.Db.Promotions.Add(Promotion.Create("На телефон", 20, null, null, null, [c.Phone.Id], Guid.NewGuid()));
        await c.Db.SaveChangesAsync();

        var book = await new PricingService(c.Db).LoadAsync(default);
        Assert.Equal(24000m, book.For(c.Phone, c.PhoneVariant).Price);
        Assert.Equal(30000m, book.For(c.Phone, c.PhoneVariant).OldPrice);
        Assert.Equal(1000m, book.For(c.Cable, c.CableVariant).Price);

        // Отключённая и просроченная акции не действуют.
        foreach (var p in c.Db.Promotions) p.SetActive(false);
        await c.Db.SaveChangesAsync();
        Assert.Equal(30000m, (await new PricingService(c.Db).LoadAsync(default)).For(c.Phone, c.PhoneVariant).Price);
    }

    [Fact]
    public async Task Cart_and_catalog_show_promotion_price()
    {
        using var c = new Ctx();
        c.Db.Promotions.Add(Promotion.Create("-20%", 20, null, null, null, [c.Phone.Id], Guid.NewGuid()));
        await c.Db.SaveChangesAsync();

        var cart = await c.Add(c.PhoneVariant);
        Assert.Equal(24000m, cart.Items[0].Price);
        Assert.Equal(30000m, cart.Items[0].OldPrice);
        Assert.Equal("-20%", cart.Items[0].PromotionName);
        Assert.Equal(24000m, cart.Total);

        var list = await new ListProductsHandler(c.Db, c.Carts).Handle(new ListProductsQuery(null, null, null, null, false, null), default);
        Assert.Equal(24000m, list.Value!.Items.First(i => i.Slug == "phone").PriceFrom);
    }

    // ---------- Промокоды ----------

    [Fact]
    public async Task Promo_applies_only_to_matching_category()
    {
        using var c = new Ctx();
        c.AddPromo(Code("ACC10", cats: [c.Accessories.Id]));
        await c.Add(c.PhoneVariant);
        var cart = await c.Add(c.CableVariant);
        cart = await c.Promo("acc10");
        Assert.Null(cart.PromoError);
        Assert.Equal(100m, cart.Discount); // 10 % только от кабеля
        Assert.Equal(30900m, cart.Total);
    }

    [Fact]
    public async Task Promo_not_suitable_for_cart_gives_reason()
    {
        using var c = new Ctx();
        c.AddPromo(Code("PHONES", cats: [c.Phones.Id]));
        await c.Add(c.CableVariant);
        var cart = await c.Promo("PHONES");
        Assert.Contains("не подходит", cart.PromoError);
        Assert.Equal(0m, cart.Discount);
    }

    [Fact]
    public async Task Promo_min_amount_expired_and_unknown_reasons()
    {
        using var c = new Ctx();
        c.AddPromo(Code("MIN", min: 5000));
        c.AddPromo(PromoCode.Create("OLD", PromoType.Percent, 10, 0, null, DateTime.UtcNow.AddDays(-1), null, Guid.NewGuid()));
        await c.Add(c.CableVariant);
        Assert.Contains("Минимальная", (await c.Promo("MIN")).PromoError);
        Assert.Contains("истёк", (await c.Promo("OLD")).PromoError);
        Assert.Contains("не найден", (await c.Promo("NOPE")).PromoError);
    }

    [Fact]
    public async Task Promo_free_delivery_flag_and_percent_cap()
    {
        using var c = new Ctx();
        c.AddPromo(Code("SHIP", PromoType.FreeDelivery));
        c.AddPromo(Code("CAP", value: 50, cap: 500));
        await c.Add(c.PhoneVariant);
        var ship = await c.Promo("SHIP");
        Assert.True(ship.FreeDelivery);
        Assert.Equal(0m, ship.Discount);
        Assert.Equal(500m, (await c.Promo("CAP")).Discount);
    }

    [Fact]
    public async Task Promo_first_order_only_and_per_user_limit()
    {
        using var c = new Ctx();
        c.AddPromo(Code("FIRST", first: true));
        c.AddPromo(Code("ONCE", perUser: 1));
        await c.Add(c.CableVariant);

        Assert.Null((await c.Promo("FIRST")).PromoError);

        c.Db.PromoUsages.Add(new PromoUsage { PromoCodeId = c.Db.PromoCodes.First(p => p.Code == "ONCE").Id, OrderId = Guid.NewGuid(), UserId = c.UserId });
        c.Db.Orders.Add(Order.Create(c.UserId, DeliveryType.Pickup, PaymentMethod.CashOnDelivery, "А", "+79000000000", null, null, null, null, null, null, 100, 0, 0, null, "1234"));
        await c.Db.SaveChangesAsync();

        Assert.Contains("первый заказ", (await c.Promo("FIRST")).PromoError);
        Assert.Contains("уже использовали", (await c.Promo("ONCE")).PromoError);
    }

    // ---------- Бонусы ----------

    [Fact]
    public async Task Bonus_spend_uses_earliest_expiring_first_and_expired_ignored()
    {
        using var c = new Ctx();
        c.GiveBonus(100, 10);
        c.GiveBonus(100, 100);
        c.GiveBonus(500, -1); // уже сгорели
        var bonuses = new BonusService(c.Db);
        Assert.Equal(200, await bonuses.GetBalanceAsync(c.UserId, default));

        await bonuses.SpendAsync(c.UserId, 150, null, default);
        await c.Db.SaveChangesAsync();
        Assert.Equal(50, await bonuses.GetBalanceAsync(c.UserId, default));
        var lots = c.Db.BonusTransactions.Where(t => t.Amount > 0 && t.ExpiresAt > DateTime.UtcNow).OrderBy(t => t.ExpiresAt).ToList();
        Assert.Equal(0, lots[0].Remaining);
        Assert.Equal(50, lots[1].Remaining);
        await Assert.ThrowsAsync<DomainException>(() => bonuses.SpendAsync(c.UserId, 80, null, default));
    }

    [Fact]
    public async Task Cart_bonus_is_limited_by_percent_and_balance()
    {
        using var c = new Ctx();
        c.GiveBonus(20000);
        await c.Add(c.PhoneVariant); // 30 000
        var cart = await c.Bonus(20000);
        Assert.Equal(20000, cart.BonusBalance);
        Assert.Equal(9000, cart.BonusMax);      // 30 % от 30 000
        Assert.Equal(9000, cart.BonusApplied);
        Assert.Equal(21000m, cart.Total);
        Assert.Equal(1050, cart.BonusWillEarn);  // 5 % от 21 000

        cart = await c.Bonus(0);
        Assert.Equal(0, cart.BonusApplied);
        Assert.Equal(30000m, cart.Total);
    }

    [Fact]
    public async Task Guest_cannot_spend_bonus()
    {
        using var c = new Ctx();
        c.E.Current.UserId = null;
        var r = await new SetCartBonusHandler(c.Carts, c.E.Current).Handle(new SetCartBonusCommand(null, 10), default);
        Assert.False(r.IsSuccess);
        Assert.Equal(ErrorType.Unauthorized, r.Error!.Type);
    }

    [Fact]
    public async Task Checkout_applies_promo_and_bonus_and_cancel_returns_them()
    {
        using var c = new Ctx();
        c.AddPromo(Code("TEN", value: 10));
        c.GiveBonus(1000);
        await c.Add(c.PhoneVariant);
        await c.Promo("TEN");
        await c.Bonus(1000);

        var res = await c.Checkout();
        Assert.True(res.IsSuccess, res.Error?.Message);
        var dto = res.Value!.Order;
        Assert.Equal(30000m, dto.Subtotal);
        Assert.Equal(4000m, dto.Discount); // 3000 промокод + 1000 баллов
        Assert.Equal(26000m, dto.Total);

        var bonuses = new BonusService(c.Db);
        Assert.Equal(0, await bonuses.GetBalanceAsync(c.UserId, default));
        var promo = c.Db.PromoCodes.First(p => p.Code == "TEN");
        Assert.Equal(1, promo.UsedCount);
        Assert.Equal(1, c.Db.PromoUsages.Count());

        var order = await c.Db.Orders.Include(o => o.Items).Include(o => o.History).FirstAsync(o => o.Id == dto.Id);
        Assert.Equal(1000, order.BonusSpent);
        var cancel = await c.Statuses.ApplyAsync(order, OrderStatus.Cancelled, c.UserId, null, false, default);
        Assert.True(cancel.IsSuccess);
        await c.Db.SaveChangesAsync();

        Assert.Equal(1000, await bonuses.GetBalanceAsync(c.UserId, default));
        Assert.Equal(0, c.Db.PromoCodes.First(p => p.Code == "TEN").UsedCount);
        Assert.Equal(0, c.Db.PromoUsages.Count());
    }

    [Fact]
    public async Task Delivered_order_accrues_bonus_once_and_return_revokes()
    {
        using var c = new Ctx();
        await c.Add(c.PhoneVariant);
        var res = await c.Checkout();
        Assert.True(res.IsSuccess, res.Error?.Message);

        var order = await c.Db.Orders.Include(o => o.Items).Include(o => o.History).FirstAsync(o => o.Id == res.Value!.Order.Id);
        Assert.True((await c.Statuses.ApplyAsync(order, OrderStatus.Delivered, c.UserId, null, true, default)).IsSuccess);
        await c.Db.SaveChangesAsync();

        var bonuses = new BonusService(c.Db);
        Assert.Equal(1500, await bonuses.GetBalanceAsync(c.UserId, default)); // 5 % от 30 000
        Assert.Equal(1500, order.BonusAccrued);

        await bonuses.AccrueAsync(order, default); // повторно не начисляется
        await c.Db.SaveChangesAsync();
        Assert.Equal(1500, await bonuses.GetBalanceAsync(c.UserId, default));

        await bonuses.RevokeAccrualAsync(order, default);
        await c.Db.SaveChangesAsync();
        Assert.Equal(0, await bonuses.GetBalanceAsync(c.UserId, default));
    }

    // ---------- Избранное ----------

    [Fact]
    public async Task Favorites_add_list_price_drop_merge_remove()
    {
        using var c = new Ctx();
        var carts = c.Carts;
        var add = new AddFavoriteHandler(c.Db, c.E.Current, carts);
        Assert.True((await add.Handle(new AddFavoriteCommand(c.Phone.Id), default)).IsSuccess);
        Assert.True((await add.Handle(new AddFavoriteCommand(c.Phone.Id), default)).IsSuccess); // повтор безопасен
        Assert.Equal(1, c.Db.Favorites.Count());
        Assert.False((await add.Handle(new AddFavoriteCommand(Guid.NewGuid()), default)).IsSuccess);

        var list = new ListFavoritesHandler(c.Db, c.E.Current, carts);
        var items = (await list.Handle(new ListFavoritesQuery(), default)).Value!;
        Assert.False(items[0].PriceDropped);
        Assert.True(items[0].Product.InStock);

        c.PhoneVariant.ChangePrice(27000m, 30000m);
        await c.Db.SaveChangesAsync();
        items = (await list.Handle(new ListFavoritesQuery(), default)).Value!;
        Assert.True(items[0].PriceDropped);
        Assert.Equal(30000m, items[0].PriceWhenAdded);

        await new MergeFavoritesHandler(c.Db, c.E.Current, carts).Handle(new MergeFavoritesCommand([c.Phone.Id, c.Cable.Id, c.Cable.Id]), default);
        Assert.Equal(2, c.Db.Favorites.Count());

        await new RemoveFavoriteHandler(c.Db, c.E.Current).Handle(new RemoveFavoriteCommand(c.Phone.Id), default);
        Assert.Equal(1, c.Db.Favorites.Count());
    }

    [Fact]
    public async Task Favorites_require_login_and_cart_item_moves()
    {
        using var c = new Ctx();
        var cart = await c.Add(c.CableVariant);
        var moved = await new MoveCartItemToFavoritesHandler(c.Db, c.E.Current, c.Carts).Handle(new MoveCartItemToFavoritesCommand(c.CableVariant.Id), default);
        Assert.True(moved.IsSuccess);
        Assert.Empty(moved.Value!.Items);
        Assert.Equal(1, c.Db.Favorites.Count());

        c.E.Current.UserId = null;
        var r = await new ListFavoritesHandler(c.Db, c.E.Current, c.Carts).Handle(new ListFavoritesQuery(), default);
        Assert.Equal(ErrorType.Unauthorized, r.Error!.Type);
    }

    // ---------- Баннеры, подборки, акции (админ) ----------

    [Fact]
    public async Task Banners_and_collections_public_visibility()
    {
        using var c = new Ctx();
        var save = new SaveBannerHandler(c.Db, new AuditLogger(c.Db, c.E.Current));
        await save.Handle(new SaveBannerCommand(null, "Виден", "/a.jpg", null, 1, null, null), default);
        await save.Handle(new SaveBannerCommand(null, "Выключен", "/b.jpg", null, 2, null, null, false), default);
        await save.Handle(new SaveBannerCommand(null, "Будущий", "/c.jpg", null, 3, DateTime.UtcNow.AddDays(1), null), default);
        var shown = (await new ListStoreBannersHandler(c.Db).Handle(new ListStoreBannersQuery(), default)).Value!;
        Assert.Single(shown);
        Assert.Equal("Виден", shown[0].Title);
        Assert.Equal(3, (await new ListBannersHandler(c.Db).Handle(new ListBannersQuery(), default)).Value!.Count);

        var col = new SaveCollectionHandler(c.Db, new AuditLogger(c.Db, c.E.Current));
        var made = await col.Handle(new SaveCollectionCommand(null, "Хиты", "Hits", null, 1, [c.Phone.Id, Guid.NewGuid()]), default);
        Assert.True(made.IsSuccess);
        Assert.Equal("hits", made.Value!.Slug);
        Assert.False((await col.Handle(new SaveCollectionCommand(null, "Другая", "hits", null, 2, []), default)).IsSuccess);

        var store = (await new GetStoreCollectionHandler(c.Db, c.Carts).Handle(new GetStoreCollectionQuery("hits"), default)).Value!;
        Assert.Single(store.Products); // несуществующий товар пропущен
        Assert.Equal("phone", store.Products[0].Slug);
    }

    [Fact]
    public async Task Promotion_creation_respects_admin_discount_limit()
    {
        using var c = new Ctx();
        var admin = await c.E.AddUser(UserType.Admin, "adm@x.ru");
        c.E.Current.UserId = admin.Id;
        var restricted = new LimitedPerm(admin.Id, 15);
        var handler = new CreatePromotionHandler(c.Db, c.E.Current, restricted, new AuditLogger(c.Db, c.E.Current));

        var tooMuch = await handler.Handle(new CreatePromotionCommand("Много", 30, null, null, null, [c.Phone.Id]), default);
        Assert.Equal(ErrorType.Forbidden, tooMuch.Error!.Type);
        var ok = await handler.Handle(new CreatePromotionCommand("Норм", 10, null, null, null, [c.Phone.Id]), default);
        Assert.True(ok.IsSuccess);
        Assert.True(ok.Value!.IsRunning);
    }

    private sealed class LimitedPerm(Guid id, int max) : IPermissionService
    {
        public Task<PermissionSnapshot?> GetAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<PermissionSnapshot?>(new PermissionSnapshot(id, UserType.Admin, true, new HashSet<string>(),
                new Shop.Domain.Access.AdminRestriction { UserId = id, MaxDiscountPercent = max }));
        public void Invalidate(Guid userId) { }
    }

    [Fact]
    public async Task Admin_adjust_bonus_and_settings()
    {
        using var c = new Ctx();
        var audit = new AuditLogger(c.Db, c.E.Current);
        var adjust = new AdjustBonusHandler(c.Db, audit);

        var plus = await adjust.Handle(new AdjustBonusCommand(c.UserId, 300, "Компенсация"), default);
        Assert.Equal(300, plus.Value!.Balance);
        var minus = await adjust.Handle(new AdjustBonusCommand(c.UserId, -100, "Исправление"), default);
        Assert.Equal(200, minus.Value!.Balance);
        Assert.False((await adjust.Handle(new AdjustBonusCommand(c.UserId, -500, "Много"), default)).IsSuccess);
        Assert.False((await adjust.Handle(new AdjustBonusCommand(c.UserId, 10, " "), default)).IsSuccess);

        var upd = await new UpdateBonusSettingsHandler(c.Db, audit).Handle(new UpdateBonusSettingsCommand(true, 7, 40, 180), default);
        Assert.Equal(7, upd.Value!.AccrualPercent);
        Assert.False((await new UpdateBonusSettingsHandler(c.Db, audit).Handle(new UpdateBonusSettingsCommand(true, 99, 40, 180), default)).IsSuccess);

        var mine = (await new GetMyBonusesHandler(c.Db, c.E.Current).Handle(new GetMyBonusesQuery(), default)).Value!;
        Assert.Equal(200, mine.Balance);
        Assert.Equal(2, mine.Transactions.Count);
    }

    [Fact]
    public async Task Abandoned_carts_listed_after_threshold()
    {
        using var c = new Ctx();
        await c.Add(c.PhoneVariant, 2);
        var h = new ListAbandonedCartsHandler(c.Db);
        Assert.Equal(0, (await h.Handle(new ListAbandonedCartsQuery(24), default)).Value!.Total);

        // Состарим корзину.
        var cart = c.Db.Carts.First();
        typeof(Shop.Domain.Carts.Cart).GetProperty("UpdatedAt")!.SetValue(cart, DateTime.UtcNow.AddDays(-3));
        await c.Db.SaveChangesAsync();

        var list = (await h.Handle(new ListAbandonedCartsQuery(24), default)).Value!;
        Assert.Equal(1, list.Total);
        Assert.Equal(60000m, list.Items[0].Total);
        Assert.Equal(2, list.Items[0].ItemsCount);
    }
}
