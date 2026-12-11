using System.Text.RegularExpressions;
using Shop.Application.Common;
using Shop.Application.Features.Catalog;

namespace Shop.WebApi.Infrastructure;

/// <summary>
/// Сессия для счётчика просмотров: заголовок X-Session-Id (для мобильных клиентов) или cookie ws_vid,
/// который сервер выдаёт сам. Это случайное число, живущее до закрытия браузера.
/// </summary>
public static partial class ViewTracking
{
    public const string Header = "X-Session-Id";
    public const string Cookie = "ws_vid";

    [GeneratedRegex("^[A-Za-z0-9_-]{16,64}$")]
    private static partial Regex SessionId();

    private static string Resolve(HttpContext http)
    {
        var header = http.Request.Headers[Header].ToString();
        if (SessionId().IsMatch(header)) return header;
        if (http.Request.Cookies[Cookie] is { } cookie && SessionId().IsMatch(cookie)) return cookie;

        var id = Guid.NewGuid().ToString("N");
        http.Response.Cookies.Append(Cookie, id, new CookieOptions
        {
            HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps, Path = "/api/store", IsEssential = true
        });
        return id;
    }

    /// <summary>Сбой учёта не должен ломать карточку товара.</summary>
    public static async Task RecordAsync(HttpContext http, IHandler<RecordProductViewCommand, Unit> handler, Guid productId,
        ILogger logger, CancellationToken ct)
    {
        try { await handler.Handle(new RecordProductViewCommand(productId, Resolve(http)), ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Обычная причина — два одновременных первых просмотра: вторую строку отклоняет уникальный индекс.
            logger.LogWarning(ex, "Не удалось учесть просмотр товара {ProductId}", productId);
        }
    }
}
