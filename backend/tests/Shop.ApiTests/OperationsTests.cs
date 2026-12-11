using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Shop.ApiTests;

[Collection("api")]
public class OperationsTests(ApiFactory factory)
{
    [Fact]
    public async Task Live_and_ready_answer_without_signing_in()
    {
        foreach (var path in new[] { "/health", "/health/live", "/health/ready" })
        {
            var response = await factory.Anonymous().GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
        }
        var report = await factory.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(c => c.Tags.Contains("ready"));
        Assert.Equal(new[] { "database", "migrations" }, report.Entries.Keys.Order());
    }

    [Fact]
    public async Task Correlation_id_is_returned_and_unsafe_values_are_replaced()
    {
        async Task<string> SendAsync(string? value)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/api/system/status");
            if (value is not null) request.Headers.TryAddWithoutValidation("X-Correlation-Id", value);
            var response = await factory.Anonymous().SendAsync(request);
            return Assert.Single(response.Headers.GetValues("X-Correlation-Id"));
        }

        Assert.Equal("order-flow-0001", await SendAsync("order-flow-0001"));
        var generated = await SendAsync(null);
        Assert.Matches("^[a-f0-9]{32}$", generated);
        Assert.NotEqual(generated, await SendAsync(null));
        Assert.DoesNotContain("script", await SendAsync("<script>alert(1)</script>"));
    }

    [Fact]
    public async Task Code_sending_and_login_have_their_own_limits()
    {
        await using var limited = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("RateLimits:OtpPerMinute", "2");
            b.UseSetting("RateLimits:AuthPerMinute", "3");
        });
        var client = limited.CreateClient();
        var login = new { login = "nobody@weakstore.test", password = "wrong-password" };

        for (var i = 0; i < 2; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/otp/send", new { phone = "+992900000001" })).StatusCode);
        var rejected = await client.PostAsJsonAsync("/api/auth/otp/send", new { phone = "+992900000002" });
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        Assert.Equal("too_many_requests", (await ApiFactory.JsonOf(rejected)).GetProperty("code").GetString());

        // Исчерпанный лимит SMS не мешает входу, и наоборот.
        for (var i = 0; i < 3; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/login", login)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PostAsJsonAsync("/api/auth/login", login)).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.PostAsync("/api/auth/refresh", null)).StatusCode);
    }
}
