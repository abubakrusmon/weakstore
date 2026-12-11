using System.Net;
using System.Text.Json;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;
using Shop.Application.Features.Notifications;
using Shop.Infrastructure.Persistence;

namespace Shop.Infrastructure.Services;

public sealed class VapidOptions
{
    public const string Section = "Push:Vapid";
    /// <summary>mailto: или https: — кому писать службе доставки при проблемах.</summary>
    public string Subject { get; set; } = "";
    public string PublicKey { get; set; } = "";
    public string PrivateKey { get; set; } = "";
    public bool IsConfigured => Subject.Length > 0 && PublicKey.Length > 0 && PrivateKey.Length > 0;
}

/// <summary>Пара ключей VAPID (P-256, base64url) для Push__Vapid__PublicKey и __PrivateKey.</summary>
public static class VapidKeyGenerator
{
    public static (string PublicKey, string PrivateKey) Create()
    {
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return (Base64Url([0x04, .. p.Q.X!, .. p.Q.Y!]), Base64Url(p.D!));
    }

    private static string Base64Url(byte[] bytes) => System.Buffers.Text.Base64Url.EncodeToString(bytes);
}

public sealed class WebPushKeys(VapidOptions options) : IWebPushKeys
{
    public string? PublicKey => options.IsConfigured ? options.PublicKey : null;
}

/// <summary>
/// Web Push по RFC 8030/8291/8292. Подписки, о которых служба доставки отвечает «больше нет», удаляются.
/// Ошибка наружу выходит, только если не получилось доставить ни на одно устройство: тогда очередь повторит попытку.
/// </summary>
public sealed class WebPushSender : IPushSender
{
    private readonly PushServiceClient _client;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<WebPushSender> _logger;

    public WebPushSender(HttpClient http, VapidOptions options, IServiceScopeFactory scopes, ILogger<WebPushSender> logger)
    {
        _client = new PushServiceClient(http)
        {
            DefaultAuthentication = new VapidAuthentication(options.PublicKey, options.PrivateKey) { Subject = options.Subject }
        };
        _scopes = scopes;
        _logger = logger;
    }

    public async Task SendAsync(Guid userId, string title, string body, CancellationToken ct = default)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var subscriptions = await db.PushSubscriptions.Where(s => s.UserId == userId).ToListAsync(ct);
        if (subscriptions.Count == 0) return;

        var payload = JsonSerializer.Serialize(new { title, body });
        var delivered = 0;
        Exception? failure = null;
        foreach (var s in subscriptions)
        {
            var target = new Lib.Net.Http.WebPush.PushSubscription { Endpoint = s.Endpoint };
            target.SetKey(PushEncryptionKeyName.P256DH, s.P256dh);
            target.SetKey(PushEncryptionKeyName.Auth, s.Auth);
            try
            {
                await _client.RequestPushMessageDeliveryAsync(target, new PushMessage(payload) { TimeToLive = 24 * 3600 }, ct);
                delivered++;
            }
            catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
            {
                db.PushSubscriptions.Remove(s);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                failure = ex;
                // Адрес подписки в лог не пишем: по нему можно слать сообщения этому браузеру.
                _logger.LogWarning("Push не доставлен пользователю {UserId}: {Error}", userId, ex.GetType().Name);
            }
        }
        await db.SaveChangesAsync(ct);
        if (delivered == 0 && failure is not null) throw new InvalidOperationException("Служба push-уведомлений недоступна.");
    }
}
