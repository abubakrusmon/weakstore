using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Application.Features.Orders;
using Shop.Infrastructure.Services;

namespace Shop.ApiTests;

[Collection("api")]
public class GatewayTests(ApiFactory factory)
{
    private sealed class FakeBank : HttpMessageHandler
    {
        public List<(string Method, string Path, string? Key, string? Auth, string Body)> Requests { get; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Answer { get; set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add((request.Method.Method, request.RequestUri!.AbsolutePath,
                request.Headers.TryGetValues("Idempotency-Key", out var key) ? key.First() : null,
                request.Headers.Authorization?.ToString(),
                request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
            return new HttpResponseMessage(Status) { Content = new StringContent(Answer, Encoding.UTF8, "application/json") };
        }
    }

    private static (GatewayPaymentProvider Provider, FakeBank Bank) Create()
    {
        var bank = new FakeBank();
        var options = new GatewayOptions { BaseUrl = "https://bank.example/v1", ApiKey = "test-key", ReturnUrl = "https://shop.example/orders/{orderId}" };
        return (new GatewayPaymentProvider(new HttpClient(bank), options, NullLogger<GatewayPaymentProvider>.Instance), bank);
    }

    [Fact]
    public async Task Adapter_creates_captures_and_reconciles()
    {
        var (provider, bank) = Create();
        var paymentId = Guid.NewGuid();
        bank.Answer = """{"id":"p-1","status":"pending","confirmation":{"confirmation_url":"https://bank.example/pay/p-1"}}""";
        var created = await provider.CreateAsync(new ProviderPaymentRequest(paymentId, Guid.NewGuid(), 7, 150.5m, "TJS", true), default);
        Assert.True(created.Success);
        Assert.Equal(("p-1", "https://bank.example/pay/p-1"), (created.ProviderPaymentId, created.PaymentUrl));
        var sent = bank.Requests[0];
        Assert.Equal(("POST", "/v1/payments", $"create-{paymentId:N}", "Bearer test-key"), (sent.Method, sent.Path, sent.Key, sent.Auth));
        Assert.Contains("\"value\":\"150.50\"", sent.Body);
        Assert.Contains("\"capture\":false", sent.Body);

        bank.Answer = """{"id":"p-1","status":"succeeded","amount":{"value":"150.50","currency":"TJS"}}""";
        Assert.True((await provider.CaptureAsync("p-1", 150.5m, default)).Success);
        Assert.Equal("/v1/payments/p-1/capture", bank.Requests[^1].Path);
        var status = await provider.GetStatusAsync("p-1", default);
        Assert.Equal((true, ProviderPaymentState.Captured, 150.5m), (status.Success, status.State, status.CapturedAmount));

        bank.Status = HttpStatusCode.BadGateway;
        Assert.False((await provider.VoidAsync("p-1", default)).Success);
        Assert.False((await provider.GetStatusAsync("p-1", default)).Success);
    }

    private Task<HttpResponseMessage> Webhook(string body, string secret, DateTime at)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/payments/webhook/gateway") { Content = new ByteArrayContent(bytes) };
        request.Headers.Add("X-Gateway-Signature", GatewaySignature.Create(secret, at, bytes));
        return factory.Anonymous().SendAsync(request);
    }

    [Fact]
    public async Task Signed_notification_pays_the_order_and_forged_or_old_ones_are_rejected()
    {
        var order = await Scenario.OrderAsync(factory, payment: "Online");
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["event"] = "payment.waiting_for_capture",
            ["object"] = new
            {
                id = "g-1",
                amount = new { value = order.Total.ToString(CultureInfo.InvariantCulture), currency = "TJS" },
                metadata = new { order_id = order.Id }
            }
        });

        await HttpAssert.Fails(Webhook(body, "wrong-secret", DateTime.UtcNow), HttpStatusCode.Unauthorized);
        await HttpAssert.Fails(Webhook(body, ApiFactory.WebhookSecret, DateTime.UtcNow.AddHours(-1)), HttpStatusCode.Unauthorized);
        await HttpAssert.Fails(Webhook(body.Replace("\"TJS\"", "\"USD\""), ApiFactory.WebhookSecret, DateTime.UtcNow), HttpStatusCode.BadRequest, "bad_webhook");

        await HttpAssert.Ok(Webhook(body, ApiFactory.WebhookSecret, DateTime.UtcNow));
        await HttpAssert.Ok(Webhook(body, ApiFactory.WebhookSecret, DateTime.UtcNow));
        var after = await HttpAssert.Ok(order.Customer.GetAsync($"/api/store/orders/{order.Id}"));
        Assert.Equal("Confirmed", after.GetProperty("status").GetString());
    }
}
