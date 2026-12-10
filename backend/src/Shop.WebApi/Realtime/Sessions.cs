using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Shop.Application.Common;
using StackExchange.Redis;

namespace Shop.WebApi.Realtime;

/// <summary>Открытые соединения этого экземпляра по пользователям.</summary>
public sealed class ConnectionRegistry
{
    private readonly ConcurrentDictionary<string, (Guid UserId, HubCallerContext Context)> _connections = new();

    public void Add(Guid userId, HubCallerContext context) => _connections[context.ConnectionId] = (userId, context);
    public void Remove(string connectionId) => _connections.TryRemove(connectionId, out _);
    public IReadOnlyList<Guid> Users() => [.. _connections.Values.Select(c => c.UserId).Distinct()];

    public void Abort(Guid userId)
    {
        foreach (var (_, c) in _connections)
            if (c.UserId == userId) c.Context.Abort();
    }
}

public sealed class ConnectionTrackingFilter(ConnectionRegistry registry) : IHubFilter
{
    public Task OnConnectedAsync(HubLifetimeContext context, Func<HubLifetimeContext, Task> next)
    {
        if (HubGroups.UserId(context.Context) is { } id) registry.Add(id, context.Context);
        return next(context);
    }

    public Task OnDisconnectedAsync(HubLifetimeContext context, Exception? exception, Func<HubLifetimeContext, Exception?, Task> next)
    {
        registry.Remove(context.Context.ConnectionId);
        return next(context, exception);
    }
}

/// <summary>
/// Сбрасывает кэш прав и разрывает соединения. Клиент переподключается сам и получает уже новые права,
/// а заблокированного пользователя хаб не примет. С Redis команда расходится по всем экземплярам.
/// </summary>
public sealed class SessionRevoker(ConnectionRegistry registry, IServiceProvider services) : ISessionRevoker
{
    public static readonly RedisChannel Channel = RedisChannel.Literal("weakstore:revoke");

    public async Task RevokeAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct)
    {
        Apply(userIds);
        if (services.GetService<IConnectionMultiplexer>() is { } redis)
            await redis.GetSubscriber().PublishAsync(Channel, string.Join(',', userIds));
    }

    public void Apply(IEnumerable<Guid> userIds)
    {
        using var scope = services.CreateScope();
        var permissions = scope.ServiceProvider.GetRequiredService<IPermissionService>();
        foreach (var id in userIds)
        {
            permissions.Invalidate(id);
            registry.Abort(id);
        }
    }
}

/// <summary>Принимает команды от других экземпляров и раз в минуту закрывает соединения, у которых вышли часы или срок доступа.</summary>
public sealed class SessionWatchService(ConnectionRegistry registry, SessionRevoker revoker, IServiceProvider services,
    ILogger<SessionWatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await SubscribeAsync();
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken)) await SweepAsync(stoppingToken);
        }
        catch (OperationCanceledException) { }
    }

    private async Task SubscribeAsync()
    {
        if (services.GetService<IConnectionMultiplexer>() is not { } redis) return;
        try
        {
            await redis.GetSubscriber().SubscribeAsync(SessionRevoker.Channel, (_, message) =>
                revoker.Apply(message.ToString().Split(',').Select(s => Guid.TryParse(s, out var id) ? id : Guid.Empty)));
        }
        catch (RedisException ex) { logger.LogError(ex, "Не удалось подписаться на команды в Redis"); }
    }

    public async Task SweepAsync(CancellationToken ct)
    {
        try
        {
            using var scope = services.CreateScope();
            var permissions = scope.ServiceProvider.GetRequiredService<IPermissionService>();
            var now = DateTime.UtcNow;
            foreach (var id in registry.Users())
            {
                var s = await permissions.GetAsync(id, ct);
                var restricted = s is { IsSuperAdmin: false, Restriction: { } r } && (r.IsExpired(now) || !r.IsHourAllowed(now));
                if (s is null || !s.CanSignIn || restricted) registry.Abort(id);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogError(ex, "Проверка соединений не прошла"); }
    }
}
