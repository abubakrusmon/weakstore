using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Shop.Application.Features.Orders;

namespace Shop.Infrastructure.Services;

/// <summary>Секция «Payments:Http»: платёжный провайдер, описанный настройками.</summary>
public sealed class HttpPaymentOptions : HttpProviderOptions
{
    public const string Section = "Payments:Http";
    public string MerchantId { get; set; } = "";
    public string ReturnUrl { get; set; } = "";

    public HttpCall Create { get; set; } = new();
    public HttpCall Capture { get; set; } = new();
    public HttpCall Void { get; set; } = new();
    public HttpCall Refund { get; set; } = new();
    /// <summary>Необязательно: без него сверка состояния не выполняется.</summary>
    public HttpCall Status { get; set; } = new() { Method = "GET" };

    public string IdPath { get; set; } = "id";
    public string RedirectPath { get; set; } = "redirect_url";
    public string StatusPath { get; set; } = "status";
    public string CapturedAmountPath { get; set; } = "amount";
    /// <summary>Значения статуса у провайдера; несколько — через запятую.</summary>
    public string PendingValues { get; set; } = "pending";
    public string AuthorizedValues { get; set; } = "authorized";
    public string CapturedValues { get; set; } = "captured";
    public string CanceledValues { get; set; } = "canceled";
    /// <summary>Статусы, при которых ответ 200 всё равно означает отказ.</summary>
    public string FailedValues { get; set; } = "failed,declined";

    private IEnumerable<HttpCall> Required => [Create, Capture, Void, Refund];

    public bool IsConfigured => Required.All(c => c.Url.Length > 0 && HttpTemplate.IsAllowedUrl(c.Url))
        && (Status.Url.Length == 0 || HttpTemplate.IsAllowedUrl(Status.Url));
}

/// <summary>
/// Подстановки: {amount}, {amountMinor} (в дирамах), {currency}, {orderId}, {orderNumber}, {paymentId}, {providerPaymentId},
/// {hold}, {capture}, {reason}, {returnUrl}, {merchantId}, {idempotencyKey}, {key}. Ключ идемпотентности уходит заголовком Idempotency-Key.
/// </summary>
public sealed class HttpPaymentProvider(HttpClient http, HttpPaymentOptions options, ILogger<HttpPaymentProvider> logger) : IPaymentProvider
{
    public string Name => "http";

    private static string Amount(decimal v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    private static Dictionary<string, string> Money(decimal amount, string currency) => new()
    {
        ["amount"] = Amount(amount),
        ["amountMinor"] = ((long)Math.Round(amount * 100)).ToString(CultureInfo.InvariantCulture),
        ["currency"] = currency
    };

    public async Task<ProviderPaymentResponse> CreateAsync(ProviderPaymentRequest r, CancellationToken ct)
    {
        var values = Money(r.Amount, r.Currency);
        values["orderId"] = r.OrderId.ToString();
        values["orderNumber"] = r.OrderNumber.ToString(CultureInfo.InvariantCulture);
        values["paymentId"] = r.PaymentId.ToString();
        values["hold"] = r.Hold ? "true" : "false";
        values["capture"] = r.Hold ? "false" : "true";
        values["returnUrl"] = options.ReturnUrl.Replace("{orderId}", r.OrderId.ToString());

        var (json, error) = await SendAsync(options.Create, values, $"create-{r.PaymentId:N}", ct);
        if (json is { } root && HttpTemplate.Read(root, options.IdPath) is { Length: > 0 } id
            && HttpTemplate.Read(root, options.RedirectPath) is { Length: > 0 } url)
            return new ProviderPaymentResponse(true, id, url, null);
        return new ProviderPaymentResponse(false, null, null, error ?? "Провайдер не вернул ссылку на оплату.");
    }

    public Task<ProviderResult> CaptureAsync(string providerPaymentId, decimal amount, CancellationToken ct) =>
        OperationAsync(options.Capture, providerPaymentId, amount, "", $"capture-{providerPaymentId}", ct);

    public Task<ProviderResult> VoidAsync(string providerPaymentId, CancellationToken ct) =>
        OperationAsync(options.Void, providerPaymentId, 0, "", $"cancel-{providerPaymentId}", ct);

    public Task<ProviderResult> RefundAsync(string providerPaymentId, decimal amount, string? reason, CancellationToken ct) =>
        OperationAsync(options.Refund, providerPaymentId, amount, reason ?? "", $"refund-{Guid.NewGuid():N}", ct);

    public async Task<ProviderStatusResult> GetStatusAsync(string providerPaymentId, CancellationToken ct)
    {
        if (options.Status.Url.Length == 0) return new ProviderStatusResult(false, Error: "Адрес проверки состояния не задан.");
        var (json, error) = await SendAsync(options.Status, new() { ["providerPaymentId"] = providerPaymentId }, null, ct);
        if (json is not { } root) return new ProviderStatusResult(false, Error: error);

        var status = HttpTemplate.Read(root, options.StatusPath);
        var state = Matches(options.PendingValues, status) ? ProviderPaymentState.Pending
            : Matches(options.AuthorizedValues, status) ? ProviderPaymentState.Authorized
            : Matches(options.CapturedValues, status) ? ProviderPaymentState.Captured
            : Matches(options.CanceledValues, status) ? ProviderPaymentState.Canceled
            : ProviderPaymentState.Unknown;
        var captured = state == ProviderPaymentState.Captured
            && decimal.TryParse(HttpTemplate.Read(root, options.CapturedAmountPath), NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : 0;
        return new ProviderStatusResult(true, state, captured);
    }

    private static bool Matches(string values, string? status) => status is not null
        && values.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains(status, StringComparer.OrdinalIgnoreCase);

    private async Task<ProviderResult> OperationAsync(HttpCall call, string providerPaymentId, decimal amount, string reason, string idempotencyKey, CancellationToken ct)
    {
        var values = Money(amount, Application.Features.Orders.Money.Currency);
        values["providerPaymentId"] = providerPaymentId;
        values["reason"] = reason;
        var (json, error) = await SendAsync(call, values, idempotencyKey, ct);
        if (json is not { } root) return new ProviderResult(false, null, error);
        return Matches(options.FailedValues, HttpTemplate.Read(root, options.StatusPath))
            ? new ProviderResult(false, null, "Платёжный провайдер отклонил операцию.")
            : new ProviderResult(true, HttpTemplate.Read(root, options.IdPath) ?? providerPaymentId);
    }

    private async Task<(JsonElement? Json, string? Error)> SendAsync(HttpCall call, Dictionary<string, string> values, string? idempotencyKey, CancellationToken ct)
    {
        values["merchantId"] = options.MerchantId;
        values["idempotencyKey"] = idempotencyKey ?? "";
        using var request = HttpTemplate.Request(options, call, values);
        if (idempotencyKey is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("Платёжный провайдер ответил {Status}", (int)response.StatusCode);
                return (null, $"Платёжный провайдер ответил ошибкой {(int)response.StatusCode}.");
            }
            var text = await response.Content.ReadAsStringAsync(ct);
            using var json = JsonDocument.Parse(text.Length == 0 ? "{}" : text);
            return (json.RootElement.Clone(), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Платёжный провайдер недоступен: {Error}", ex.GetType().Name);
            return (null, "Платёжный провайдер недоступен.");
        }
    }
}
