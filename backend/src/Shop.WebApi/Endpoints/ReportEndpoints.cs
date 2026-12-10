using Shop.Application.Common;
using Shop.Application.Features.Admin;
using Shop.Application.Features.Reports;
using Shop.Domain.Access;
using Shop.WebApi.Infrastructure;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>Отчёты и выгрузки.</summary>
public static class ReportEndpoints
{
    private static readonly (string Type, string Permission)[] Reports =
    [
        (ReportTypes.Sales, Permissions.Reports.Sales),
        (ReportTypes.Delivery, Permissions.Reports.Delivery),
        (ReportTypes.Couriers, Permissions.Reports.Delivery),
        (ReportTypes.Promo, Permissions.Reports.Sales),
        (ReportTypes.AbandonedCarts, Permissions.Reports.Sales),
        (ReportTypes.Conversion, Permissions.Reports.Sales),
    ];

    public static async Task<IResult> Download<TReq>(this IHandler<TReq, Shop.Application.Common.FileResult> handler, TReq request,
        HttpContext http, CancellationToken ct)
    {
        var result = await handler.Handle(request, ct);
        if (!result.IsSuccess) return Http.ToProblem(result.Error!);
        http.Response.Headers.CacheControl = "private, no-store";
        return Results.File(result.Value!.Content, result.Value.ContentType, result.Value.FileName);
    }

    public static void MapReports(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/api/admin").WithTags("Reports").RequireAuthorization(Policies.Admin);

        // Отдельный путь на каждый отчёт, чтобы у каждого было своё право.
        foreach (var (type, permission) in Reports)
        {
            admin.MapGet($"/reports/{type}", (DateTime? from, DateTime? to, IHandler<ReportQuery, ReportDto> h, CancellationToken ct) =>
                    h.Run(new ReportQuery(type, from, to), ct))
                .RequirePermission(permission);
            admin.MapGet($"/reports/{type}/export", (DateTime? from, DateTime? to, IHandler<ExportReportQuery, Shop.Application.Common.FileResult> h,
                        HttpContext http, CancellationToken ct) =>
                    h.Download(new ExportReportQuery(type, from, to), http, ct))
                .RequirePermission(permission).RequirePermission(Permissions.Reports.Export);
        }

        admin.MapGet("/couriers/payouts", (DateTime? from, DateTime? to, IHandler<CourierPayoutsQuery, CourierPayoutsDto> h, CancellationToken ct) =>
                h.Run(new CourierPayoutsQuery(from, to), ct))
            .RequirePermission(Permissions.Couriers.Payouts);
        admin.MapGet("/couriers/payouts/export", (DateTime? from, DateTime? to, IHandler<ExportCourierPayoutsQuery, Shop.Application.Common.FileResult> h,
                    HttpContext http, CancellationToken ct) =>
                h.Download(new ExportCourierPayoutsQuery(from, to), http, ct))
            .RequirePermission(Permissions.Couriers.Payouts);

        // ---- Импорт и экспорт товаров ----
        admin.MapPost("/products/import", async (IFormFile file, bool? apply, IHandler<ImportProductsCommand, ImportResultDto> h, CancellationToken ct) =>
            {
                if (file.Length > ImportProductsHandler.MaxBytes)
                    return Http.ToProblem(Errors.Validation("Файл слишком большой (максимум 5 МБ).", "file_too_large"));
                using var buffer = new MemoryStream();
                await file.CopyToAsync(buffer, ct);
                // Без apply=true — только предпросмотр.
                return await h.Run(new ImportProductsCommand(buffer.ToArray(), apply ?? false), ct);
            })
            .RequirePermission(Permissions.Products.Import).DisableAntiforgery();
        admin.MapGet("/products/export", (string? format, IHandler<ExportProductsQuery, Shop.Application.Common.FileResult> h,
                    HttpContext http, CancellationToken ct) =>
                h.Download(new ExportProductsQuery(format), http, ct))
            .RequirePermission(Permissions.Products.Import);

        var super = app.MapGroup("/api/superadmin").WithTags("SuperAdmin").RequireAuthorization(Policies.SuperAdmin);
        super.MapGet("/reports/finance", (DateTime? from, DateTime? to, IHandler<FinanceReportQuery, ReportDto> h, CancellationToken ct) =>
            h.Run(new FinanceReportQuery(from, to), ct));
        super.MapGet("/reports/finance/export", (DateTime? from, DateTime? to, IHandler<ExportFinanceReportQuery, Shop.Application.Common.FileResult> h,
                HttpContext http, CancellationToken ct) =>
            h.Download(new ExportFinanceReportQuery(from, to), http, ct));
    }
}
