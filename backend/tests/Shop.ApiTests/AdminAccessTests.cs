using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Domain.Access;

namespace Shop.ApiTests;

/// <summary>Каждый эндпоинт панели админа и супер-админа без права отвечает 403 — включая добавленные позже.</summary>
[Collection("api")]
public class AdminAccessTests(ApiFactory factory)
{
    /// <summary>Эндпоинты, доступные любому сотруднику панели: свои же данные.</summary>
    private static readonly string[] AnyAdmin = ["GET /api/admin/approval-requests/my"];

    private List<(string Method, string Pattern, string Url)> Endpoints()
    {
        _ = factory.Anonymous();
        return factory.Services.GetServices<EndpointDataSource>().SelectMany(s => s.Endpoints).OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [])
                .Select(m => (Method: m, Pattern: "/" + e.RoutePattern.RawText!.TrimStart('/'))))
            .Where(e => e.Pattern.StartsWith("/api/admin") || e.Pattern.StartsWith("/api/superadmin"))
            .Select(e => (e.Method, e.Pattern, Url: Regex.Replace(e.Pattern, @"\{[^}]*\}",
                m => m.Value.Contains("guid") ? Guid.NewGuid().ToString() : "x")))
            .ToList();
    }

    private async Task<List<string>> NotForbiddenAsync(UserType type)
    {
        var (_, token) = await factory.NewUserAsync(type);
        var client = factory.As(token);
        var open = new List<string>();
        foreach (var (method, pattern, url) in Endpoints())
        {
            if (type == UserType.Admin && AnyAdmin.Contains($"{method} {pattern}")) continue;
            var request = new HttpRequestMessage(new HttpMethod(method), url);
            // Загрузка фото принимает только multipart: на другой тип маршрутизация отвечает 415 ещё до проверки прав.
            if ((pattern.EndsWith("/images") || pattern.EndsWith("/import")) && method == "POST") request.Content = new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "a.png" } };
            else if (method is "POST" or "PUT") request.Content = JsonContent.Create(new { });
            var response = await client.SendAsync(request);
            if (response.StatusCode != HttpStatusCode.Forbidden) open.Add($"{method} {pattern} → {(int)response.StatusCode}");
        }
        return open;
    }

    [Fact]
    public void New_endpoints_are_registered()
    {
        var all = Endpoints().Select(e => $"{e.Method} {e.Pattern}").ToList();
        foreach (var expected in new[]
        {
            "GET /api/admin/dashboard", "POST /api/admin/orders/{id:guid}/reassign", "GET /api/admin/couriers/live",
            "PUT /api/admin/couriers/{id:guid}", "GET /api/admin/couriers/{id:guid}/stats", "GET /api/admin/couriers/tariffs",
            "PUT /api/admin/couriers/tariffs", "POST /api/admin/couriers/{id:guid}/cash-handover", "PUT /api/admin/zones/{id:guid}",
            "DELETE /api/admin/zones/{id:guid}", "GET /api/admin/slots", "POST /api/admin/slots", "PUT /api/admin/slots/{id:guid}",
            "DELETE /api/admin/slots/{id:guid}", "POST /api/admin/products/{id:guid}/images", "DELETE /api/admin/products/{id:guid}/images",
            "GET /api/admin/customers", "GET /api/admin/customers/{id:guid}", "POST /api/admin/customers/{id:guid}/block",
            "GET /api/admin/reviews", "POST /api/admin/reviews/{id:guid}/moderate", "GET /api/superadmin/settings", "PUT /api/superadmin/settings",
        })
            Assert.Contains(expected, all);
    }

    [Fact]
    public async Task Admin_without_permissions_gets_403_everywhere() => Assert.Empty(await NotForbiddenAsync(UserType.Admin));

    [Fact]
    public async Task Customer_and_courier_get_403_everywhere()
    {
        Assert.Empty(await NotForbiddenAsync(UserType.Customer));
        Assert.Empty(await NotForbiddenAsync(UserType.Courier));
    }
}
