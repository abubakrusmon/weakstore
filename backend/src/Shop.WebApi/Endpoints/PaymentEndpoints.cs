using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Infrastructure.Services;
using Shop.WebApi.Infrastructure;

namespace Shop.WebApi.Endpoints;

public static class PaymentEndpoints
{
    /// <summary>Event: Authorized (холд, по умолчанию), Captured (провайдер списал сразу) или Failed. Amount, если передан, должен совпадать с суммой заказа.</summary>
    public sealed record WebhookBody(Guid OrderId, string? ProviderPaymentId, PaymentEvent? Event, decimal? Amount = null);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    public static void MapPayments(this IEndpointRouteBuilder app, IWebHostEnvironment env)
    {
        // Вебхук платёжной системы. Принимает подпись X-Signature (HMAC-SHA256 тела на секрете, hex) или секрет в X-Webhook-Secret.
        // Для реального провайдера заменить на проверку подписи по его документации.
        app.MapPost("/api/payments/webhook", async (HttpRequest request, IConfiguration config,
                IHandler<ConfirmPaymentCommand, Unit> h, CancellationToken ct) =>
            {
                // С настоящим провайдером упрощённый вебхук закрыт.
                if (string.Equals(config["Payments:Provider"], "gateway", StringComparison.OrdinalIgnoreCase)) return Results.NotFound();
                var secret = config["Payments:WebhookSecret"];
                if (string.IsNullOrWhiteSpace(secret)) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

                if (await ReadBodyAsync(request, ct) is not { } raw) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);

                if (!IsTrusted(request, raw, secret)) return Results.Unauthorized();
                // С настоящим провайдером (http) секрета в заголовке мало: нужна подпись тела.
                var signedOnly = string.Equals(config["Payments:Provider"], "http", StringComparison.OrdinalIgnoreCase);
                if (signedOnly && !request.Headers.ContainsKey("X-Signature")) return Results.Unauthorized();

                WebhookBody? body;
                try { body = JsonSerializer.Deserialize<WebhookBody>(raw, Json); }
                catch (JsonException) { return Http.ToProblem(Errors.Validation("Некорректное тело вебхука.", "bad_webhook")); }
                if (body is null) return Http.ToProblem(Errors.Validation("Некорректное тело вебхука.", "bad_webhook"));
                if (signedOnly && body.Amount is null && body.Event != PaymentEvent.Failed)
                    return Http.ToProblem(Errors.Validation("В вебхуке нет суммы.", "bad_webhook"));

                return await h.Run(new ConfirmPaymentCommand(body.OrderId, body.ProviderPaymentId, body.Event ?? PaymentEvent.Authorized, body.Amount), ct);
            })
            .AllowAnonymous().WithTags("Payments");

        // Вебхук провайдера «gateway»: подписанное уведомление о смене состояния платежа.
        app.MapPost("/api/payments/webhook/gateway", async (HttpRequest request, GatewayOptions gateway,
                IHandler<ConfirmPaymentCommand, Unit> h, CancellationToken ct) =>
            {
                if (gateway.WebhookSecret.Length == 0) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
                if (await ReadBodyAsync(request, ct) is not { } raw) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                if (!GatewaySignature.Verify(gateway.WebhookSecret, request.Headers["X-Gateway-Signature"], raw, DateTime.UtcNow))
                    return Results.Unauthorized();

                GatewayNotification? body;
                try { body = JsonSerializer.Deserialize<GatewayNotification>(raw, Json); }
                catch (JsonException) { body = null; }
                if (body?.Object?.Metadata?.Order_Id is not { } orderId)
                    return Http.ToProblem(Errors.Validation("Некорректное тело вебхука.", "bad_webhook"));

                PaymentEvent? kind = body.Event switch
                {
                    "payment.waiting_for_capture" => PaymentEvent.Authorized,
                    "payment.succeeded" => PaymentEvent.Captured,
                    "payment.canceled" => PaymentEvent.Failed,
                    _ => null
                };
                // Прочие события принимаем и пропускаем, иначе провайдер будет слать их повторно.
                if (kind is null) return Results.Ok();

                decimal? amount = null;
                if (body.Object.Amount is { } money)
                {
                    if (money.Currency != Money.Currency || !decimal.TryParse(money.Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
                        return Http.ToProblem(Errors.Validation("Некорректная сумма в вебхуке.", "bad_webhook"));
                    amount = value;
                }
                else if (kind != PaymentEvent.Failed) return Http.ToProblem(Errors.Validation("В вебхуке нет суммы.", "bad_webhook"));

                return await h.Run(new ConfirmPaymentCommand(orderId, body.Object.Id, kind.Value, amount), ct);
            })
            .AllowAnonymous().WithTags("Payments");

        // Только для разработки: тестовая «платёжная страница» без настоящей платёжной системы.
        if (env.IsDevelopment())
        {
            var dev = app.MapGroup("/api/dev/payments").AllowAnonymous().WithTags("Dev");
            dev.MapGet("/{orderId:guid}/succeed", (Guid orderId, IHandler<ConfirmPaymentCommand, Unit> h, CancellationToken ct) =>
                h.Run(new ConfirmPaymentCommand(orderId, "dev-" + Guid.NewGuid().ToString("N")), ct));
            dev.MapGet("/{orderId:guid}/fail", (Guid orderId, IHandler<ConfirmPaymentCommand, Unit> h, CancellationToken ct) =>
                h.Run(new ConfirmPaymentCommand(orderId, null, PaymentEvent.Failed), ct));
        }
    }

    private sealed record GatewayMoney(string? Value, string? Currency);
    private sealed record GatewayMetadata(Guid? Order_Id);
    private sealed record GatewayPayment(string? Id, GatewayMoney? Amount, GatewayMetadata? Metadata);
    private sealed record GatewayNotification(string? Event, GatewayPayment? Object);

    /// <summary>Тело вебхука целиком, но не больше 64 КБ.</summary>
    private static async Task<byte[]?> ReadBodyAsync(HttpRequest request, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[4096];
        int read;
        while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > 64 * 1024) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static bool IsTrusted(HttpRequest request, byte[] body, string secret)
    {
        var key = Encoding.UTF8.GetBytes(secret);
        var signature = request.Headers["X-Signature"].ToString();
        if (signature.Length > 0)
        {
            if (signature.StartsWith("sha256=", StringComparison.OrdinalIgnoreCase)) signature = signature[7..];
            var expected = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(HMACSHA256.HashData(key, body)));
            return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(signature.ToLowerInvariant()));
        }
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(request.Headers["X-Webhook-Secret"].ToString()), key);
    }
}
