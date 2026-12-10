using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using NBomber.Contracts;
using NBomber.CSharp;

// Нагрузка на каталог, корзину и оформление. Только для тестового стенда: создаёт покупателей и заказы.
// Параметры (переменные окружения):
//   LOAD_URL        адрес API, по умолчанию http://localhost:5099
//   LOAD_ADMIN      email супер-админа стенда        LOAD_PASSWORD  его пароль
//   LOAD_SECONDS    длительность, по умолчанию 60    LOAD_SCALE     множитель интенсивности, по умолчанию 1
//   LOAD_REPORTS    куда сложить отчёты
// API должен быть запущен с большим RateLimits__AuthPerMinute, иначе не получится создать покупателей.

string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

var url = new Uri(Env("LOAD_URL", "http://localhost:5099"));
if (!url.IsLoopback && Env("LOAD_ALLOW_REMOTE", "") != "yes")
    throw new InvalidOperationException("Нагрузка по умолчанию разрешена только на localhost. Для своего стенда задайте LOAD_ALLOW_REMOTE=yes.");
var seconds = int.Parse(Env("LOAD_SECONDS", "60"));
var scale = double.Parse(Env("LOAD_SCALE", "1"), System.Globalization.CultureInfo.InvariantCulture);

using var handler = new SocketsHttpHandler { MaxConnectionsPerServer = 500 };
HttpClient Client(string? token = null)
{
    var client = new HttpClient(handler, disposeHandler: false) { BaseAddress = url, Timeout = TimeSpan.FromSeconds(30) };
    if (token is not null) client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    return client;
}

async Task<JsonElement> Json(Task<HttpResponseMessage> call)
{
    using var response = await call;
    var text = await response.Content.ReadAsStringAsync();
    if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"{response.RequestMessage!.RequestUri}: {(int)response.StatusCode} {text}");
    return JsonDocument.Parse(text).RootElement.Clone();
}

// ---------- Подготовка ----------
var login = await Json(Client().PostAsJsonAsync("/api/auth/login",
    new { login = Env("LOAD_ADMIN", "root@weakstore.test"), password = Env("LOAD_PASSWORD", "") }));
var admin = Client(login.GetProperty("accessToken").GetString());

var list = await Json(admin.GetAsync("/api/store/products?pageSize=50"));
var slugs = list.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("slug").GetString()!).ToList();
var variants = new List<Guid>();
foreach (var slug in slugs)
{
    var product = await Json(admin.GetAsync($"/api/store/products/{slug}"));
    variants.AddRange(product.GetProperty("variants").EnumerateArray().Select(v => v.GetProperty("id").GetGuid()));
}
var warehouse = (await Json(admin.GetAsync("/api/admin/warehouses")))[0].GetProperty("id").GetGuid();
foreach (var variant in variants)
    await Json(admin.PostAsJsonAsync("/api/admin/stock/adjust", new { variantId = variant, warehouseId = warehouse, delta = 100_000, reason = "нагрузочный тест" }));

var run = Random.Shared.Next(1000, 9999);
var registered = 0;
async Task<ConcurrentQueue<HttpClient>> CustomersAsync(int count)
{
    var pool = new ConcurrentQueue<HttpClient>();
    await Parallel.ForAsync(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (_, ct) =>
    {
        var n = Interlocked.Increment(ref registered);
        var body = await Json(Client().PostAsJsonAsync("/api/auth/register",
            new { name = "Нагрузка", email = $"load{run}-{n}@weakstore.test", phone = $"+99293{run % 100:00}{n:00000}", password = "Load-Pass-123456" }, ct));
        pool.Enqueue(Client(body.GetProperty("accessToken").GetString()));
    });
    return pool;
}
var browsers = (await CustomersAsync(100)).ToList();
var shoppers = await CustomersAsync(200);
var buyers = await CustomersAsync(200);
Console.WriteLine($"Товаров: {slugs.Count}, вариантов: {variants.Count}, покупателей: {registered}");

// ---------- Сценарии ----------
T Pick<T>(IReadOnlyList<T> items) => items[Random.Shared.Next(items.Count)];

async Task<IResponse> Send(Task<HttpResponseMessage> call)
{
    using var response = await call;
    var body = await response.Content.ReadAsByteArrayAsync();
    var status = ((int)response.StatusCode).ToString();
    if (response.IsSuccessStatusCode) return Response.Ok(statusCode: status, sizeBytes: body.Length);
    // Рядом со статусом — код ошибки из ответа, чтобы в сводке было видно причину.
    try { status += " " + JsonDocument.Parse(body).RootElement.GetProperty("code").GetString(); }
    catch (Exception ex) when (ex is JsonException or KeyNotFoundException) { }
    return Response.Fail(statusCode: status, sizeBytes: body.Length);
}

// Один покупатель не оформляет два заказа одновременно: клиент берётся из очереди и возвращается после запроса.
async Task<IResponse> As(ConcurrentQueue<HttpClient> pool, Func<HttpClient, Task<IResponse>> action)
{
    if (!pool.TryDequeue(out var client)) return Response.Fail(statusCode: "no_free_user");
    try { return await action(client); }
    finally { pool.Enqueue(client); }
}

ScenarioProps Rate(string name, int perSecond, Func<Task<IResponse>> action) =>
    Scenario.Create(name, _ => action())
        .WithWarmUpDuration(TimeSpan.FromSeconds(5))
        .WithLoadSimulations(Simulation.Inject(rate: Math.Max(1, (int)(perSecond * scale)), interval: TimeSpan.FromSeconds(1),
            during: TimeSpan.FromSeconds(seconds)));

var scenarios = new[]
{
    Rate("catalog_list", 100, () => Send(Pick(browsers).GetAsync("/api/store/products?pageSize=24"))),
    Rate("catalog_product", 100, () => Send(Pick(browsers).GetAsync($"/api/store/products/{Pick(slugs)}"))),
    Rate("catalog_search", 30, () => Send(Pick(browsers).GetAsync("/api/store/products?search=weak"))),
    Rate("cart_add_and_read", 30, () => As(shoppers, async c =>
    {
        var variant = Pick(variants);
        var added = await Send(c.PostAsJsonAsync("/api/store/cart/items", new { variantId = variant, quantity = 1 }));
        if (added.IsError) return added;
        var read = await Send(c.GetAsync("/api/store/cart/"));
        await Send(c.DeleteAsync($"/api/store/cart/items/{variant}"));
        return read;
    })),
    Rate("checkout", 10, () => As(buyers, async c =>
    {
        var added = await Send(c.PostAsJsonAsync("/api/store/cart/items", new { variantId = Pick(variants), quantity = 1 }));
        if (added.IsError) return added;
        return await Send(c.PostAsJsonAsync("/api/store/orders", new
        {
            deliveryType = "Courier", paymentMethod = "CashOnDelivery", contactName = "Нагрузка", contactPhone = "+992900123456",
            addressText = "Душанбе, Рудаки 1", lat = 38.57, lng = 68.78
        }));
    }))
};

var stats = NBomberRunner.RegisterScenarios(scenarios).WithReportFolder(Env("LOAD_REPORTS", "load-reports")).Run();

Console.WriteLine();
Console.WriteLine("сценарий              успех  ошибки   rps    p50 мс   p95 мс   p99 мс  коды ошибок");
foreach (var s in stats.ScenarioStats)
{
    var codes = string.Join(", ", s.Fail.StatusCodes.Select(c => $"{c.StatusCode}×{c.Count}"));
    Console.WriteLine($"{s.ScenarioName,-20} {s.Ok.Request.Count,6} {s.Fail.Request.Count,7} {s.Ok.Request.RPS,5:0} "
                      + $"{s.Ok.Latency.Percent50,9:0.0} {s.Ok.Latency.Percent95,8:0.0} {s.Ok.Latency.Percent99,8:0.0}  {codes}");
}
