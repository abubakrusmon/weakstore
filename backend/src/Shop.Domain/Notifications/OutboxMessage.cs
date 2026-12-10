using Shop.Domain.Common;

namespace Shop.Domain.Notifications;

public enum NotificationChannel
{
    Sms = 0,
    Email = 1,
    /// <summary>Push и одновременно лента уведомлений в приложении.</summary>
    Push = 2
}

/// <summary>
/// Уведомление в очереди (outbox): записывается в одной транзакции с событием и отправляется фоновой задачей,
/// поэтому не теряется и не тормозит запрос. «{number}» в тексте заменяется номером заказа при отправке.
/// </summary>
public class OutboxMessage : Entity
{
    private OutboxMessage() { }

    public const int MaxAttempts = 5;

    public Guid? UserId { get; private set; }
    public NotificationChannel Channel { get; private set; }
    /// <summary>Телефон или email. Пусто — берётся из профиля пользователя при отправке.</summary>
    public string? Address { get; private set; }
    public string Kind { get; private set; } = default!;
    public string Title { get; private set; } = default!;
    public string Body { get; private set; } = default!;
    public Guid? OrderId { get; private set; }
    public DateTime CreatedAt { get; private set; } = DateTime.UtcNow;
    public DateTime SendAfter { get; private set; } = DateTime.UtcNow;
    public int Attempts { get; private set; }
    public DateTime? SentAt { get; private set; }
    public DateTime? FailedAt { get; private set; }
    public string? Error { get; private set; }
    public DateTime? ReadAt { get; private set; }
    /// <summary>Значения подстановок для редактируемых шаблонов. В базе не хранится.</summary>
    public IReadOnlyDictionary<string, string>? Variables { get; private set; }

    public OutboxMessage With(IReadOnlyDictionary<string, string> variables) { Variables = variables; return this; }

    public void ApplyText(string title, string body)
    {
        Title = title.Length > 300 ? title[..300] : title;
        Body = body.Length > 2000 ? body[..2000] : body;
    }

    public static OutboxMessage Create(NotificationChannel channel, Guid? userId, string? address, string kind, string title, string body, Guid? orderId = null) =>
        new() { Channel = channel, UserId = userId, Address = address, Kind = kind, Title = title, Body = body, OrderId = orderId };

    public void MarkSent(DateTime utcNow) { SentAt = utcNow; Error = null; }

    public void MarkAttemptFailed(string error, DateTime utcNow)
    {
        Attempts++;
        Error = error.Length > 500 ? error[..500] : error;
        if (Attempts >= MaxAttempts) FailedAt = utcNow;
        else SendAfter = utcNow.AddMinutes(Math.Pow(2, Attempts));
    }

    /// <summary>Отправить нечем (нет адреса): повторять бессмысленно.</summary>
    public void Skip(string reason, DateTime utcNow) { Error = reason; FailedAt = utcNow; }

    public void MarkRead() => ReadAt ??= DateTime.UtcNow;
}

public static class TemplateText
{
    /// <summary>Заменяет {имя} значениями. Неизвестные подстановки остаются как есть.</summary>
    public static string Render(string text, IReadOnlyDictionary<string, string> values)
    {
        // Значения берутся из исходного шаблона за один проход: подставленный текст повторно не разбирается.
        return System.Text.RegularExpressions.Regex.Replace(text, @"\{([a-z]+)\}",
            m => values.TryGetValue(m.Groups[1].Value, out var value) ? value : m.Value);
    }
}
