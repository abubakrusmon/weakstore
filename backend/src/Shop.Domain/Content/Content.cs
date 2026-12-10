using System.Text.RegularExpressions;
using Shop.Domain.Common;
using Shop.Domain.Notifications;

namespace Shop.Domain.Content;

/// <summary>Статическая страница сайта («Доставка», «Политика конфиденциальности»). Текст — Markdown.</summary>
public partial class StaticPage : Entity
{
    private StaticPage() { }

    public const int MaxBodyLength = 50_000;

    public string Slug { get; private set; } = default!;
    public string Title { get; private set; } = default!;
    public string Body { get; private set; } = default!;
    public bool IsPublished { get; private set; }
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;
    public Guid UpdatedBy { get; private set; }

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    public static StaticPage Create(string slug, string title, string body, bool isPublished, Guid by)
    {
        var page = new StaticPage();
        page.Update(slug, title, body, isPublished, by);
        return page;
    }

    public void Update(string slug, string title, string body, bool isPublished, Guid by)
    {
        slug = slug?.Trim().ToLowerInvariant() ?? "";
        if (slug.Length is 0 or > 100 || !SlugPattern().IsMatch(slug)) throw new DomainException("Slug: латинские буквы, цифры и дефисы.");
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) throw new DomainException("Заголовок обязателен (до 200 символов).");
        if (string.IsNullOrWhiteSpace(body) || body.Length > MaxBodyLength) throw new DomainException($"Текст обязателен (до {MaxBodyLength} символов).");
        Slug = slug;
        Title = title.Trim();
        Body = body;
        IsPublished = isPublished;
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = by;
    }
}

/// <summary>Свой текст уведомления вместо стандартного. Ключ — вид события и канал.</summary>
public class NotificationTemplate : Entity
{
    private NotificationTemplate() { }

    public string Key { get; private set; } = default!;
    public NotificationChannel Channel { get; private set; }
    public string Title { get; private set; } = default!;
    public string Body { get; private set; } = default!;
    public DateTime UpdatedAt { get; private set; } = DateTime.UtcNow;
    public Guid UpdatedBy { get; private set; }

    public static NotificationTemplate Create(string key, NotificationChannel channel, string title, string body, Guid by)
    {
        var template = new NotificationTemplate { Key = key, Channel = channel };
        template.Update(title, body, by);
        return template;
    }

    public void Update(string title, string body, Guid by)
    {
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200) throw new DomainException("Заголовок обязателен (до 200 символов).");
        if (string.IsNullOrWhiteSpace(body) || body.Length > 1500) throw new DomainException("Текст обязателен (до 1500 символов).");
        Title = title.Trim();
        Body = body.Trim();
        UpdatedAt = DateTime.UtcNow;
        UpdatedBy = by;
    }
}
