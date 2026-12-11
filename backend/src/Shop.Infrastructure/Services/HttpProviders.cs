using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Shop.Application.Common;

namespace Shop.Infrastructure.Services;

// ================= Универсальный HTTP-провайдер: адрес, ключ и шаблон тела берутся из настроек =================

/// <summary>Один вызов провайдера. В Url и Body можно писать подстановки вида {phone}.</summary>
public class HttpCall
{
    public string Url { get; set; } = "";
    public string Method { get; set; } = "POST";
    public string Body { get; set; } = "";
}

/// <summary>Общие настройки подключения. Ключ задаётся только переменной окружения или appsettings.Local.json.</summary>
public class HttpProviderOptions : HttpCall
{
    public string ApiKey { get; set; } = "";
    public string ContentType { get; set; } = "application/json";
    /// <summary>Заголовок с ключом; пустая строка — не отправлять (ключ тогда подставляется как {key}).</summary>
    public string AuthHeader { get; set; } = "Authorization";
    public string AuthPrefix { get; set; } = "Bearer ";
}

public static partial class HttpTemplate
{
    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();

    /// <summary>Только HTTPS; HTTP разрешён для локальной песочницы. Подстановки в адресе сервера не допускаются.</summary>
    public static bool IsAllowedUrl(string url) =>
        Uri.TryCreate(Placeholder().Replace(url, "x"), UriKind.Absolute, out var u)
        && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));

    private static string Fill(string template, IReadOnlyDictionary<string, string> values, Func<string, string> escape) =>
        Placeholder().Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? escape(v) : m.Value);

    /// <summary>Значения экранируются по формату, поэтому текст сообщения не может изменить структуру запроса.</summary>
    public static string Url(string template, IReadOnlyDictionary<string, string> values) => Fill(template, values, Uri.EscapeDataString);

    public static string Body(string template, string contentType, IReadOnlyDictionary<string, string> values) => Fill(template, values,
        contentType.Contains("json", StringComparison.OrdinalIgnoreCase) ? v => JsonEncodedText.Encode(v).ToString()
        : contentType.Contains("urlencoded", StringComparison.OrdinalIgnoreCase) ? Uri.EscapeDataString
        : v => v);

    public static HttpRequestMessage Request(HttpProviderOptions o, HttpCall call, IReadOnlyDictionary<string, string> values)
    {
        var all = new Dictionary<string, string>(values) { ["key"] = o.ApiKey };
        var request = new HttpRequestMessage(new HttpMethod(call.Method.ToUpperInvariant()), Url(call.Url, all));
        if (call.Body.Length > 0)
        {
            request.Content = new StringContent(Body(call.Body, o.ContentType, all), Encoding.UTF8);
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(o.ContentType);
        }
        if (o.AuthHeader.Length > 0 && o.ApiKey.Length > 0) request.Headers.TryAddWithoutValidation(o.AuthHeader, o.AuthPrefix + o.ApiKey);
        return request;
    }

    /// <summary>Значение по пути «data.id» или «messages.0.status»; null — такого поля нет.</summary>
    public static string? Read(JsonElement root, string path)
    {
        if (path.Length == 0) return null;
        var current = root;
        foreach (var part in path.Split('.'))
        {
            if (current.ValueKind == JsonValueKind.Object && current.TryGetProperty(part, out var property)) current = property;
            else if (current.ValueKind == JsonValueKind.Array && int.TryParse(part, out var i) && i >= 0 && i < current.GetArrayLength()) current = current[i];
            else return null;
        }
        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => current.GetRawText(),
            _ => null
        };
    }
}

public sealed class HttpSmsOptions : HttpProviderOptions
{
    public const string Section = "Sms:Http";
    public string Sender { get; set; } = "WeakStore";
    /// <summary>Если провайдер отвечает 200 и на ошибку: какое поле ответа и с каким значением означает успех.</summary>
    public string SuccessPath { get; set; } = "";
    public string SuccessValue { get; set; } = "";
}

/// <summary>SMS через HTTP API провайдера. Подстановки: {phone}, {phoneDigits}, {text}, {sender}, {key}.</summary>
public sealed class HttpSmsSender(HttpClient http, HttpSmsOptions options) : ISmsSender
{
    public async Task SendAsync(string phone, string text, CancellationToken ct = default)
    {
        using var request = HttpTemplate.Request(options, options, new Dictionary<string, string>
        {
            ["phone"] = phone, ["phoneDigits"] = phone.TrimStart('+'), ["text"] = text, ["sender"] = options.Sender
        });
        using var response = await http.SendAsync(request, ct);
        // Номер, текст и тело ответа в сообщение об ошибке не попадают: там коды входа.
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"SMS-провайдер ответил ошибкой {(int)response.StatusCode}.");
        if (options.SuccessPath.Length == 0) return;
        try
        {
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
            if (HttpTemplate.Read(json.RootElement, options.SuccessPath) == options.SuccessValue) return;
        }
        catch (JsonException) { }
        throw new InvalidOperationException("SMS-провайдер не подтвердил отправку.");
    }
}

public sealed class HttpPhoneOptions : HttpProviderOptions
{
    public const string Section = "PhoneMasking:Http";
    public string NumberPath { get; set; } = "number";
    public string ExtensionPath { get; set; } = "extension";
    public int TtlMinutes { get; set; } = 30;
}

/// <summary>
/// Подменный номер через HTTP API телефонии. Подстановки: {orderId}, {from}, {to}, {ttlMinutes}, {session}, {key}.
/// </summary>
public sealed class HttpPhoneMasking(HttpClient http, HttpPhoneOptions options, ILogger<HttpPhoneMasking> logger) : IPhoneMasking
{
    public async Task<MaskedCall> CreateSessionAsync(Guid orderId, string fromPhone, string toPhone, CancellationToken ct)
    {
        using var request = HttpTemplate.Request(options, options, new Dictionary<string, string>
        {
            ["orderId"] = orderId.ToString(), ["from"] = fromPhone, ["to"] = toPhone,
            ["ttlMinutes"] = options.TtlMinutes.ToString(),
            ["session"] = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{orderId:N}|{fromPhone}|{toPhone}")))[..32]
        });
        using var response = await http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Телефония ответила ошибкой {(int)response.StatusCode}.");
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var number = HttpTemplate.Read(json.RootElement, options.NumberPath);
        // Ни один настоящий номер не должен вернуться вместо подменного.
        if (string.IsNullOrWhiteSpace(number) || number == fromPhone || number == toPhone)
            throw new InvalidOperationException("Телефония не вернула подменный номер.");
        logger.LogInformation("Подменный номер выдан по заказу {OrderId}", orderId);
        return new MaskedCall(number, HttpTemplate.Read(json.RootElement, options.ExtensionPath), DateTime.UtcNow.AddMinutes(options.TtlMinutes));
    }
}
