using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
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
                var secret = config["Payments:WebhookSecret"];
                if (string.IsNullOrWhiteSpace(secret)) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

                using var buffer = new MemoryStream();
                var chunk = new byte[4096];
                int read;
                while ((read = await request.Body.ReadAsync(chunk, ct)) > 0)
                {
                    if (buffer.Length + read > 64 * 1024) return Results.StatusCode(StatusCodes.Status413PayloadTooLarge);
                    buffer.Write(chunk, 0, read);
                }
                var raw = buffer.ToArray();

                if (!IsTrusted(request, raw, secret)) return Results.Unauthorized();

                WebhookBody? body;
                try { body = JsonSerializer.Deserialize<WebhookBody>(raw, Json); }
                catch (JsonException) { return Http.ToProblem(Errors.Validation("Некорректное тело вебхука.", "bad_webhook")); }
                if (body is null) return Http.ToProblem(Errors.Validation("Некорректное тело вебхука.", "bad_webhook"));

                return await h.Run(new ConfirmPaymentCommand(body.OrderId, body.ProviderPaymentId, body.Event ?? PaymentEvent.Authorized, body.Amount), ct);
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
