using Shop.Domain.Delivery;

namespace Shop.Domain.Tests;

public class LocationRulesTests
{
    private static readonly DateTime Now = new(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);

    // 0.001° широты — около 111 м.
    [Theory]
    [InlineData(TransportType.Car, 0.009, 60, null)]              // 1 км за минуту — обычная езда
    [InlineData(TransportType.OnFoot, 0.009, 60, "speed_jump")]   // пешком так не бывает
    [InlineData(TransportType.Car, 0.1, 60, "speed_jump")]        // 11 км за минуту
    [InlineData(TransportType.OnFoot, 0.001, 1, null)]            // дрожание GPS
    public void Speed_is_judged_by_transport(TransportType transport, double latShift, int seconds, string? expected) =>
        Assert.Equal(expected, LocationRules.Check(transport, 38.57 + latShift, 68.78, 10, Now, 38.57, 68.78, Now.AddSeconds(-seconds)));

    [Fact]
    public void Poor_accuracy_is_marked_even_without_history()
    {
        Assert.Equal("low_accuracy", LocationRules.Check(TransportType.Car, 38.57, 68.78, 500, Now, null, null, null));
        Assert.Null(LocationRules.Check(TransportType.Car, 38.57, 68.78, null, Now, null, null, null));
    }
}
