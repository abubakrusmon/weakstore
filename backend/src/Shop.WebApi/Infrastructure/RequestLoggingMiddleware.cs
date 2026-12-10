using System.Diagnostics;

namespace Shop.WebApi.Infrastructure;

/// <summary>
/// Одна запись на запрос: метод, путь, статус, длительность. Строка запроса и заголовки не пишутся —
/// в них бывают токены (хабы SignalR) и персональные данные.
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, ILogger<RequestLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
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
