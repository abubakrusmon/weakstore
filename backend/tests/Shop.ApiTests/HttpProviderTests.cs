using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Application.Features.Orders;
using Shop.Infrastructure.Services;

namespace Shop.ApiTests;

public class HttpProviderTests
{
    private sealed class Stub(string response = "{}", HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string Body, string? Auth, string? Idempotency)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Requests.Add((r.Method, r.RequestUri!.AbsoluteUri, r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct),
                r.Headers.TryGetValues("Authorization", out var a) ? a.First() : null,
                r.Headers.TryGetValues("Idempotency-Key", out var k) ? k.First() : null));
            return new HttpResponseMessage(status) { Content = new StringContent(response) };
        }
    }

    [Theory]
    [InlineData("https://sms.example/send", true)]
    [InlineData("http://localhost:9000/send", true)]
    [InlineData("http://sms.example/send", false)]
    [InlineData("", false)]
    public void Only_https_is_allowed(string url, bool allowed) => Assert.Equal(allowed, HttpTemplate.IsAllowedUrl(url));

    [Fact]
    public async Task Sms_template_escapes_text_so_it_cannot_change_the_request()
    {
        var stub = new Stub("""{"result":{"status":"ok"}}""");
        var options = new HttpSmsOptions
        {
            Url = "https://sms.example/send", ApiKey = "k-1", Sender = "Shop", SuccessPath = "result.status", SuccessValue = "ok",
            Body = """{"to":"{phoneDigits}","from":"{sender}","text":"{text}"}"""
        };
        const string text = "Код \"1234\"\n\",\"to\":\"992000000000";
        await new HttpSmsSender(new HttpClient(stub), options).SendAsync("+992901112233", text);

        var request = Assert.Single(stub.Requests);
        Assert.Equal("Bearer k-1", request.Auth);
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal("992901112233", body.RootElement.GetProperty("to").GetString());
        Assert.Equal(text, body.RootElement.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Sms_by_get_request_and_refusal_with_200()
    {
        var stub = new Stub("""{"status":"error"}""");
        var options = new HttpSmsOptions
        {
            Url = "https://sms.example/send?key={key}&to={phone}&msg={text}", Method = "GET", ApiKey = "k&2", AuthHeader = "",
            SuccessPath = "status", SuccessValue = "ok"
        };
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new HttpSmsSender(new HttpClient(stub), options).SendAsync("+992901112233", "a b&c"));
        Assert.DoesNotContain("992901112233", error.Message);
        var request = Assert.Single(stub.Requests);
        Assert.Equal("https://sms.example/send?key=k%262&to=%2B992901112233&msg=a%20b%26c", request.Url);
        Assert.Null(request.Auth);
    }

    [Fact]
    public async Task Telephony_returns_proxy_number_and_never_the_real_one()
    {
        var options = new HttpPhoneOptions { Url = "https://tel.example/sessions", Body = """{"a":"{from}","b":"{to}"}""", NumberPath = "data.number", ExtensionPath = "data.ext" };
        var ok = new HttpPhoneMasking(new HttpClient(new Stub("""{"data":{"number":"+992440000000","ext":12}}""")), options, NullLogger<HttpPhoneMasking>.Instance);
        var call = await ok.CreateSessionAsync(Guid.NewGuid(), "+992901111111", "+992902222222", default);
        Assert.Equal(("+992440000000", "12"), (call.Number, call.Extension));

        var leak = new HttpPhoneMasking(new HttpClient(new Stub("""{"data":{"number":"+992902222222"}}""")), options, NullLogger<HttpPhoneMasking>.Instance);
        await Assert.ThrowsAsync<InvalidOperationException>(() => leak.CreateSessionAsync(Guid.NewGuid(), "+992901111111", "+992902222222", default));
    }

    private static HttpPaymentOptions Payments() => new()
    {
        ApiKey = "pay-key", ReturnUrl = "https://shop.example/order/{orderId}", IdPath = "payment.id", RedirectPath = "payment.url",
        Create = new() { Url = "https://bank.example/pay", Body = """{"sum":{amountMinor},"order":"{orderNumber}","back":"{returnUrl}","hold":{hold}}""" },
        Capture = new() { Url = "https://bank.example/pay/{providerPaymentId}/capture", Body = """{"sum":"{amount}"}""" },
        Void = new() { Url = "https://bank.example/pay/{providerPaymentId}/cancel" },
        Refund = new() { Url = "https://bank.example/refunds", Body = """{"id":"{providerPaymentId}","sum":"{amount}","why":"{reason}"}""" },
        Status = new() { Url = "https://bank.example/pay/{providerPaymentId}", Method = "GET" }
    };

    private static HttpPaymentProvider Provider(Stub stub, HttpPaymentOptions o) => new(new HttpClient(stub), o, NullLogger<HttpPaymentProvider>.Instance);

    [Fact]
    public async Task Payment_operations_follow_the_templates()
    {
        var orderId = Guid.NewGuid();
        var paymentId = Guid.NewGuid();
        var stub = new Stub("""{"payment":{"id":"b-7","url":"https://bank.example/form"},"status":"captured","amount":"99.50"}""");
        var options = Payments();
        options.IdPath = "payment.id";
        var provider = Provider(stub, options);

        var created = await provider.CreateAsync(new ProviderPaymentRequest(paymentId, orderId, 105, 99.5m, "TJS", true), default);
        Assert.Equal((true, "b-7", "https://bank.example/form"), (created.Success, created.ProviderPaymentId, created.PaymentUrl));
        Assert.Equal($$"""{"sum":9950,"order":"105","back":"https://shop.example/order/{{orderId}}","hold":true}""", stub.Requests[0].Body);
        Assert.Equal($"create-{paymentId:N}", stub.Requests[0].Idempotency);

        Assert.True((await provider.CaptureAsync("b-7", 99.5m, default)).Success);
        Assert.Equal("https://bank.example/pay/b-7/capture", stub.Requests[1].Url);
        Assert.Equal("""{"sum":"99.50"}""", stub.Requests[1].Body);

        var status = await provider.GetStatusAsync("b-7", default);
        Assert.Equal((ProviderPaymentState.Captured, 99.5m), (status.State, status.CapturedAmount));
    }

    [Fact]
    public async Task Payment_refusal_and_outage_are_errors()
    {
        Assert.False((await Provider(new Stub("""{"status":"declined"}"""), Payments()).CaptureAsync("b-7", 1, default)).Success);
        Assert.False((await Provider(new Stub("oops", HttpStatusCode.BadGateway), Payments()).VoidAsync("b-7", default)).Success);
        Assert.False((await Provider(new Stub("not json"), Payments()).RefundAsync("b-7", 1, "x", default)).Success);
        Assert.False(new HttpPaymentOptions().IsConfigured);
        Assert.True(Payments().IsConfigured);
    }
}
