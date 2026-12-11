using Shop.Application.Common;
using Shop.Application.Features.Couriers;
using Shop.Application.Features.Notifications;
using Shop.Domain.Delivery;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Панель курьера.</summary>
public static class CourierEndpoints
{
    public sealed record ShiftStartBody(TransportType? Transport);
    public sealed record BreakBody(bool OnBreak);
    public sealed record LocationBody(double Lat, double Lng, double? Accuracy);
    public sealed record StatusBody(string? Status, string? Code, string? Reason, string? Comment, string? PhotoUrl,
        IReadOnlyList<PartialItem>? DeliveredItems, IReadOnlyList<string>? Serials, bool? LeftWithoutHandover = null);
    public sealed record PartialPreviewBody(IReadOnlyList<PartialItem>? DeliveredItems);
    public sealed record PaymentBody(string? Method);
    public sealed record ReadBody(IReadOnlyList<Guid>? Ids);

    public static void MapCourier(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/courier").WithTags("Courier").RequireAuthorization(Policies.Courier);

        g.MapGet("/shift", (IHandler<GetShiftQuery, ShiftDto> h, CancellationToken ct) => h.Run(new GetShiftQuery(), ct));
        g.MapPost("/shift/start", (ShiftStartBody? b, IHandler<StartShiftCommand, ShiftDto> h, CancellationToken ct) =>
            h.Run(new StartShiftCommand(b?.Transport), ct));
        g.MapPost("/shift/end", (IHandler<EndShiftCommand, ShiftDto> h, CancellationToken ct) => h.Run(new EndShiftCommand(), ct));
        g.MapPost("/shift/break", (BreakBody b, IHandler<SetBreakCommand, ShiftDto> h, CancellationToken ct) => h.Run(new SetBreakCommand(b.OnBreak), ct));
        g.MapPost("/location", (LocationBody b, IHandler<UpdateLocationCommand, Unit> h, CancellationToken ct) => h.Run(new UpdateLocationCommand(b.Lat, b.Lng, b.Accuracy), ct));

        g.MapGet("/orders", (string? tab, IHandler<ListCourierOrdersQuery, IReadOnlyList<CourierOrderDto>> h, CancellationToken ct) =>
            h.Run(new ListCourierOrdersQuery(tab), ct));
        g.MapGet("/orders/{id:guid}", (Guid id, IHandler<GetCourierOrderQuery, CourierOrderDto> h, CancellationToken ct) => h.Run(new GetCourierOrderQuery(id), ct));
        g.MapPost("/orders/{id:guid}/accept", (Guid id, IHandler<AcceptOrderCommand, CourierOrderDto> h, CancellationToken ct) => h.Run(new AcceptOrderCommand(id), ct));
        g.MapPost("/orders/{id:guid}/status", (Guid id, StatusBody b, IHandler<CourierStatusCommand, CourierOrderDto> h, CancellationToken ct) =>
            h.Run(new CourierStatusCommand(id, b.Status, b.Code, b.Reason, b.Comment, b.PhotoUrl, b.DeliveredItems, b.Serials, b.LeftWithoutHandover ?? false), ct));
        g.MapPost("/orders/{id:guid}/partial-preview", (Guid id, PartialPreviewBody b, IHandler<PartialPreviewCommand, PartialPreviewDto> h, CancellationToken ct) =>
            h.Run(new PartialPreviewCommand(id, b.DeliveredItems), ct));
        g.MapPost("/orders/{id:guid}/payment", (Guid id, PaymentBody b, IHandler<CourierPaymentCommand, CourierOrderDto> h, CancellationToken ct) =>
            h.Run(new CourierPaymentCommand(id, b.Method), ct));

        g.MapGet("/stats", (DateTime? from, DateTime? to, IHandler<CourierStatsQuery, CourierStatsDto> h, CancellationToken ct) =>
            h.Run(new CourierStatsQuery(from, to), ct));

        g.MapGet("/notifications", (bool? unreadOnly, int? limit, IHandler<ListFeedQuery, FeedDto> h, CancellationToken ct) =>
            h.Run(new ListFeedQuery(unreadOnly ?? false, limit ?? 50), ct));
        g.MapPost("/notifications/read", (ReadBody? b, IHandler<MarkFeedReadCommand, Unit> h, CancellationToken ct) =>
            h.Run(new MarkFeedReadCommand(b?.Ids), ct));
    }
}
