using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Shop.WebApi.Infrastructure;

/// <summary>
/// Каждому запросу даётся корреляционный id: берётся из X-Correlation-Id (если прислали корректный) или создаётся.
/// Он возвращается в том же заголовке и попадает во все записи журнала этого запроса.
/// Плюс одна запись на запрос: метод, путь, статус, длительность. Строка запроса и заголовки не пишутся —
/// в них бывают токены (хабы SignalR) и персональные данные.
/// </summary>
public sealed partial class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public const string Header = "X-Correlation-Id";

    // Чужое значение идёт в журнал и в ответ, поэтому принимаются только безопасные символы.
    [GeneratedRegex("^[A-Za-z0-9._-]{8,64}\\z")]
    private static partial Regex Valid();

    public async Task InvokeAsync(HttpContext context)
    {
        var sent = context.Request.Headers[Header].ToString();
        var id = Valid().IsMatch(sent) ? sent : Guid.NewGuid().ToString("N");
        context.TraceIdentifier = id;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[Header] = id;
            return Task.CompletedTask;
        });

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id });
        if (context.Request.Path.StartsWithSegments("/health"))
        {
            await next(context);
            return;
        }
        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var status = context.Response.StatusCode;
            logger.Log(status >= 500 ? LogLevel.Warning : LogLevel.Information, "{Method} {Path} → {Status} за {ElapsedMs} мс",
                context.Request.Method, context.Request.Path.Value, status, (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
