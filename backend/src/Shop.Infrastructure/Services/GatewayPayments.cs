using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Shop.Application.Features.Orders;

namespace Shop.Infrastructure.Services;

/// <summary>Секция «Payments:Gateway». Ключи задаются переменными окружения и в репозиторий не попадают.</summary>
public sealed class GatewayOptions
{
    public const string Section = "Payments:Gateway";
    public string BaseUrl { get; set; } = "";
    public string MerchantId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string WebhookSecret { get; set; } = "";
    /// <summary>Куда провайдер вернёт покупателя; {orderId} заменяется на номер заказа в системе.</summary>
    public string ReturnUrl { get; set; } = "";

    /// <summary>Только HTTPS; HTTP разрешён для локальной песочницы.</summary>
    public bool IsConfigured => ApiKey.Length > 0 && Uri.TryCreate(BaseUrl, UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));
}

/// <summary>Подпись вебхука: «t=unix-время,v1=hex(HMAC-SHA256(время + "." + тело))». Старые сообщения не принимаются.</summary>
public static class GatewaySignature
{
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    public static string Create(string secret, DateTime utcNow, byte[] body)
    {
        var t = new DateTimeOffset(utcNow, TimeSpan.Zero).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        return $"t={t},v1={Compute(secret, t, body)}";
    }

    public static bool Verify(string secret, string? header, byte[] body, DateTime utcNow)
    {
        if (secret.Length == 0 || header is null) return false;
        var parts = header.Split(',').Select(p => p.Split('=', 2)).Where(p => p.Length == 2).ToLookup(p => p[0].Trim(), p => p[1].Trim());
        if (parts["t"].FirstOrDefault() is not { } t || !long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return false;
        var age = new DateTimeOffset(utcNow, TimeSpan.Zero).ToUnixTimeSeconds() - seconds;
        if (Math.Abs(age) > Tolerance.TotalSeconds) return false;
        var expected = Encoding.ASCII.GetBytes(Compute(secret, t, body));
        // Подписей может быть несколько, пока провайдер меняет секрет.
        return parts["v1"].Any(v => CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(v.ToLowerInvariant())));
    }

    private static string Compute(string secret, string t, byte[] body) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), (byte[])[.. Encoding.ASCII.GetBytes(t + "."), .. body]));
}

/// <summary>
/// Образец адаптера типового платёжного провайдера (REST, двухстадийная оплата, Idempotency-Key, вебхуки, сверка).
/// Для конкретного банка поправьте пути и поля по его документации; остальной код магазина менять не нужно.
/// </summary>
public sealed class GatewayPaymentProvider(HttpClient http, GatewayOptions options, ILogger<GatewayPaymentProvider> logger) : IPaymentProvider
{
    public string Name => "gateway";

    private sealed record Money(string? Value, string? Currency);
    private sealed record Confirmation(string? Confirmation_Url);
    private sealed record Payment(string? Id, string? Status, Money? Amount, Confirmation? Confirmation);

    private static Money Of(decimal amount, string currency) => new(amount.ToString("0.00", CultureInfo.InvariantCulture), currency);

    public async Task<ProviderPaymentResponse> CreateAsync(ProviderPaymentRequest r, CancellationToken ct)
    {
        var body = new
        {
            amount = Of(r.Amount, r.Currency),
            capture = !r.Hold,
            description = $"Заказ №{r.OrderNumber}",
            metadata = new { order_id = r.OrderId, payment_id = r.PaymentId },
            confirmation = new { type = "redirect", return_url = options.ReturnUrl.Replace("{orderId}", r.OrderId.ToString()) }
        };
        var (payment, error) = await SendAsync(HttpMethod.Post, "payments", body, $"create-{r.PaymentId:N}", ct);
        return payment is { Id: { } id, Confirmation.Confirmation_Url: { } url }
            ? new ProviderPaymentResponse(true, id, url, null)
            : new ProviderPaymentResponse(false, null, null, error ?? "Провайдер не вернул ссылку на оплату.");
    }

    public async Task<ProviderResult> CaptureAsync(string providerPaymentId, decimal amount, CancellationToken ct) =>
        Result(await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(providerPaymentId)}/capture",
            new { amount = Of(amount, Shop.Application.Features.Orders.Money.Currency) }, $"capture-{providerPaymentId}", ct));

    public async Task<ProviderResult> VoidAsync(string providerPaymentId, CancellationToken ct) =>
        Result(await SendAsync(HttpMethod.Post, $"payments/{Uri.EscapeDataString(providerPaymentId)}/cancel",
            new { }, $"cancel-{providerPaymentId}", ct));

    public async Task<ProviderResult> RefundAsync(string providerPaymentId, decimal amount, string? reason, CancellationToken ct) =>
        Result(await SendAsync(HttpMethod.Post, "refunds", new
        {
            payment_id = providerPaymentId,
            amount = Of(amount, Shop.Application.Features.Orders.Money.Currency),
            description = reason
        }, $"refund-{Guid.NewGuid():N}", ct));

    public async Task<ProviderStatusResult> GetStatusAsync(string providerPaymentId, CancellationToken ct)
    {
        var (payment, error) = await SendAsync(HttpMethod.Get, $"payments/{Uri.EscapeDataString(providerPaymentId)}", null, null, ct);
        if (payment is null) return new ProviderStatusResult(false, Error: error);
        var state = payment.Status switch
        {
            "pending" => ProviderPaymentState.Pending,
            "waiting_for_capture" => ProviderPaymentState.Authorized,
            "succeeded" => ProviderPaymentState.Captured,
            "canceled" => ProviderPaymentState.Canceled,
            _ => ProviderPaymentState.Unknown
        };
        var captured = state == ProviderPaymentState.Captured
            && decimal.TryParse(payment.Amount?.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : 0;
        return new ProviderStatusResult(true, state, captured);
    }

    private static ProviderResult Result((Payment? Payment, string? Error) response) =>
        response.Payment is { } p && p.Status != "canceled_by_error" ? new ProviderResult(true, p.Id) : new ProviderResult(false, null, response.Error);

    private async Task<(Payment? Payment, string? Error)> SendAsync(HttpMethod method, string path, object? body, string? idempotencyKey, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri(options.BaseUrl.TrimEnd('/') + "/"), path));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey);
        if (options.MerchantId.Length > 0) request.Headers.Add("X-Merchant-Id", options.MerchantId);
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (body is not null) request.Content = JsonContent.Create(body);
        try
        {
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                // Тело ответа в лог не пишем: провайдеры возвращают в нём данные запроса.
                logger.LogWarning("Платёжный провайдер ответил {Status} на {Method} {Path}", (int)response.StatusCode, method, path);
                return (null, $"Платёжный провайдер ответил ошибкой {(int)response.StatusCode}.");
            }
            var payment = await response.Content.ReadFromJsonAsync<Payment>(JsonSerializerOptions.Web, ct);
            return payment is null ? (null, "Пустой ответ провайдера.") : (payment, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning("Платёжный провайдер недоступен: {Error}", ex.GetType().Name);
            return (null, "Платёжный провайдер недоступен.");
        }
    }
}
