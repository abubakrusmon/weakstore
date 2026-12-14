using Microsoft.AspNetCore.Mvc;
using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Catalog;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Marketing;
using Shop.Application.Features.Orders;
using Shop.Application.Features.SuperAdmin;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using Shop.Domain.Payments;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Панель админа. Каждый маршрут требует своего права; супер-админ проходит все проверки.</summary>
public static class AdminEndpoints
{
    public sealed record StatusBody(OrderStatus Status, string? Comment, bool Force);
    public sealed record AssignBody(Guid CourierId);
    public sealed record RefundBody(decimal? Amount, string? Reason);
    public sealed record PaymentStateBody(PaymentState State, string? Comment);
    public sealed record PriceBody(decimal Price, decimal? OldPrice);
    public sealed record BlockBody(bool Block);
    public sealed record ActiveBody(bool Active);
    public sealed record BonusAdjustBody(int Amount, string Comment);
    public sealed record UpdateProductBody(Guid CategoryId, Guid? BrandId, string Name, string? Description, IReadOnlyList<string>? Images, ProductStatus Status,
        string? Slug = null, int? WarrantyMonths = null, IReadOnlyList<string>? PackageContents = null,
        Dictionary<string, string?>? Attributes = null, IReadOnlyList<VariantUpsert>? Variants = null);
    public sealed record CategoryBody(Guid? ParentId, string Name, string Slug, int SortOrder);
    public sealed record BrandBody(string Name);
    public sealed record AttributeBody(string Code, string Name, AttributeType Type, string? Unit, bool IsFilterable, bool IsComparable, int SortOrder, IReadOnlyList<string>? Options);
    public sealed record AttributeValuesBody(Dictionary<string, string?> Values);
    public sealed record DetailsBody(int WarrantyMonths, IReadOnlyList<string>? PackageContents);
    public sealed record VariantBody(string Sku, string Name, decimal Price, decimal? OldPrice, int WeightGrams, int InitialQuantity, Dictionary<string, string>? Options);
    public sealed record OptionsBody(Dictionary<string, string> Options);
    public sealed record CompatibilityBody(IReadOnlyList<Guid> ModelIds);
    public sealed record ContactBody(string ContactName, string ContactPhone, string? AddressText, string? Comment);
    public sealed record WarehouseBody(string Name, string? Address);
    public sealed record ReceiveBody(Guid VariantId, Guid WarehouseId, int Quantity, IReadOnlyList<string>? Serials, string? Reason);
    public sealed record WriteOffBody(Guid VariantId, Guid WarehouseId, int Quantity, IReadOnlyList<string>? Serials, string Reason);
    public sealed record InventoryBody(IReadOnlyList<InventoryLine> Lines, string? Comment);
    public sealed record TransferBody(Guid VariantId, Guid FromWarehouseId, Guid ToWarehouseId, int Quantity, IReadOnlyList<string>? Serials);
    public sealed record ThresholdBody(Guid VariantId, int Threshold);
    public sealed record SerialsBody(IReadOnlyList<string> Serials);
    public sealed record CourierBody(string Name, string Phone, string? Email, TransportType Transport, IReadOnlyList<Guid>? ZoneIds);

    public static void MapAdmin(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(Policies.Admin);

        // ---- Заказы ----
        g.MapGet("/orders", ([AsParameters] AdminListOrdersQuery q, IHandler<AdminListOrdersQuery, PagedResult<OrderDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Orders.View);
        g.MapGet("/orders/{id:guid}", (Guid id, IHandler<AdminGetOrderQuery, OrderDto> h, CancellationToken ct) => h.Run(new AdminGetOrderQuery(id), ct))
            .RequirePermission(Permissions.Orders.View);
        g.MapPost("/orders", (AdminCreateOrderCommand b, IHandler<AdminCreateOrderCommand, OrderDto> h, CancellationToken ct) => h.Run(b, ct))
            .RequirePermission(Permissions.Orders.Edit);
        g.MapGet("/order-products", (string? search, IHandler<AdminFindOrderVariantsQuery, List<OrderVariantDto>> h, CancellationToken ct) =>
                h.Run(new AdminFindOrderVariantsQuery(search), ct))
            .RequirePermission(Permissions.Orders.Edit);
        g.MapGet("/order-zones", (IHandler<AdminOrderZonesQuery, List<OrderZoneDto>> h, CancellationToken ct) => h.Run(new AdminOrderZonesQuery(), ct))
            .RequirePermission(Permissions.Orders.Edit);
        g.MapPut("/orders/{id:guid}/contact", (Guid id, ContactBody b, IHandler<AdminEditOrderCommand, OrderDto> h, CancellationToken ct) =>
                h.Run(new AdminEditOrderCommand(id, b.ContactName, b.ContactPhone, b.AddressText, b.Comment), ct))
            .RequirePermission(Permissions.Orders.Edit);
        g.MapPost("/orders/{id:guid}/status", (Guid id, StatusBody b, IHandler<AdminChangeStatusCommand, OrderDto> h, CancellationToken ct) =>
                h.Run(new AdminChangeStatusCommand(id, b.Status, b.Comment, b.Force), ct))
            .RequirePermission(Permissions.Orders.Edit);
        g.MapPost("/orders/{id:guid}/assign", (Guid id, AssignBody b, IHandler<AdminAssignCourierCommand, OrderDto> h, CancellationToken ct) =>
                h.Run(new AdminAssignCourierCommand(id, b.CourierId), ct))
            .RequirePermission(Permissions.Orders.AssignCourier);
        g.MapPost("/orders/{id:guid}/refund", (Guid id, RefundBody b, IHandler<AdminRefundCommand, OrderDto> h, CancellationToken ct) =>
                h.Run(new AdminRefundCommand(id, b.Amount, b.Reason), ct))
            .RequirePermission(Permissions.Payments.Refund);

        // ---- Платежи, возвраты, чеки ----
        g.MapGet("/payments", ([AsParameters] AdminListPaymentsQuery q, IHandler<AdminListPaymentsQuery, PagedResult<PaymentDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Payments.View);
        g.MapGet("/orders/{id:guid}/payments", (Guid id, IHandler<AdminOrderPaymentsQuery, OrderPaymentsDto> h, CancellationToken ct) =>
                h.Run(new AdminOrderPaymentsQuery(id), ct))
            .RequirePermission(Permissions.Payments.View);
        g.MapGet("/orders/{id:guid}/receipt", (Guid id, IHandler<AdminGetReceiptQuery, ReceiptDto> h, CancellationToken ct) =>
                h.Run(new AdminGetReceiptQuery(id), ct))
            .RequirePermission(Permissions.Payments.View);
        g.MapPost("/payments/{id:guid}/status", (Guid id, PaymentStateBody b, IHandler<AdminChangePaymentStateCommand, PaymentDto> h, CancellationToken ct) =>
                h.Run(new AdminChangePaymentStateCommand(id, b.State, b.Comment), ct))
            .RequirePermission(Permissions.Payments.ChangeStatusManual);

        // ---- Каталог ----
        g.MapGet("/products", ([AsParameters] AdminListProductsQuery q, IHandler<AdminListProductsQuery, PagedResult<AdminProductDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Products.View);
        g.MapGet("/products/{id:guid}", (Guid id, IHandler<AdminGetProductQuery, AdminProductDto> h, CancellationToken ct) => h.Run(new AdminGetProductQuery(id), ct))
            .RequirePermission(Permissions.Products.View);
        g.MapPost("/products", (CreateProductCommand c, IHandler<CreateProductCommand, AdminProductDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Products.Create);
        g.MapPut("/products/{id:guid}", (Guid id, UpdateProductBody b, IHandler<UpdateProductCommand, AdminProductDto> h, CancellationToken ct) =>
                h.Run(new UpdateProductCommand(id, b.CategoryId, b.BrandId, b.Name, b.Description, b.Images, b.Status,
                    b.Slug, b.WarrantyMonths, b.PackageContents, b.Attributes, b.Variants), ct))
            .RequirePermission(Permissions.Products.Edit);
        g.MapDelete("/products/{id:guid}", (Guid id, IHandler<DeleteProductCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteProductCommand(id), ct))
            .RequirePermission(Permissions.Products.Delete);
        g.MapPut("/variants/{id:guid}/price", (Guid id, PriceBody b, IHandler<ChangePriceCommand, AdminVariantDto> h, CancellationToken ct) =>
                h.Run(new ChangePriceCommand(id, b.Price, b.OldPrice), ct))
            .RequirePermission(Permissions.Products.EditPrices);
        g.MapPost("/categories", (CategoryBody b, IHandler<SaveCategoryCommand, CategoryDto> h, CancellationToken ct) =>
                h.Run(new SaveCategoryCommand(null, b.ParentId, b.Name, b.Slug, b.SortOrder), ct))
            .RequirePermission(Permissions.Products.ManageCategories);
        g.MapPut("/categories/{id:guid}", (Guid id, CategoryBody b, IHandler<SaveCategoryCommand, CategoryDto> h, CancellationToken ct) =>
                h.Run(new SaveCategoryCommand(id, b.ParentId, b.Name, b.Slug, b.SortOrder), ct))
            .RequirePermission(Permissions.Products.ManageCategories);
        g.MapDelete("/categories/{id:guid}", (Guid id, IHandler<DeleteCategoryCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteCategoryCommand(id), ct))
            .RequirePermission(Permissions.Products.ManageCategories);

        // ---- Бренды ----
        g.MapPost("/brands", (BrandBody b, IHandler<SaveBrandCommand, BrandDto> h, CancellationToken ct) => h.Run(new SaveBrandCommand(null, b.Name), ct))
            .RequirePermission(Permissions.Products.ManageCategories);
        g.MapPut("/brands/{id:guid}", (Guid id, BrandBody b, IHandler<SaveBrandCommand, BrandDto> h, CancellationToken ct) => h.Run(new SaveBrandCommand(id, b.Name), ct))
            .RequirePermission(Permissions.Products.ManageCategories);
        g.MapDelete("/brands/{id:guid}", (Guid id, IHandler<DeleteBrandCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteBrandCommand(id), ct))
            .RequirePermission(Permissions.Products.ManageCategories);

        // ---- Характеристики категорий ----
        g.MapGet("/categories/{id:guid}/attributes", (Guid id, IHandler<ListAttributeDefinitionsQuery, IReadOnlyList<AttributeDefinitionDto>> h, CancellationToken ct) =>
                h.Run(new ListAttributeDefinitionsQuery(id), ct))
            .RequirePermission(Permissions.Products.View);
        g.MapPost("/categories/{id:guid}/attributes", (Guid id, AttributeBody b, IHandler<SaveAttributeDefinitionCommand, AttributeDefinitionDto> h, CancellationToken ct) =>
                h.Run(new SaveAttributeDefinitionCommand(null, id, b.Code, b.Name, b.Type, b.Unit, b.IsFilterable, b.IsComparable, b.SortOrder, b.Options), ct))
            .RequirePermission(Permissions.Products.ManageCategories);
        g.MapPut("/categories/{id:guid}/attributes/{attributeId:guid}", (Guid id, Guid attributeId, AttributeBody b, IHandler<SaveAttributeDefinitionCommand, AttributeDefinitionDto> h, CancellationToken ct) =>
                h.Run(new SaveAttributeDefinitionCommand(attributeId, id, b.Code, b.Name, b.Type, b.Unit, b.IsFilterable, b.IsComparable, b.SortOrder, b.Options), ct))
            .RequirePermission(Permissions.Products.ManageCategories);
        g.MapDelete("/attributes/{id:guid}", (Guid id, IHandler<DeleteAttributeDefinitionCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteAttributeDefinitionCommand(id), ct))
            .RequirePermission(Permissions.Products.ManageCategories);

        // ---- Данные товара ----
        g.MapPut("/products/{id:guid}/attributes", (Guid id, AttributeValuesBody b, IHandler<SetProductAttributesCommand, IReadOnlyList<ProductAttributeDto>> h, CancellationToken ct) =>
                h.Run(new SetProductAttributesCommand(id, b.Values), ct))
            .RequirePermission(Permissions.Products.Edit);
        g.MapPut("/products/{id:guid}/details", (Guid id, DetailsBody b, IHandler<SetProductDetailsCommand, ProductDetailsDto> h, CancellationToken ct) =>
                h.Run(new SetProductDetailsCommand(id, b.WarrantyMonths, b.PackageContents), ct))
            .RequirePermission(Permissions.Products.Edit);
        g.MapPost("/products/{id:guid}/variants", (Guid id, VariantBody b, IHandler<AddVariantCommand, AdminVariantDto> h, CancellationToken ct) =>
                h.Run(new AddVariantCommand(id, b.Sku, b.Name, b.Price, b.OldPrice, b.WeightGrams, b.InitialQuantity, b.Options), ct))
            .RequirePermission(Permissions.Products.Edit);
        g.MapPut("/variants/{id:guid}/options", (Guid id, OptionsBody b, IHandler<SetVariantOptionsCommand, IReadOnlyDictionary<string, string>> h, CancellationToken ct) =>
                h.Run(new SetVariantOptionsCommand(id, b.Options), ct))
            .RequirePermission(Permissions.Products.Edit);
        g.MapPut("/products/{id:guid}/compatibility", (Guid id, CompatibilityBody b, IHandler<SetCompatibilityCommand, IReadOnlyList<Guid>> h, CancellationToken ct) =>
                h.Run(new SetCompatibilityCommand(id, b.ModelIds), ct))
            .RequirePermission(Permissions.Products.Edit);

        // ---- Склад ----
        g.MapGet("/warehouses", (IHandler<ListWarehousesQuery, IReadOnlyList<WarehouseDto>> h, CancellationToken ct) => h.Run(new ListWarehousesQuery(), ct))
            .RequirePermission(Permissions.Stock.View);
        g.MapPost("/warehouses", (WarehouseBody b, IHandler<SaveWarehouseCommand, WarehouseDto> h, CancellationToken ct) => h.Run(new SaveWarehouseCommand(null, b.Name, b.Address), ct))
            .RequirePermission(Permissions.Stock.Adjust);
        g.MapPut("/warehouses/{id:guid}", (Guid id, WarehouseBody b, IHandler<SaveWarehouseCommand, WarehouseDto> h, CancellationToken ct) => h.Run(new SaveWarehouseCommand(id, b.Name, b.Address), ct))
            .RequirePermission(Permissions.Stock.Adjust);
        g.MapDelete("/warehouses/{id:guid}", (Guid id, IHandler<DeactivateWarehouseCommand, Unit> h, CancellationToken ct) => h.Run(new DeactivateWarehouseCommand(id), ct))
            .RequirePermission(Permissions.Stock.Adjust);

        g.MapGet("/stock", ([AsParameters] ListStocksQuery q, IHandler<ListStocksQuery, PagedResult<StockRowDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Stock.View);
        g.MapGet("/stock/low", (Guid? warehouseId, IHandler<ListStocksQuery, PagedResult<StockRowDto>> h, CancellationToken ct) =>
                h.Run(new ListStocksQuery(warehouseId, true, null, 1, 200), ct))
            .RequirePermission(Permissions.Stock.View);
        g.MapGet("/stock/movements", ([AsParameters] ListMovementsQuery q, IHandler<ListMovementsQuery, PagedResult<MovementDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Stock.View);
        g.MapPost("/stock/receive", (ReceiveBody b, IHandler<ReceiveStockCommand, StockOpDto> h, CancellationToken ct) =>
                h.Run(new ReceiveStockCommand(b.VariantId, b.WarehouseId, b.Quantity, b.Serials, b.Reason), ct))
            .RequirePermission(Permissions.Stock.Adjust);
        g.MapPost("/stock/writeoff", (WriteOffBody b, IHandler<WriteOffStockCommand, StockOpDto> h, CancellationToken ct) =>
                h.Run(new WriteOffStockCommand(b.VariantId, b.WarehouseId, b.Quantity, b.Serials, b.Reason), ct))
            .RequirePermission(Permissions.Stock.Adjust);
        g.MapPost("/stock/transfer", (TransferBody b, IHandler<TransferStockCommand, TransferResultDto> h, CancellationToken ct) =>
                h.Run(new TransferStockCommand(b.VariantId, b.FromWarehouseId, b.ToWarehouseId, b.Quantity, b.Serials), ct))
            .RequirePermission(Permissions.Stock.Adjust);
        g.MapPost("/warehouses/{id:guid}/inventory", (Guid id, InventoryBody b, IHandler<InventoryCommand, InventoryResultDto> h, CancellationToken ct) =>
                h.Run(new InventoryCommand(id, b.Lines, b.Comment), ct))
            .RequirePermission(Permissions.Stock.Inventory);
        g.MapPut("/warehouses/{id:guid}/threshold", (Guid id, ThresholdBody b, IHandler<SetLowStockThresholdCommand, StockOpDto> h, CancellationToken ct) =>
                h.Run(new SetLowStockThresholdCommand(b.VariantId, id, b.Threshold), ct))
            .RequirePermission(Permissions.Stock.Adjust);

        g.MapGet("/serials", ([AsParameters] ListSerialsQuery q, IHandler<ListSerialsQuery, PagedResult<SerialDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Stock.View);
        g.MapGet("/serials/{number}", (string number, IHandler<FindSerialQuery, SerialDto> h, CancellationToken ct) => h.Run(new FindSerialQuery(number), ct))
            .RequirePermission(Permissions.Stock.View);
        g.MapPost("/orders/{orderId:guid}/items/{itemId:guid}/serials", (Guid orderId, Guid itemId, SerialsBody b, IHandler<AssignSerialsCommand, IReadOnlyList<SerialDto>> h, CancellationToken ct) =>
                h.Run(new AssignSerialsCommand(orderId, itemId, b.Serials), ct))
            .RequirePermission(Permissions.Orders.Edit);
        g.MapPost("/orders/{orderId:guid}/serials/release", (Guid orderId, SerialsBody b, IHandler<UnassignSerialsCommand, Unit> h, CancellationToken ct) =>
                h.Run(new UnassignSerialsCommand(orderId, b.Serials), ct))
            .RequirePermission(Permissions.Orders.Edit);

        g.MapPost("/stock/adjust", (AdjustStockCommand c, IHandler<AdjustStockCommand, StockDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Stock.Adjust);

        // ---- Курьеры ----
        g.MapGet("/couriers", (IHandler<ListCouriersQuery, IReadOnlyList<CourierAdminDto>> h, CancellationToken ct) => h.Run(new ListCouriersQuery(), ct))
            .RequirePermission(Permissions.Couriers.View);
        g.MapPost("/couriers", (CourierBody b, IHandler<CreateCourierCommand, CreatedCourierDto> h, CancellationToken ct) =>
                h.Run(new CreateCourierCommand(b.Name, b.Phone, b.Email, b.Transport, b.ZoneIds), ct))
            .RequirePermission(Permissions.Couriers.Manage);
        g.MapPost("/couriers/{id:guid}/block", (Guid id, BlockBody b, IHandler<BlockCourierCommand, Unit> h, CancellationToken ct) =>
                h.Run(new BlockCourierCommand(id, b.Block), ct))
            .RequirePermission(Permissions.Couriers.Manage);
        g.MapPost("/couriers/{id:guid}/reset-password", (Guid id, IHandler<ResetCourierPasswordCommand, CourierPasswordDto> h, CancellationToken ct) =>
                h.Run(new ResetCourierPasswordCommand(id), ct))
            .RequirePermission(Permissions.Couriers.Manage);

        // ---- Зоны и слоты доставки ----
        g.MapGet("/zones", (IHandler<ListZonesQuery, IReadOnlyList<ZoneDto>> h, CancellationToken ct) => h.Run(new ListZonesQuery(), ct))
            .RequirePermission(Permissions.Delivery.ManageZones);
        g.MapPost("/zones", (CreateZoneCommand c, IHandler<CreateZoneCommand, ZoneDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Delivery.ManageZones);
        g.MapPost("/slots/generate", (GenerateSlotsCommand c, IHandler<GenerateSlotsCommand, GeneratedSlotsDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Delivery.ManageSlots);

        // ---- Маркетинг ----
        g.MapGet("/promo-codes", (IHandler<ListPromoCodesQuery, IReadOnlyList<PromoDto>> h, CancellationToken ct) => h.Run(new ListPromoCodesQuery(), ct))
            .RequirePermission(Permissions.Marketing.ManagePromo);
        g.MapPost("/promo-codes", (CreatePromoCodeCommand c, IHandler<CreatePromoCodeCommand, PromoDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Marketing.ManagePromo);
        g.MapPost("/promo-codes/{id:guid}/deactivate", (Guid id, IHandler<DeactivatePromoCodeCommand, Unit> h, CancellationToken ct) =>
                h.Run(new DeactivatePromoCodeCommand(id), ct))
            .RequirePermission(Permissions.Marketing.ManagePromo);

        g.MapGet("/promotions", (IHandler<ListPromotionsQuery, IReadOnlyList<PromotionDto>> h, CancellationToken ct) => h.Run(new ListPromotionsQuery(), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);
        g.MapPost("/promotions", (CreatePromotionCommand c, IHandler<CreatePromotionCommand, PromotionDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);
        g.MapPost("/promotions/{id:guid}/active", (Guid id, ActiveBody b, IHandler<SetPromotionActiveCommand, PromotionDto> h, CancellationToken ct) =>
                h.Run(new SetPromotionActiveCommand(id, b.Active), ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);

        g.MapGet("/bonuses/settings", (IHandler<GetBonusSettingsQuery, BonusSettingsDto> h, CancellationToken ct) => h.Run(new GetBonusSettingsQuery(), ct))
            .RequirePermission(Permissions.Marketing.ManageBonuses);
        g.MapPut("/bonuses/settings", (UpdateBonusSettingsCommand c, IHandler<UpdateBonusSettingsCommand, BonusSettingsDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Marketing.ManageBonuses);
        g.MapGet("/bonuses/users/{userId:guid}", (Guid userId, IHandler<GetUserBonusesQuery, BonusAccountDto> h, CancellationToken ct) => h.Run(new GetUserBonusesQuery(userId), ct))
            .RequirePermission(Permissions.Marketing.ManageBonuses);
        g.MapPost("/bonuses/users/{userId:guid}/adjust", (Guid userId, BonusAdjustBody b, IHandler<AdjustBonusCommand, BonusAccountDto> h, CancellationToken ct) =>
                h.Run(new AdjustBonusCommand(userId, b.Amount, b.Comment), ct))
            .RequirePermission(Permissions.Marketing.ManageBonuses);

        g.MapGet("/banners", (IHandler<ListBannersQuery, IReadOnlyList<BannerDto>> h, CancellationToken ct) => h.Run(new ListBannersQuery(), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        g.MapPost("/banners", (SaveBannerCommand c, IHandler<SaveBannerCommand, BannerDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        g.MapPost("/banners/{id:guid}/delete", (Guid id, IHandler<DeleteBannerCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteBannerCommand(id), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);

        g.MapGet("/collections", (IHandler<ListCollectionsQuery, IReadOnlyList<CollectionDto>> h, CancellationToken ct) => h.Run(new ListCollectionsQuery(), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        g.MapPost("/collections", (SaveCollectionCommand c, IHandler<SaveCollectionCommand, CollectionDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);
        g.MapPost("/collections/{id:guid}/delete", (Guid id, IHandler<DeleteCollectionCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteCollectionCommand(id), ct))
            .RequirePermission(Permissions.Marketing.ManageBanners);

        g.MapGet("/abandoned-carts", ([AsParameters] ListAbandonedCartsQuery q, IHandler<ListAbandonedCartsQuery, PagedResult<AbandonedCartDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Marketing.ManageDiscounts);

        // ---- Свои запросы на подтверждение (доступно любому админу) ----
        g.MapGet("/approval-requests/my", (IHandler<ListMyApprovalsQuery, IReadOnlyList<ApprovalDto>> h, CancellationToken ct) => h.Run(new ListMyApprovalsQuery(), ct));
    }
}
