using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Common;
using Shop.Domain.Orders;
using Shop.Domain.Users;
using Shop.Infrastructure.Persistence;
using Shop.Infrastructure.Services;

namespace Shop.UnitTests;

public class InventoryTests
{
    private const string Imei1 = "490154203237518";
    private const string Imei2 = "356938035643809";

    private sealed class Ctx : IDisposable
    {
        public Env E { get; } = new();
        public AppDbContext Db => E.Db;
        public IPermissionService Perm { get; }
        public Guid AdminId { get; } = Guid.NewGuid();
        public Warehouse Main { get; } = Warehouse.Create("Основной", "Москва");
        public Warehouse Second { get; } = Warehouse.Create("Второй", null);
        public ProductVariant Variant { get; private set; } = default!;

        public Ctx()
        {
            Perm = new SuperPerm(AdminId);
            E.Current.UserId = AdminId;
            E.Current.Type = UserType.SuperAdmin;
            Db.Warehouses.AddRange(Main, Second);
            var cat = Category.Create("Телефоны", "phones");
            Db.Categories.Add(cat);
            var p = Product.Create(cat.Id, null, "Phone", "phone", null);
            Variant = p.AddVariant("PH-1", "128", 30000m, null);
            Db.Products.Add(p);
            p.SetStatus(ProductStatus.Published);
            Db.SaveChanges();
        }

        public AuditLogger Audit => new(Db, E.Current);
        public FakeEmail Mail => E.Email;
        public ReceiveStockHandler Receive => new(Db, E.Current, Perm, Audit, E.Email);
        public WriteOffStockHandler WriteOff => new(Db, E.Current, Perm, Audit);
        public TransferStockHandler Transfer => new(Db, E.Current, Perm, Audit);
        public InventoryHandler Inventory => new(Db, E.Current, Perm, Audit);

        public Task<Result<StockOpDto>> Recv(int qty, params string[] serials) =>
            Receive.Handle(new ReceiveStockCommand(Variant.Id, Main.Id, qty, serials, "приход"), default);

        public void Dispose() => E.Dispose();
    }

    private sealed class SuperPerm(Guid id) : IPermissionService
    {
        public Task<PermissionSnapshot?> GetAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<PermissionSnapshot?>(new PermissionSnapshot(id, UserType.SuperAdmin, true, new HashSet<string>(), null));
        public void Invalidate(Guid userId) { }
    }

    // ---------- Домен: номера ----------

    [Theory]
    [InlineData(Imei1, true)]
    [InlineData("49-0154-203237-518", true)]
    [InlineData("490154203237519", false)]
    [InlineData("abc", false)]
    [InlineData("sn-12345-xy", true)]
    public void Serial_validation(string raw, bool ok)
    {
        var n = SerialUnit.Normalize(raw);
        Assert.Equal(ok, SerialUnit.Validate(n) is null);
    }

    [Fact]
    public void Serial_normalizes_imei_and_serial()
    {
        Assert.Equal(Imei1, SerialUnit.Normalize("49 0154 203237 518"));
        Assert.Equal("SN-12345-XY", SerialUnit.Normalize(" sn-12345-xy "));
    }

    [Fact]
    public void Serial_lifecycle_rules()
    {
        var u = SerialUnit.Create(Guid.NewGuid(), Guid.NewGuid(), Imei1);
        var order = Guid.NewGuid();
        u.Reserve(order, Guid.NewGuid());
        Assert.Throws<DomainException>(() => u.Reserve(Guid.NewGuid(), Guid.NewGuid()));
        Assert.Throws<DomainException>(() => u.WriteOff());
        u.Release();
        Assert.Equal(SerialStatus.InStock, u.Status);
        Assert.Throws<DomainException>(() => u.MarkSold());
    }

    [Fact]
    public void Stock_set_actual_respects_reserve()
    {
        var s = Stock.Create(Guid.NewGuid(), Guid.NewGuid(), 10);
        s.Reserve(4);
        Assert.Throws<DomainException>(() => s.SetActual(3));
        Assert.Equal(-2, s.SetActual(8));
        Assert.Equal(8, s.Quantity);
        s.SetThreshold(5);
        Assert.True(s.IsLow);   // доступно 4 ≤ 5
    }

    // ---------- Приход ----------

    [Fact]
    public async Task Receive_adds_stock_and_journal_entry()
    {
        using var c = new Ctx();
        var r = await c.Recv(5);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(5, r.Value!.Available);
        var m = c.Db.StockMovements.Single();
        Assert.Equal((MovementType.Receipt, 5, 5), (m.Type, m.Delta, m.QuantityAfter));
        Assert.Equal(c.AdminId, m.UserId);
    }

    [Fact]
    public async Task Receive_with_serials_tracks_each_unit()
    {
        using var c = new Ctx();
        var r = await c.Recv(0, Imei1, Imei2);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(2, r.Value!.Quantity);
        Assert.Equal(2, c.Db.SerialUnits.Count());

        var mismatch = await c.Recv(3, "SN-AAAAA", "SN-BBBBB");
        Assert.Equal("serial_count_mismatch", mismatch.Error!.Code);
        Assert.Equal("serial_exists", (await c.Recv(0, Imei1)).Error!.Code);
        Assert.Equal("serial_invalid", (await c.Recv(0, "490154203237519")).Error!.Code);
        Assert.Equal("serial_duplicate", (await c.Recv(0, "SN-CCCCC", "sn-ccccc")).Error!.Code);
        Assert.Equal(2, c.Db.SerialUnits.Count());   // ничего лишнего не сохранилось
    }

    [Fact]
    public async Task Receive_rejects_bad_input()
    {
        using var c = new Ctx();
        Assert.False((await c.Recv(0)).IsSuccess);
        Assert.False((await c.Recv(-1)).IsSuccess);
        var wrongWh = await c.Receive.Handle(new ReceiveStockCommand(c.Variant.Id, Guid.NewGuid(), 1, null, null), default);
        Assert.Equal(ErrorType.NotFound, wrongWh.Error!.Type);
        var wrongVariant = await c.Receive.Handle(new ReceiveStockCommand(Guid.NewGuid(), c.Main.Id, 1, null, null), default);
        Assert.Equal(ErrorType.NotFound, wrongVariant.Error!.Type);
    }

    [Fact]
    public async Task Restricted_admin_cannot_use_foreign_warehouse()
    {
        using var c = new Ctx();
        var restricted = new RestrictedPerm(c.AdminId, c.Second.Id);
        var h = new ReceiveStockHandler(c.Db, c.E.Current, restricted, c.Audit, c.Mail);
        var r = await h.Handle(new ReceiveStockCommand(c.Variant.Id, c.Main.Id, 1, null, null), default);
        Assert.Equal(ErrorType.Forbidden, r.Error!.Type);
        Assert.True((await h.Handle(new ReceiveStockCommand(c.Variant.Id, c.Second.Id, 1, null, null), default)).IsSuccess);
    }

    private sealed class RestrictedPerm(Guid id, Guid warehouse) : IPermissionService
    {
        public Task<PermissionSnapshot?> GetAsync(Guid userId, CancellationToken ct = default) =>
            Task.FromResult<PermissionSnapshot?>(new PermissionSnapshot(id, UserType.Admin, true, new HashSet<string>(),
                new AdminRestriction { WarehouseIds = [warehouse] }));
        public void Invalidate(Guid userId) { }
    }

    // ---------- Списание ----------

    [Fact]
    public async Task WriteOff_requires_reason_and_free_stock()
    {
        using var c = new Ctx();
        await c.Recv(5);
        Assert.False((await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 1, null, " "), default)).IsSuccess);
        var tooMany = await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 9, null, "брак"), default);
        Assert.Equal("not_enough_stock", tooMany.Error!.Code);

        var ok = await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 2, null, "брак"), default);
        Assert.Equal(3, ok.Value!.Quantity);
        Assert.Equal(-2, c.Db.StockMovements.OrderByDescending(m => m.CreatedAt).First().Delta);
    }

    [Fact]
    public async Task WriteOff_marks_serial_units()
    {
        using var c = new Ctx();
        await c.Recv(0, Imei1, Imei2);
        var r = await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 0, [Imei1], "разбит"), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(1, r.Value!.Quantity);
        Assert.Equal(SerialStatus.WrittenOff, c.Db.SerialUnits.Single(u => u.Number == Imei1).Status);
        // повторно тот же номер списать нельзя
        Assert.False((await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 0, [Imei1], "ещё раз"), default)).IsSuccess);
    }

    // ---------- Инвентаризация ----------

    [Fact]
    public async Task Inventory_adjusts_to_actual_and_logs_differences()
    {
        using var c = new Ctx();
        await c.Recv(10);
        var r = await c.Inventory.Handle(new InventoryCommand(c.Main.Id, [new InventoryLine(c.Variant.Id, 8)], "ежемесячная"), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        var diff = Assert.Single(r.Value!.Differences);
        Assert.Equal((10, 8, -2), (diff.Expected, diff.Actual, diff.Delta));
        Assert.Equal(8, c.Db.Stocks.Single().Quantity);
        Assert.Equal(MovementType.Inventory, c.Db.StockMovements.OrderByDescending(m => m.CreatedAt).First().Type);

        // без расхождений журнал не засоряется
        var same = await c.Inventory.Handle(new InventoryCommand(c.Main.Id, [new InventoryLine(c.Variant.Id, 8)], null), default);
        Assert.Empty(same.Value!.Differences);
        Assert.Equal(2, c.Db.StockMovements.Count());
    }

    [Fact]
    public async Task Inventory_cannot_go_below_reserved()
    {
        using var c = new Ctx();
        await c.Recv(10);
        var stock = c.Db.Stocks.Single();
        stock.Reserve(6);
        await c.Db.SaveChangesAsync();
        var r = await c.Inventory.Handle(new InventoryCommand(c.Main.Id, [new InventoryLine(c.Variant.Id, 4)], null), default);
        Assert.Equal("inventory_below_reserved", r.Error!.Code);
        Assert.False((await c.Inventory.Handle(new InventoryCommand(c.Main.Id, [], null), default)).IsSuccess);
    }

    // ---------- Перемещение ----------

    [Fact]
    public async Task Transfer_moves_stock_and_serials_between_warehouses()
    {
        using var c = new Ctx();
        await c.Recv(0, Imei1, Imei2);
        var r = await c.Transfer.Handle(new TransferStockCommand(c.Variant.Id, c.Main.Id, c.Second.Id, 0, [Imei1]), default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        Assert.Equal(1, r.Value!.From.Quantity);
        Assert.Equal(1, r.Value.To.Quantity);
        Assert.Equal(c.Second.Id, c.Db.SerialUnits.Single(u => u.Number == Imei1).WarehouseId);
        Assert.Equal(2, c.Db.StockMovements.Count(m => m.Type == MovementType.TransferOut || m.Type == MovementType.TransferIn));

        Assert.False((await c.Transfer.Handle(new TransferStockCommand(c.Variant.Id, c.Main.Id, c.Main.Id, 1, null), default)).IsSuccess);
        Assert.Equal("not_enough_stock", (await c.Transfer.Handle(new TransferStockCommand(c.Variant.Id, c.Main.Id, c.Second.Id, 5, null), default)).Error!.Code);
    }

    // ---------- Склады ----------

    [Fact]
    public async Task Warehouse_save_and_deactivate_rules()
    {
        using var c = new Ctx();
        var save = new SaveWarehouseHandler(c.Db, c.Audit, c.E.Current, c.Perm);
        var created = await save.Handle(new SaveWarehouseCommand(null, "Северный", "СПб"), default);
        Assert.True(created.IsSuccess);
        Assert.Equal(ErrorType.Conflict, (await save.Handle(new SaveWarehouseCommand(null, "северный", null), default)).Error!.Type);
        Assert.False((await save.Handle(new SaveWarehouseCommand(null, " ", null), default)).IsSuccess);

        await c.Recv(2);
        var off = new DeactivateWarehouseHandler(c.Db, c.Audit, c.E.Current, c.Perm);
        Assert.Equal("warehouse_not_empty", (await off.Handle(new DeactivateWarehouseCommand(c.Main.Id), default)).Error!.Code);
        Assert.True((await off.Handle(new DeactivateWarehouseCommand(created.Value!.Id), default)).IsSuccess);
        // отключённый склад не принимает товар
        var recv = await c.Receive.Handle(new ReceiveStockCommand(c.Variant.Id, created.Value.Id, 1, null, null), default);
        Assert.Equal("warehouse_inactive", recv.Error!.Code);
    }

    // ---------- Низкий остаток ----------

    [Fact]
    public async Task Low_stock_list_uses_threshold()
    {
        using var c = new Ctx();
        await c.Recv(10);
        var list = new ListStocksHandler(c.Db, c.E.Current, c.Perm);
        Assert.Empty((await list.Handle(new ListStocksQuery(null, true, null), default)).Value!.Items);

        var set = new SetLowStockThresholdHandler(c.Db, c.E.Current, c.Perm, c.Audit);
        Assert.False((await set.Handle(new SetLowStockThresholdCommand(c.Variant.Id, c.Main.Id, -1), default)).IsSuccess);
        await set.Handle(new SetLowStockThresholdCommand(c.Variant.Id, c.Main.Id, 3), default);
        Assert.Empty((await list.Handle(new ListStocksQuery(null, true, null), default)).Value!.Items);

        await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 8, null, "продажа вне сайта"), default);
        var low = (await list.Handle(new ListStocksQuery(null, true, null), default)).Value!.Items;
        var row = Assert.Single(low);
        Assert.True(row.IsLow);
        Assert.Equal("PH-1", row.Sku);
    }

    // ---------- Журнал ----------

    [Fact]
    public async Task Movements_are_filterable_and_paged()
    {
        using var c = new Ctx();
        await c.Recv(10);
        await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 1, null, "брак"), default);
        await c.WriteOff.Handle(new WriteOffStockCommand(c.Variant.Id, c.Main.Id, 1, null, "брак"), default);
        var h = new ListMovementsHandler(c.Db, c.E.Current, c.Perm);
        var all = (await h.Handle(new ListMovementsQuery(c.Variant.Id, null, null, null, null), default)).Value!;
        Assert.Equal(3, all.Total);
        var writeoffs = (await h.Handle(new ListMovementsQuery(null, null, MovementType.WriteOff, null, null), default)).Value!;
        Assert.Equal(2, writeoffs.Total);
        var page = (await h.Handle(new ListMovementsQuery(null, null, null, null, null, 2, 2), default)).Value!;
        Assert.Single(page.Items);
    }

    // ---------- Номера и заказы ----------

    private static async Task<(Order Order, OrderItem Item)> OrderWith(Ctx c, int qty)
    {
        var order = Order.Create(c.AdminId, DeliveryType.Courier, PaymentMethod.CashOnDelivery, "Иван", "+79990000000",
            "Москва", null, null, null, null, null, 1000m, 0m, 0m, null, "1234");
        var item = order.AddItem(c.Variant.Id, c.Main.Id, c.Variant.Sku, "Phone", 30000m, qty);
        c.Db.Orders.Add(order);
        c.Db.Stocks.Single().Reserve(qty);
        await c.Db.SaveChangesAsync();
        return (order, item);
    }

    [Fact]
    public async Task Assign_serials_reserves_numbers_for_order_item()
    {
        using var c = new Ctx();
        await c.Recv(0, Imei1, Imei2);
        var (order, item) = await OrderWith(c, 1);
        var assign = new AssignSerialsHandler(c.Db, c.Audit, c.E.Current, c.Perm);

        var ok = await assign.Handle(new AssignSerialsCommand(order.Id, item.Id, [Imei1]), default);
        Assert.True(ok.IsSuccess, ok.Error?.Message);
        Assert.Equal(SerialStatus.Reserved, c.Db.SerialUnits.Single(u => u.Number == Imei1).Status);

        // в позиции одна штука — второй номер не помещается
        Assert.Equal("too_many_serials", (await assign.Handle(new AssignSerialsCommand(order.Id, item.Id, [Imei2]), default)).Error!.Code);
        Assert.False((await assign.Handle(new AssignSerialsCommand(order.Id, item.Id, ["SN-NOPE1"]), default)).IsSuccess);

        var un = new UnassignSerialsHandler(c.Db, c.Audit, c.E.Current, c.Perm);
        Assert.True((await un.Handle(new UnassignSerialsCommand(order.Id, [Imei1]), default)).IsSuccess);
        Assert.Equal(SerialStatus.InStock, c.Db.SerialUnits.Single(u => u.Number == Imei1).Status);
    }

    [Fact]
    public async Task Delivery_marks_serials_sold_and_cancel_frees_them()
    {
        using var c = new Ctx();
        await c.Recv(0, Imei1, Imei2);
        var (order, item) = await OrderWith(c, 1);
        await new AssignSerialsHandler(c.Db, c.Audit, c.E.Current, c.Perm).Handle(new AssignSerialsCommand(order.Id, item.Id, [Imei1]), default);

        var svc = new OrderStatusService(c.Db, new PaymentService(c.Db, new FakeProvider(), Microsoft.Extensions.Options.Options.Create(new PaymentOptions())));
        var r = await svc.ApplyAsync(order, OrderStatus.Delivered, c.AdminId, null, true, default);
        Assert.True(r.IsSuccess, r.Error?.Message);
        await c.Db.SaveChangesAsync();
        Assert.Equal(SerialStatus.Sold, c.Db.SerialUnits.Single(u => u.Number == Imei1).Status);
        var sale = c.Db.StockMovements.Single(m => m.Type == MovementType.Sale);
        Assert.Equal((-1, order.Id), (sale.Delta, sale.OrderId));
        Assert.Equal(1, c.Db.Stocks.Single().Quantity);

        // второй заказ отменяют — номер снова свободен
        var (order2, item2) = await OrderWith(c, 1);
        await new AssignSerialsHandler(c.Db, c.Audit, c.E.Current, c.Perm).Handle(new AssignSerialsCommand(order2.Id, item2.Id, [Imei2]), default);
        await svc.ApplyAsync(order2, OrderStatus.Cancelled, c.AdminId, null, true, default);
        await c.Db.SaveChangesAsync();
        Assert.Equal(SerialStatus.InStock, c.Db.SerialUnits.Single(u => u.Number == Imei2).Status);
    }

    [Fact]
    public async Task Find_and_list_serials()
    {
        using var c = new Ctx();
        await c.Recv(0, Imei1, "SN-ABCDE");
        var found = await new FindSerialHandler(c.Db, c.E.Current, c.Perm).Handle(new FindSerialQuery("49 0154 203237 518"), default);
        Assert.Equal(Imei1, found.Value!.Number);
        Assert.Equal(ErrorType.NotFound, (await new FindSerialHandler(c.Db, c.E.Current, c.Perm).Handle(new FindSerialQuery("SN-ZZZZZ"), default)).Error!.Type);

        var list = new ListSerialsHandler(c.Db, c.E.Current, c.Perm);
        Assert.Equal(2, (await list.Handle(new ListSerialsQuery(c.Variant.Id, null, SerialStatus.InStock, null), default)).Value!.Total);
        Assert.Equal(1, (await list.Handle(new ListSerialsQuery(null, null, null, "abcde"), default)).Value!.Total);
    }

    // ---------- «Сообщить о поступлении» ----------

    [Fact]
    public async Task Back_in_stock_subscription_sends_mail_on_receipt()
    {
        using var c = new Ctx();
        var sub = new SubscribeBackInStockHandler(c.Db, c.E.Current);
        Assert.False((await sub.Handle(new SubscribeBackInStockCommand(c.Variant.Id, "не-почта"), default)).IsSuccess);
        Assert.True((await sub.Handle(new SubscribeBackInStockCommand(c.Variant.Id, "Buyer@Example.com"), default)).IsSuccess);
        Assert.True((await sub.Handle(new SubscribeBackInStockCommand(c.Variant.Id, "buyer@example.com"), default)).IsSuccess);
        Assert.Equal(1, c.Db.StockSubscriptions.Count());
        Assert.Equal(ErrorType.NotFound, (await sub.Handle(new SubscribeBackInStockCommand(Guid.NewGuid(), "a@b.ru"), default)).Error!.Type);

        await c.Recv(3);
        var mail = Assert.Single(c.Mail.Sent);
        Assert.Equal("buyer@example.com", mail.To);
        Assert.NotNull(c.Db.StockSubscriptions.Single().NotifiedAt);

        // товар уже есть — подписываться не на что
        Assert.Equal("already_in_stock", (await sub.Handle(new SubscribeBackInStockCommand(c.Variant.Id, "other@example.com"), default)).Error!.Code);
        // второй приход письмо не повторяет
        await c.Recv(1);
        Assert.Single(c.Mail.Sent);
    }
}
