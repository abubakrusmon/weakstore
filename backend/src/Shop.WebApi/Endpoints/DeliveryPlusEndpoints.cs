using Shop.Application.Common;
using Shop.Application.Features.Couriers;
using Shop.Domain.Access;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Автоназначение, маршруты, фото вручения, подменные номера, график смен и чат.</summary>
public static class DeliveryPlusEndpoints
{
    public sealed record ScheduleBody(DateOnly Date, TimeOnly From, TimeOnly To, Guid? ZoneId, string? Note);
    public sealed record RouteOrderBody(IReadOnlyList<Guid>? OrderIds);
    public sealed record ChatBody(string? Text);

    public static void MapDeliveryPlus(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Admin").RequireAuthorization(Policies.Admin);

        // ---- Автоназначение ----
        admin.MapGet("/delivery/auto-assign", (IHandler<AutoAssignStatusQuery, AutoAssignStatusDto> h, CancellationToken ct) =>
                h.Run(new AutoAssignStatusQuery(), ct))
            .RequirePermission(Permissions.Orders.AssignCourier);
        admin.MapGet("/delivery/auto-assign/log", (Guid? orderId, int? page, int? pageSize,
                    IHandler<ListAssignmentDecisionsQuery, PagedResult<AssignmentDecisionDto>> h, CancellationToken ct) =>
                h.Run(new ListAssignmentDecisionsQuery(orderId, page ?? 1, pageSize ?? 50), ct))
            .RequirePermission(Permissions.Orders.AssignCourier);
        admin.MapPost("/delivery/auto-assign/run", (IHandler<RunAutoAssignCommand, AutoAssignRunDto> h, CancellationToken ct) =>
                h.Run(new RunAutoAssignCommand(), ct))
            .RequirePermission(Permissions.Orders.AssignCourier);

        // ---- Фото вручения ----
        admin.MapGet("/orders/{id:guid}/photos", (Guid id, IHandler<ListDeliveryPhotosQuery, IReadOnlyList<DeliveryPhotoDto>> h, CancellationToken ct) =>
                h.Run(new ListDeliveryPhotosQuery(id), ct))
            .RequirePermission(Permissions.Orders.View);
        admin.MapGet("/orders/{id:guid}/photos/{photoId:guid}", async (Guid id, Guid photoId,
                    IHandler<GetDeliveryPhotoQuery, DeliveryPhotoFile> h, HttpContext http, CancellationToken ct) =>
            {
                var result = await h.Handle(new GetDeliveryPhotoQuery(id, photoId), ct);
                if (!result.IsSuccess) return Http.ToProblem(result.Error!);
                http.Response.Headers.CacheControl = "private, no-store";
                http.Response.Headers.XContentTypeOptions = "nosniff";
                return Results.File(result.Value!.Content, result.Value.ContentType);
            })
            .RequirePermission(Permissions.Orders.View);

        // ---- График смен ----
        admin.MapGet("/couriers/{id:guid}/schedule", (Guid id, DateOnly? from, DateOnly? to,
                    IHandler<AdminListScheduleQuery, IReadOnlyList<ScheduleEntryDto>> h, CancellationToken ct) =>
                h.Run(new AdminListScheduleQuery(id, from, to), ct))
            .RequirePermission(Permissions.Couriers.View);
        admin.MapPost("/couriers/{id:guid}/schedule", (Guid id, ScheduleBody b, IHandler<SaveScheduleEntryCommand, ScheduleEntryDto> h, CancellationToken ct) =>
                h.Run(new SaveScheduleEntryCommand(id, null, b.Date, b.From, b.To, b.ZoneId, b.Note), ct))
            .RequirePermission(Permissions.Couriers.Manage);
        admin.MapPut("/couriers/{id:guid}/schedule/{entryId:guid}", (Guid id, Guid entryId, ScheduleBody b,
                    IHandler<SaveScheduleEntryCommand, ScheduleEntryDto> h, CancellationToken ct) =>
                h.Run(new SaveScheduleEntryCommand(id, entryId, b.Date, b.From, b.To, b.ZoneId, b.Note), ct))
            .RequirePermission(Permissions.Couriers.Manage);
        admin.MapDelete("/couriers/{id:guid}/schedule/{entryId:guid}", (Guid id, Guid entryId,
                    IHandler<DeleteScheduleEntryCommand, Unit> h, CancellationToken ct) =>
                h.Run(new DeleteScheduleEntryCommand(id, entryId), ct))
            .RequirePermission(Permissions.Couriers.Manage);

        // ---- Чат ----
        admin.MapGet("/couriers/chats", (IHandler<ChatConversationsQuery, IReadOnlyList<ChatConversationDto>> h, CancellationToken ct) =>
                h.Run(new ChatConversationsQuery(), ct))
            .RequirePermission(Permissions.Couriers.Chat);
        admin.MapGet("/couriers/{id:guid}/chat", (Guid id, DateTime? before, int? limit,
                    IHandler<AdminChatQuery, IReadOnlyList<ChatMessageDto>> h, CancellationToken ct) =>
                h.Run(new AdminChatQuery(id, before, limit ?? 50), ct))
            .RequirePermission(Permissions.Couriers.Chat);
        admin.MapPost("/couriers/{id:guid}/chat", (Guid id, ChatBody b, IHandler<AdminSendChatCommand, ChatMessageDto> h, CancellationToken ct) =>
                h.Run(new AdminSendChatCommand(id, b.Text), ct))
            .RequirePermission(Permissions.Couriers.Chat);

        // ---- Курьер ----
        admin.MapGet("/couriers/{id:guid}/locations", (Guid id, DateTime? from, DateTime? to, bool? onlySuspicious,
                    IHandler<CourierLocationsQuery, IReadOnlyList<CourierLocationDto>> h, CancellationToken ct) =>
                h.Run(new CourierLocationsQuery(id, from, to, onlySuspicious ?? false), ct))
            .RequirePermission(Permissions.Couriers.View);

        var courier = app.MapGroup("/api/courier").WithTags("Courier").RequireAuthorization(Policies.Courier);

        courier.MapGet("/route", (IHandler<GetRouteQuery, RouteDto> h, CancellationToken ct) => h.Run(new GetRouteQuery(), ct));
        courier.MapPut("/route/order", (RouteOrderBody b, IHandler<SetRouteOrderCommand, RouteDto> h, CancellationToken ct) =>
            h.Run(new SetRouteOrderCommand(b.OrderIds), ct));
        courier.MapPost("/orders/{id:guid}/photo", async (Guid id, IFormFile file,
                IHandler<UploadDeliveryPhotoCommand, DeliveryPhotoDto> h, CancellationToken ct) =>
            {
                if (file.Length > UploadDeliveryPhotoHandler.MaxBytes)
                    return Http.ToProblem(Errors.Validation("Файл слишком большой (максимум 5 МБ).", "image_too_large"));
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                return await h.Run(new UploadDeliveryPhotoCommand(id, buffer.ToArray()), ct);
            })
            .DisableAntiforgery();
        courier.MapGet("/orders/{id:guid}/call-number", (Guid id, IHandler<CourierCallNumberQuery, CallNumberDto> h, CancellationToken ct) =>
            h.Run(new CourierCallNumberQuery(id), ct));
        courier.MapGet("/schedule", (DateOnly? from, DateOnly? to, IHandler<MyScheduleQuery, IReadOnlyList<ScheduleEntryDto>> h, CancellationToken ct) =>
            h.Run(new MyScheduleQuery(from, to), ct));
        courier.MapGet("/chat", (DateTime? before, int? limit, IHandler<MyChatQuery, IReadOnlyList<ChatMessageDto>> h, CancellationToken ct) =>
            h.Run(new MyChatQuery(before, limit ?? 50), ct));
        courier.MapPost("/chat", (ChatBody b, IHandler<SendMyChatCommand, ChatMessageDto> h, CancellationToken ct) =>
            h.Run(new SendMyChatCommand(b.Text), ct));

        // ---- Покупатель ----
        app.MapGroup("/api/store").WithTags("Store").RequireAuthorization(Policies.Customer)
            .MapGet("/orders/{id:guid}/call-courier-number", (Guid id, IHandler<CustomerCallNumberQuery, CallNumberDto> h, CancellationToken ct) =>
                h.Run(new CustomerCallNumberQuery(id), ct));
    }
}
