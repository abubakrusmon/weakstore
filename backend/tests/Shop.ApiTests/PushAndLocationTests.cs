using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shop.Domain.Access;
using Shop.Domain.Notifications;
using Shop.Infrastructure.Services;

namespace Shop.ApiTests;

[Collection("api")]
public class PushAndLocationTests(ApiFactory factory)
{
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static (string Public, string Private) EcKeys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var p = key.ExportParameters(true);
        return (Base64Url([0x04, .. p.Q.X!, .. p.Q.Y!]), Base64Url(p.D!));
    }

    private static object Subscription(string endpoint) =>
        new { endpoint, keys = new { p256dh = EcKeys().Public, auth = Base64Url(RandomNumberGenerator.GetBytes(16)) } };

    private Task<int> CountAsync(Guid userId) => factory.WithDbAsync(db => db.PushSubscriptions.CountAsync(s => s.UserId == userId));

    [Fact]
    public async Task Browser_subscribes_and_unsubscribes_only_its_own()
    {
        var (id, token) = await factory.NewUserAsync(UserType.Customer);
        var client = factory.As(token);
        var other = factory.As((await factory.NewUserAsync(UserType.Customer)).Token);
        var endpoint = $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}";

        await HttpAssert.Ok(client.GetAsync("/api/me/push-subscriptions/key"));
        await HttpAssert.Ok(client.PostAsJsonAsync("/api/me/push-subscriptions", Subscription(endpoint)));
        await HttpAssert.Ok(client.PostAsJsonAsync("/api/me/push-subscriptions", Subscription(endpoint)));
        Assert.Equal(1, await CountAsync(id));

        HttpRequestMessage Delete() => new(HttpMethod.Delete, "/api/me/push-subscriptions") { Content = JsonContent.Create(new { endpoint }) };
        await HttpAssert.Ok(other.SendAsync(Delete()));
        Assert.Equal(1, await CountAsync(id));
        await HttpAssert.Ok(client.SendAsync(Delete()));
        Assert.Equal(0, await CountAsync(id));

        // Сервер сам ходит по адресу подписки, поэтому принимаются только известные службы доставки.
        foreach (var bad in new[] { "http://fcm.googleapis.com/x", "https://localhost/x", "https://evil.example/x", "https://fcm.googleapis.com.evil.example/x" })
            await HttpAssert.Fails(client.PostAsJsonAsync("/api/me/push-subscriptions", Subscription(bad)), HttpStatusCode.BadRequest, "bad_subscription");
        await HttpAssert.Fails(factory.Anonymous().PostAsJsonAsync("/api/me/push-subscriptions", Subscription(endpoint)), HttpStatusCode.Unauthorized);
    }

    private sealed class FakePushService : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(new HttpResponseMessage(request.RequestUri!.AbsolutePath.EndsWith("gone") ? HttpStatusCode.Gone : HttpStatusCode.Created));
        }
    }

    [Fact]
    public async Task Web_push_sends_encrypted_message_and_forgets_dead_subscriptions()
    {
        var (id, _) = await factory.NewUserAsync(UserType.Customer);
        var live = $"https://updates.push.services.mozilla.com/{Guid.NewGuid():N}";
        var dead = $"https://updates.push.services.mozilla.com/{Guid.NewGuid():N}/gone";
        await factory.WithDbAsync(async db =>
        {
            foreach (var endpoint in new[] { live, dead })
                db.PushSubscriptions.Add(PushSubscription.Create(id, endpoint, EcKeys().Public, Base64Url(RandomNumberGenerator.GetBytes(16)), null));
            return await db.SaveChangesAsync();
        });
        var (publicKey, privateKey) = EcKeys();
        var service = new FakePushService();
        var sender = new WebPushSender(new HttpClient(service),
            new VapidOptions { Subject = "mailto:ops@weakstore.test", PublicKey = publicKey, PrivateKey = privateKey },
            factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WebPushSender>.Instance);

        await sender.SendAsync(id, "Заказ в пути", "Курьер выехал");

        Assert.Equal(2, service.Requests.Count);
        Assert.All(service.Requests, r =>
        {
            Assert.NotNull(r.Headers.Authorization);
            Assert.Equal("aes128gcm", Assert.Single(r.Content!.Headers.ContentEncoding));
        });
        Assert.Equal(live, await factory.WithDbAsync(db => db.PushSubscriptions.Where(s => s.UserId == id).Select(s => s.Endpoint).SingleAsync()));
    }

    private sealed class CapturingPushService : HttpMessageHandler
    {
        public byte[] Body { get; private set; } = [];
        public string Authorization { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsByteArrayAsync(ct);
            Authorization = request.Headers.Authorization!.ToString();
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    /// <summary>Расшифровка по RFC 8291/8188 — то же, что делает браузер своей половиной ключей подписки.</summary>
    private static string Decrypt(byte[] body, ECDiffieHellman browser, byte[] browserPublic, byte[] auth)
    {
        var salt = body[..16];
        var keyLength = body[20];
        var serverPublic = body[21..(21 + keyLength)];
        var cipher = body[(21 + keyLength)..];
        using var server = ECDiffieHellman.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint { X = serverPublic[1..33], Y = serverPublic[33..] }
        });
        var secret = browser.DeriveRawSecretAgreement(server.PublicKey);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, auth,
            [.. "WebPush: info\0"u8, .. browserPublic, .. serverPublic]);
        var key = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());
        var plain = new byte[cipher.Length - 16];
        using var aes = new AesGcm(key, 16);
        aes.Decrypt(nonce, cipher[..^16], cipher[^16..], plain);
        // Хвост записи: разделитель 0x02 и необязательные нули.
        return System.Text.Encoding.UTF8.GetString(plain, 0, Array.LastIndexOf(plain, (byte)2));
    }

    [Fact]
    public async Task Test_subscription_can_decrypt_what_was_sent_with_generated_vapid_keys()
    {
        var (id, _) = await factory.NewUserAsync(UserType.Customer);
        using var browser = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var q = browser.ExportParameters(false).Q;
        byte[] browserPublic = [0x04, .. q.X!, .. q.Y!];
        var auth = RandomNumberGenerator.GetBytes(16);
        await factory.WithDbAsync(async db =>
        {
            db.PushSubscriptions.Add(PushSubscription.Create(id, $"https://fcm.googleapis.com/fcm/send/{Guid.NewGuid():N}",
                Base64Url(browserPublic), Base64Url(auth), null));
            return await db.SaveChangesAsync();
        });
        var (publicKey, privateKey) = VapidKeyGenerator.Create();
        var service = new CapturingPushService();
        var sender = new WebPushSender(new HttpClient(service),
            new VapidOptions { Subject = "mailto:ops@weakstore.test", PublicKey = publicKey, PrivateKey = privateKey },
            factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<WebPushSender>.Instance);

        await sender.SendAsync(id, "Заголовок", "Текст уведомления");

        Assert.Contains(publicKey, service.Authorization);
        var message = System.Text.Json.JsonDocument.Parse(Decrypt(service.Body, browser, browserPublic, auth)).RootElement;
        Assert.Equal("Заголовок", message.GetProperty("title").GetString());
        Assert.Equal("Текст уведомления", message.GetProperty("body").GetString());
    }

    [Fact]
    public async Task Public_key_is_open_and_null_without_configuration()
    {
        var response = await HttpAssert.Ok(factory.Anonymous().GetAsync("/api/push/public-key"));
        Assert.Equal(System.Text.Json.JsonValueKind.Null, response.GetProperty("publicKey").ValueKind);
    }

    [Fact]
    public async Task Impossible_jumps_are_kept_and_marked()
    {
        var (courierId, courier) = await Scenario.CourierAsync(factory);
        var admin = factory.As(await factory.AdminTokenAsync());
        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/location", new { lat = 38.57, lng = 68.78, accuracy = 10 }));
        await HttpAssert.Ok(courier.PostAsJsonAsync("/api/courier/location", new { lat = 39.57, lng = 68.78, accuracy = 10 }));

        var points = (await HttpAssert.Ok(admin.GetAsync($"/api/admin/couriers/{courierId}/locations"))).EnumerateArray().ToList();
        Assert.Equal(2, points.Count);
        Assert.Equal("speed_jump", points[0].GetProperty("reason").GetString());
        Assert.False(points[1].GetProperty("suspicious").GetBoolean());
        var suspicious = await HttpAssert.Ok(admin.GetAsync($"/api/admin/couriers/{courierId}/locations?onlySuspicious=true"));
        Assert.Equal(1, suspicious.GetArrayLength());

        var row = (await HttpAssert.Ok(admin.GetAsync("/api/admin/couriers"))).EnumerateArray().First(c => c.GetProperty("id").GetGuid() == courierId);
        Assert.True(row.GetProperty("locationSuspicious").GetBoolean());
        Assert.Equal(39.57, row.GetProperty("lat").GetDouble(), 3);

        var (_, stranger) = await factory.NewUserAsync(UserType.Admin, Permissions.Orders.View);
        await HttpAssert.Fails(factory.As(stranger).GetAsync($"/api/admin/couriers/{courierId}/locations"), HttpStatusCode.Forbidden);
    }
}
