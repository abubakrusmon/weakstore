using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Orders;
using Shop.Application.Features.Reviews;
using Shop.Domain.Access;
using Shop.Domain.Delivery;
using Shop.Domain.Reviews;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Панель админа: дашборд, диспетчерская, зоны и слоты, фото, покупатели, отзывы.</summary>
public static class AdminExtraEndpoints
{
    public sealed record ReassignBody(Guid CourierId, string? Reason);
    public sealed record UpdateCourierBody(string Name, string Phone, string? Email, TransportType Transport, IReadOnlyList<Guid>? ZoneIds);
    public sealed record TariffsBody(decimal RatePerOrder, decimal RatePerFailed);
    public sealed record HandoverBody(decimal Amount);
    public sealed record ZoneBody(string Name, decimal Price, decimal? FreeFrom, decimal MinOrderAmount, string? PolygonGeoJson,
        IReadOnlyList<string>? Districts, bool ExpressEnabled, bool IsActive);
    public sealed record SlotUpdateBody(TimeOnly From, TimeOnly To, int Capacity);
    public sealed record BlockBody(bool Block);
    public sealed record ModerateBody(bool Approve, string? Reason);

    public static void MapAdminExtra(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(Policies.Admin);

        g.MapGet("/dashboard", (DateTime? from, DateTime? to, IHandler<DashboardQuery, DashboardDto> h, CancellationToken ct) =>
                h.Run(new DashboardQuery(from, to), ct))
            .RequirePermission(Permissions.Orders.View);

        // ---- Диспетчерская и курьеры ----
        g.MapPost("/orders/{id:guid}/reassign", (Guid id, ReassignBody b, IHandler<AdminReassignCourierCommand, OrderDto> h, CancellationToken ct) =>
                h.Run(new AdminReassignCourierCommand(id, b.CourierId, b.Reason), ct))
            .RequirePermission(Permissions.Orders.AssignCourier);
        g.MapGet("/couriers/live", (IHandler<LiveCouriersQuery, LiveDispatchDto> h, CancellationToken ct) => h.Run(new LiveCouriersQuery(), ct))
            .RequirePermission(Permissions.Couriers.View);
        g.MapPut("/couriers/{id:guid}", (Guid id, UpdateCourierBody b, IHandler<UpdateCourierCommand, CourierAdminDto> h, CancellationToken ct) =>
                h.Run(new UpdateCourierCommand(id, b.Name, b.Phone, b.Email, b.Transport, b.ZoneIds), ct))
            .RequirePermission(Permissions.Couriers.Manage);
        g.MapGet("/couriers/{id:guid}/stats", (Guid id, DateTime? from, DateTime? to, IHandler<AdminCourierStatsQuery, CourierStatsDto> h, CancellationToken ct) =>
                h.Run(new AdminCourierStatsQuery(id, from, to), ct))
            .RequirePermission(Permissions.Couriers.View);
        g.MapGet("/couriers/tariffs", (IHandler<GetTariffsQuery, TariffsDto> h, CancellationToken ct) => h.Run(new GetTariffsQuery(), ct))
            .RequirePermission(Permissions.Couriers.Tariffs);
        g.MapPut("/couriers/tariffs", (TariffsBody b, IHandler<SetTariffsCommand, TariffsDto> h, CancellationToken ct) =>
                h.Run(new SetTariffsCommand(b.RatePerOrder, b.RatePerFailed), ct))
            .RequirePermission(Permissions.Couriers.Tariffs);
        g.MapPost("/couriers/{id:guid}/cash-handover", (Guid id, HandoverBody b, IHandler<CashHandoverCommand, CashHandoverDto> h, CancellationToken ct) =>
                h.Run(new CashHandoverCommand(id, b.Amount), ct))
            .RequirePermission(Permissions.Couriers.Payouts);

        // ---- Зоны и слоты ----
        g.MapPut("/zones/{id:guid}", (Guid id, ZoneBody b, IHandler<UpdateZoneCommand, ZoneDto> h, CancellationToken ct) =>
                h.Run(new UpdateZoneCommand(id, b.Name, b.Price, b.FreeFrom, b.MinOrderAmount, b.PolygonGeoJson, b.Districts, b.ExpressEnabled, b.IsActive), ct))
            .RequirePermission(Permissions.Delivery.ManageZones);
        g.MapDelete("/zones/{id:guid}", (Guid id, IHandler<DeleteZoneCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteZoneCommand(id), ct))
            .RequirePermission(Permissions.Delivery.ManageZones);
        g.MapGet("/slots", (Guid? zoneId, DateOnly? from, DateOnly? to, IHandler<AdminListSlotsQuery, IReadOnlyList<AdminSlotDto>> h, CancellationToken ct) =>
                h.Run(new AdminListSlotsQuery(zoneId, from, to), ct))
            .RequirePermission(Permissions.Delivery.ManageSlots);
        g.MapPost("/slots", (CreateSlotCommand c, IHandler<CreateSlotCommand, AdminSlotDto> h, CancellationToken ct) => h.Run(c, ct))
            .RequirePermission(Permissions.Delivery.ManageSlots);
        g.MapPut("/slots/{id:guid}", (Guid id, SlotUpdateBody b, IHandler<UpdateSlotCommand, AdminSlotDto> h, CancellationToken ct) =>
                h.Run(new UpdateSlotCommand(id, b.From, b.To, b.Capacity), ct))
            .RequirePermission(Permissions.Delivery.ManageSlots);
        g.MapDelete("/slots/{id:guid}", (Guid id, IHandler<DeleteSlotCommand, Unit> h, CancellationToken ct) => h.Run(new DeleteSlotCommand(id), ct))
            .RequirePermission(Permissions.Delivery.ManageSlots);

        // ---- Фото товаров (multipart, поле file). Защита от CSRF не нужна: вход только по Bearer-токену. ----
        g.MapPost("/products/{id:guid}/images", async (Guid id, IFormFile file, IHandler<UploadProductImageCommand, AdminProductDto> h, CancellationToken ct) =>
            {
                if (file.Length > UploadProductImageHandler.MaxBytes)
                    return Http.ToProblem(Errors.Validation("Файл слишком большой (максимум 5 МБ).", "image_too_large"));
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                return await h.Run(new UploadProductImageCommand(id, buffer.ToArray()), ct);
            })
            .RequirePermission(Permissions.Products.Edit).DisableAntiforgery();
        g.MapDelete("/products/{id:guid}/images", (Guid id, string? url, IHandler<DeleteProductImageCommand, AdminProductDto> h, CancellationToken ct) =>
                h.Run(new DeleteProductImageCommand(id, url), ct))
            .RequirePermission(Permissions.Products.Edit);

        // ---- Покупатели ----
        g.MapGet("/customers", ([AsParameters] ListCustomersQuery q, IHandler<ListCustomersQuery, PagedResult<CustomerDto>> h, CancellationToken ct) => h.Run(q, ct))
            .RequirePermission(Permissions.Customers.View);
        g.MapGet("/customers/{id:guid}", (Guid id, IHandler<GetCustomerQuery, CustomerDetailsDto> h, CancellationToken ct) => h.Run(new GetCustomerQuery(id), ct))
            .RequirePermission(Permissions.Customers.View);
        g.MapPost("/customers/{id:guid}/block", (Guid id, BlockBody b, IHandler<BlockCustomerCommand, Unit> h, CancellationToken ct) =>
                h.Run(new BlockCustomerCommand(id, b.Block), ct))
            .RequirePermission(Permissions.Customers.Block);

        // ---- Модерация отзывов ----
        g.MapGet("/reviews", (ReviewStatus? status, int? page, int? pageSize, IHandler<AdminListReviewsQuery, PagedResult<AdminReviewDto>> h, CancellationToken ct) =>
                h.Run(new AdminListReviewsQuery(status, page ?? 1, pageSize ?? 30), ct))
            .RequirePermission(Permissions.Content.ModerateReviews);
        g.MapPost("/reviews/{id:guid}/moderate", (Guid id, ModerateBody b, IHandler<ModerateReviewCommand, Unit> h, CancellationToken ct) =>
                h.Run(new ModerateReviewCommand(id, b.Approve, b.Reason), ct))
            .RequirePermission(Permissions.Content.ModerateReviews);
    }
}
