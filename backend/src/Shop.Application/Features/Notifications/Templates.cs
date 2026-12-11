using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Common;
using Shop.Domain.Content;
using Shop.Domain.Notifications;

namespace Shop.Application.Features.Notifications;

/// <param name="Placeholders">Какие подстановки доступны в тексте.</param>
/// <param name="Required">Без этих подстановок сообщение теряет смысл, и сохранить шаблон нельзя.</param>
internal sealed record TemplateDefinition(string Key, NotificationChannel Channel, string Description, string Title, string Body,
    string[] Placeholders, string[] Required);

/// <summary>
/// Все уведомления, тексты которых можно изменить. Здесь стандартные тексты; свои хранятся в базе
/// и подставляются при сохранении сообщения в очередь. {number} (номер заказа) заменяется при отправке.
/// </summary>
internal static class NotificationCatalog
{
    private const string Sign = "\nКоманда WeakStore";
    private static readonly string[] Number = ["number"];
    private static readonly string[] None = [];

    public static readonly IReadOnlyList<TemplateDefinition> All =
    [
        Def("order_placed", NotificationChannel.Sms, "Заказ оформлен", "WeakStore",
            "Заказ №{number} оформлен. Сумма: {amount} сомони.", ["number", "amount"]),
        Def("order_placed", NotificationChannel.Email, "Заказ оформлен", "Заказ №{number} оформлен",
            "Заказ №{number} оформлен. Сумма: {amount} сомони. Статус: {link}" + Sign, ["number", "amount", "link"]),
        Def("order_placed", NotificationChannel.Push, "Заказ оформлен", "Заказ оформлен",
            "Заказ №{number} оформлен. Сумма: {amount} сомони.", ["number", "amount"]),
        Def("order_paid", NotificationChannel.Email, "Оплата получена", "Оплата получена",
            "Оплата заказа №{number} на {amount} сомони получена. Квитанция: {link}" + Sign, ["number", "amount", "link"]),
        Def("order_assembled", NotificationChannel.Push, "Заказ собран", "Заказ собран",
            "Заказ №{number} собран и скоро будет передан в доставку.", Number),
        Def("courier_on_the_way", NotificationChannel.Sms, "Курьер выехал", "WeakStore",
            "Курьер выехал с заказом №{number}. Отслеживание: {link}. Код получения — в письме на e-mail.", ["number", "link"], None),
        Def("courier_on_the_way", NotificationChannel.Email, "Курьер выехал", "Курьер выехал с заказом №{number}",
            "Курьер выехал с заказом №{number}. Отслеживание: {link}\nКод получения: {code}. Назовите его курьеру при получении, никому другому его не сообщайте." + Sign,
            ["number", "link", "code"], ["code"]),
        Def("courier_on_the_way", NotificationChannel.Push, "Курьер выехал", "Курьер выехал",
            "Курьер выехал с заказом №{number}. Отслеживание: {link}. Код получения — в письме на e-mail.", ["number", "link"], None),
        Def("courier_arrived", NotificationChannel.Sms, "Курьер на месте", "WeakStore", "Курьер прибыл с заказом №{number}.", Number),
        Def("courier_arrived", NotificationChannel.Push, "Курьер на месте", "Курьер на месте", "Курьер прибыл с заказом №{number}.", Number),
        Def("order_delivered", NotificationChannel.Push, "Заказ доставлен", "Заказ доставлен",
            "Заказ №{number} вручён. Спасибо за покупку!", Number),
        Def("order_delivered", NotificationChannel.Email, "Заказ доставлен", "Заказ №{number} доставлен",
            "Заказ №{number} вручён. Спасибо за покупку! Оцените товар и доставку: {link}" + Sign, ["number", "link"]),
        Def("order_not_delivered", NotificationChannel.Sms, "Не удалось доставить", "WeakStore",
            "Не удалось доставить заказ №{number}. Мы свяжемся с вами.", Number),
        Def("order_cancelled", NotificationChannel.Sms, "Заказ отменён (покупателю)", "WeakStore", "Заказ №{number} отменён.", Number),
        Def("order_cancelled", NotificationChannel.Email, "Заказ отменён (покупателю)", "Заказ №{number} отменён",
            "Ваш заказ №{number} отменён." + Sign, Number),
        Def("order_cancelled", NotificationChannel.Push, "Заказ отменён (курьеру)", "Заказ отменён",
            "Заказ №{number} отменён, везти его не нужно.", Number),
        Def("courier_assigned", NotificationChannel.Push, "Новый заказ (курьеру)", "Новый заказ",
            "Вам назначен заказ №{number}: {address}.", ["number", "address"]),
        Def("courier_unassigned", NotificationChannel.Push, "Заказ передан (курьеру)", "Заказ передан",
            "Заказ №{number} передан другому курьеру.", Number),
        Def("abandoned_cart", NotificationChannel.Email, "Брошенная корзина", "Корзина ждёт вас",
            "В вашей корзине WeakStore остались товары. Оформите заказ, пока они в наличии: {link}\n\nОтписаться можно в настройках уведомлений." + Sign,
            ["link"]),
        Def("abandoned_cart", NotificationChannel.Push, "Брошенная корзина", "Корзина ждёт вас",
            "В вашей корзине WeakStore остались товары. Оформите заказ, пока они в наличии: {link}", ["link"]),
        Def("back_in_stock", NotificationChannel.Email, "Снова в наличии", "{product} снова в наличии",
            "Товар «{product}» появился в наличии: {link}\n" + Sign, ["product", "link"]),
        Def("back_in_stock", NotificationChannel.Push, "Снова в наличии", "Снова в наличии", "«{product}» снова в наличии.", ["product"]),
        Def("new_device", NotificationChannel.Email, "Вход с нового устройства (сотруднику)", "Вход с нового устройства",
            "В вашу учётную запись WeakStore вошли с нового устройства (IP {address}). Если это были не вы, смените пароль.\n" + Sign,
            ["address"]),
    ];

    private static TemplateDefinition Def(string key, NotificationChannel channel, string description, string title, string body,
        string[] placeholders, string[]? required = null) => new(key, channel, description, title, body, placeholders, required ?? None);

    public static TemplateDefinition? Find(string key, NotificationChannel channel) =>
        All.FirstOrDefault(d => d.Key == key && d.Channel == channel);

    /// <summary>Сообщение со стандартным текстом; значения запоминаются, чтобы применить свой шаблон при сохранении.</summary>
    public static OutboxMessage Create(NotificationChannel channel, string key, Guid? userId, string? address, Guid? orderId,
        params (string Name, string Value)[] values)
    {
        var definition = Find(key, channel) ?? throw new InvalidOperationException($"Нет шаблона {key}/{channel}.");
        var variables = values.ToDictionary(v => v.Name, v => v.Value);
        return OutboxMessage.Create(channel, userId, address, key,
                TemplateText.Render(definition.Title, variables), TemplateText.Render(definition.Body, variables), orderId)
            .With(variables);
    }
}

public sealed record NotificationTemplateDto(string Key, NotificationChannel Channel, string Description, string Title, string Body,
    string DefaultTitle, string DefaultBody, bool IsCustomized, IReadOnlyList<string> Placeholders, IReadOnlyList<string> Required, DateTime? UpdatedAt);

internal static class TemplateMapper
{
    public static NotificationTemplateDto ToDto(TemplateDefinition d, NotificationTemplate? custom) => new(d.Key, d.Channel, d.Description,
        custom?.Title ?? d.Title, custom?.Body ?? d.Body, d.Title, d.Body, custom is not null, d.Placeholders, d.Required, custom?.UpdatedAt);
}

public sealed record ListNotificationTemplatesQuery;

public sealed class ListNotificationTemplatesHandler(IAppDbContext db)
    : IHandler<ListNotificationTemplatesQuery, IReadOnlyList<NotificationTemplateDto>>
{
    public async Task<Result<IReadOnlyList<NotificationTemplateDto>>> Handle(ListNotificationTemplatesQuery q, CancellationToken ct)
    {
        var custom = await db.NotificationTemplates.AsNoTracking().ToListAsync(ct);
        return Result<IReadOnlyList<NotificationTemplateDto>>.Success(NotificationCatalog.All
            .Select(d => TemplateMapper.ToDto(d, custom.FirstOrDefault(t => t.Key == d.Key && t.Channel == d.Channel))).ToList());
    }
}

public sealed record SaveNotificationTemplateCommand(string Key, string Channel, string Title, string Body);

public sealed partial class SaveNotificationTemplateHandler(IAppDbContext db, ICurrentUser current, IAuditLogger audit)
    : IHandler<SaveNotificationTemplateCommand, NotificationTemplateDto>
{
    [GeneratedRegex(@"\{([^{}]*)\}")]
    private static partial Regex Placeholder();

    public async Task<Result<NotificationTemplateDto>> Handle(SaveNotificationTemplateCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actor) return Errors.Unauthorized();
        if (!Enum.TryParse<NotificationChannel>(c.Channel, true, out var channel) || NotificationCatalog.Find(c.Key, channel) is not { } definition)
            return Errors.NotFound("Такого уведомления нет.");

        var used = Placeholder().Matches($"{c.Title}\n{c.Body}").Select(m => m.Groups[1].Value).ToList();
        if (used.FirstOrDefault(p => !definition.Placeholders.Contains(p)) is { } unknown)
            return Errors.Validation($"Подстановка {{{unknown}}} здесь недоступна.", "template_unknown_placeholder");
        var inBody = Placeholder().Matches(c.Body ?? "").Select(m => m.Groups[1].Value).ToList();
        if (definition.Required.FirstOrDefault(p => !inBody.Contains(p)) is { } missing)
            return Errors.Validation($"В тексте обязательна подстановка {{{missing}}}.", "template_missing_placeholder");

        var template = await db.NotificationTemplates.FirstOrDefaultAsync(t => t.Key == c.Key && t.Channel == channel, ct);
        var before = template is null ? null : new { template.Title, template.Body };
        try
        {
            if (template is null) db.NotificationTemplates.Add(template = NotificationTemplate.Create(c.Key, channel, c.Title, c.Body!, actor));
            else template.Update(c.Title, c.Body!, actor);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        audit.Log("content.save_template", "NotificationTemplate", $"{c.Key}/{channel}", before, new { template.Title, template.Body });
        await db.SaveChangesAsync(ct);
        return TemplateMapper.ToDto(definition, template);
    }
}

/// <summary>Вернуть стандартный текст.</summary>
public sealed record ResetNotificationTemplateCommand(string Key, string Channel);

public sealed class ResetNotificationTemplateHandler(IAppDbContext db, IAuditLogger audit) : IHandler<ResetNotificationTemplateCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ResetNotificationTemplateCommand c, CancellationToken ct)
    {
        if (!Enum.TryParse<NotificationChannel>(c.Channel, true, out var channel) || NotificationCatalog.Find(c.Key, channel) is null)
            return Errors.NotFound("Такого уведомления нет.");
        var template = await db.NotificationTemplates.FirstOrDefaultAsync(t => t.Key == c.Key && t.Channel == channel, ct);
        if (template is not null)
        {
            db.NotificationTemplates.Remove(template);
            audit.Log("content.reset_template", "NotificationTemplate", $"{c.Key}/{channel}", new { template.Title, template.Body });
            await db.SaveChangesAsync(ct);
        }
        return Unit.Value;
    }
}
