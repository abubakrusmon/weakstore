using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Notifications;
using Shop.Domain.Access;
using Shop.Domain.Carts;
using Shop.Domain.Delivery;
using Shop.Domain.Notifications;

namespace Shop.UnitTests;

public class OutboxTests
{
    private sealed class FailingPush : IPushSender
    {
        public Task SendAsync(Guid userId, string title, string body, CancellationToken ct = default) =>
            throw new InvalidOperationException("push недоступен");
    }

    [Fact]
    public async Task Dispatcher_sends_once_and_gives_up_after_repeated_failures()
    {
        using var env = new Env();
        var user = await env.AddUser(UserType.Customer, "a@x.tj", phone: "+992900000001");
        env.Db.Outbox.Add(OutboxMessage.Create(NotificationChannel.Sms, user.Id, null, "k", "t", "по смс"));
        env.Db.Outbox.Add(OutboxMessage.Create(NotificationChannel.Email, user.Id, null, "k", "тема", "письмо"));
        env.Db.Outbox.Add(OutboxMessage.Create(NotificationChannel.Push, user.Id, null, "k", "t", "пуш"));
        await env.Db.SaveChangesAsync();
        var dispatcher = new OutboxDispatcher(env.Db, env.Sms, env.Email, new FailingPush());

        var now = DateTime.UtcNow.AddMinutes(1);
        var first = await dispatcher.DispatchAsync(now, default);
        Assert.Equal((2, 1), (first.Sent, first.Failed));
        for (var i = 1; i <= 6; i++) await dispatcher.DispatchAsync(now.AddDays(i), default);

        Assert.Single(env.Sms.Sent);
        Assert.Single(env.Email.Sent);
        var push = await env.Db.Outbox.SingleAsync(m => m.Channel == NotificationChannel.Push);
        Assert.NotNull(push.FailedAt);
        Assert.Null(push.SentAt);
    }

    [Fact]
    public async Task Abandoned_cart_reminder_needs_consent_and_is_sent_once()
    {
        using var env = new Env();
        var agreed = await env.AddUser(UserType.Customer, "yes@x.tj");
        var silent = await env.AddUser(UserType.Customer, "no@x.tj");
        agreed.SetMarketingConsent(true);
        foreach (var user in new[] { agreed, silent })
        {
            var cart = Cart.ForUser(user.Id);
            cart.AddItem(Guid.NewGuid(), 1);
            env.Db.Carts.Add(cart);
        }
        await env.Db.SaveChangesAsync();
        var jobs = new NotificationJobs(env.Db);

        Assert.Equal(0, await jobs.RemindAbandonedCartsAsync(DateTime.UtcNow.AddHours(1), default));
        Assert.Equal(1, await jobs.RemindAbandonedCartsAsync(DateTime.UtcNow.AddHours(25), default));
        Assert.Equal(0, await jobs.RemindAbandonedCartsAsync(DateTime.UtcNow.AddHours(26), default));
        Assert.All(await env.Db.Outbox.ToListAsync(), m => Assert.Equal(agreed.Id, m.UserId));
    }
}

public class GeoPolygonTests
{
    // Квадрат 0..10 с дыркой 4..6. Порядок в GeoJSON: [долгота, широта].
    private const string Square = """
        {"type":"Polygon","coordinates":[[[0,0],[10,0],[10,10],[0,10],[0,0]],[[4,4],[6,4],[6,6],[4,6],[4,4]]]}
        """;

    [Theory]
    [InlineData(2, 2, true)]
    [InlineData(5, 5, false)]
    [InlineData(11, 5, false)]
    [InlineData(-1, -1, false)]
    [InlineData(9, 1, true)]
    public void Point_in_polygon_respects_holes(double lat, double lng, bool inside)
    {
        Assert.True(GeoPolygon.TryParse(Square, out var polygon));
        Assert.Equal(inside, polygon!.Contains(lat, lng));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{"type":"Point","coordinates":[1,2]}""")]
    [InlineData("""{"type":"Polygon","coordinates":[[[0,0],[1,1]]]}""")]
    public void Invalid_geometry_is_rejected(string json) => Assert.False(GeoPolygon.TryParse(json, out _));
}
