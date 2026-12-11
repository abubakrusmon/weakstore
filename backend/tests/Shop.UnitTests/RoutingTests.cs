using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Application.Common;
using Shop.Domain.Delivery;
using Shop.Infrastructure.Services;

namespace Shop.UnitTests;

public class RoutingTests
{
    private static readonly RoutePoint[] Points = [new(38.56, 68.77), new(38.57, 68.78), new(38.58, 68.79)];

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(answer(request));
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static OsrmRouteProvider Provider(Stub stub, RoutingCircuit? circuit = null) => new(
        new HttpClient(stub), new RoutingOptions { Provider = "osrm", BaseUrl = "https://routes.example/", ApiKey = "k+1" },
        new MemoryCache(new MemoryCacheOptions()), circuit ?? new RoutingCircuit(), NullLogger<OsrmRouteProvider>.Instance);

    [Fact]
    public async Task Straight_line_gives_one_leg_between_neighbours()
    {
        var route = await new StraightLineRouteProvider().GetLegsAsync(Points, TransportType.Car, default);
        Assert.Equal(RouteLegs.Straight, route.Source);
        Assert.Equal(2, route.Legs.Count);
        Assert.InRange(route.Legs[0].DistanceMeters, 1300, 1500);
        Assert.Null(route.Legs[0].DurationSeconds);
    }

    [Fact]
    public async Task Road_distances_come_from_the_provider_and_are_cached()
    {
        var stub = new Stub(_ => Json("""{"code":"Ok","routes":[{"legs":[{"distance":1800,"duration":240},{"distance":2100.5,"duration":300}]}]}"""));
        var provider = Provider(stub);

        var route = await provider.GetLegsAsync(Points, TransportType.Bicycle, default);
        await provider.GetLegsAsync(Points, TransportType.Bicycle, default);

        Assert.Equal(RouteLegs.Road, route.Source);
        Assert.Equal([1800, 2100.5], route.Legs.Select(l => l.DistanceMeters));
        var url = Assert.Single(stub.Requests).AbsoluteUri;
        Assert.StartsWith("https://routes.example/route/v1/cycling/68.77,38.56;68.78,38.57;68.79,38.58?overview=false", url);
        Assert.EndsWith("access_token=k%2B1", url);
    }

    [Theory]
    [InlineData("""{"code":"NoRoute","routes":[]}""")]
    [InlineData("""{"routes":[{"legs":[{"distance":1,"duration":1}]}]}""")]
    [InlineData("""{"routes":[{"legs":[{"distance":-5,"duration":1},{"distance":1,"duration":1}]}]}""")]
    [InlineData("not json")]
    public async Task Bad_answer_falls_back_to_straight_line(string body)
    {
        var route = await Provider(new Stub(_ => Json(body))).GetLegsAsync(Points, TransportType.Car, default);
        Assert.Equal(RouteLegs.Straight, route.Source);
        Assert.Equal(2, route.Legs.Count);
    }

    [Fact]
    public async Task After_a_failure_the_provider_is_not_called_for_a_while()
    {
        var stub = new Stub(_ => throw new HttpRequestException("нет сети"));
        var provider = Provider(stub);

        Assert.Equal(RouteLegs.Straight, (await provider.GetLegsAsync(Points, TransportType.Car, default)).Source);
        Assert.Equal(RouteLegs.Straight, (await provider.GetLegsAsync(Points, TransportType.Car, default)).Source);
        Assert.Single(stub.Requests);
    }
}
