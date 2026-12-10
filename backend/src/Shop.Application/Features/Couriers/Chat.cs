using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Common;
using Shop.Domain.Delivery;

namespace Shop.Application.Features.Couriers;

// ================= Чат «диспетчер ↔ курьер» =================

public sealed record ChatMessageDto(Guid Id, Guid CourierId, bool FromStaff, string? SenderName, string Text, DateTime CreatedAt, DateTime? ReadAt);

public sealed record ChatConversationDto(Guid CourierId, string CourierName, string LastText, bool LastFromStaff, DateTime LastAt, int Unread);

internal static class Chats
{
    /// <summary>Отдаёт последние сообщения по возрастанию времени и отмечает входящие прочитанными.</summary>
    public static async Task<List<ChatMessageDto>> ReadAsync(IAppDbContext db, Guid courierId, DateTime? before, int limit, bool readerIsStaff, CancellationToken ct)
    {
        var query = db.ChatMessages.Where(m => m.CourierId == courierId);
        if (before is { } b) query = query.Where(m => m.CreatedAt < b);
        var messages = await query.OrderByDescending(m => m.CreatedAt).Take(Math.Clamp(limit, 1, 200)).ToListAsync(ct);

        var unread = await db.ChatMessages.Where(m => m.CourierId == courierId && m.ReadAt == null && m.FromStaff != readerIsStaff).ToListAsync(ct);
        foreach (var m in unread) m.MarkRead(DateTime.UtcNow);
        if (unread.Count > 0) await db.SaveChangesAsync(ct);

        messages.Reverse();
        return await MapAsync(db, messages, readerIsStaff, ct);
    }

    public static async Task<List<ChatMessageDto>> MapAsync(IAppDbContext db, IReadOnlyList<ChatMessage> messages, bool withStaffNames, CancellationToken ct)
    {
        var senders = messages.Select(m => m.SenderId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => senders.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);
        // Курьеру имена сотрудников не нужны: для него это «Диспетчер».
        return messages.Select(m => new ChatMessageDto(m.Id, m.CourierId, m.FromStaff,
            m.FromStaff && !withStaffNames ? "Диспетчер" : names.GetValueOrDefault(m.SenderId), m.Text, m.CreatedAt, m.ReadAt)).ToList();
    }
}

public sealed record MyChatQuery(DateTime? Before, int Limit = 50);

public sealed class MyChatHandler(IAppDbContext db, ICurrentUser current) : IHandler<MyChatQuery, IReadOnlyList<ChatMessageDto>>
{
    public async Task<Result<IReadOnlyList<ChatMessageDto>>> Handle(MyChatQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        return Result<IReadOnlyList<ChatMessageDto>>.Success(await Chats.ReadAsync(db, courier.Id, q.Before, q.Limit, false, ct));
    }
}

public sealed record SendMyChatCommand(string? Text);

public sealed class SendMyChatHandler(IAppDbContext db, ICurrentUser current) : IHandler<SendMyChatCommand, ChatMessageDto>
{
    public async Task<Result<ChatMessageDto>> Handle(SendMyChatCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        ChatMessage message;
        try { message = ChatMessage.Create(courier.Id, courier.Id, false, c.Text ?? ""); }
        catch (DomainException ex) { return Errors.Validation(ex.Message, "bad_message"); }
        db.ChatMessages.Add(message);
        await db.SaveChangesAsync(ct);
        return (await Chats.MapAsync(db, [message], false, ct))[0];
    }
}

public sealed record AdminChatQuery(Guid CourierId, DateTime? Before, int Limit = 50);

public sealed class AdminChatHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminChatQuery, IReadOnlyList<ChatMessageDto>>
{
    public async Task<Result<IReadOnlyList<ChatMessageDto>>> Handle(AdminChatQuery q, CancellationToken ct)
    {
        var (courier, error) = await Schedules.LoadCourierAsync(db, permissions, current, q.CourierId, false, ct);
        if (courier is null) return error!;
        return Result<IReadOnlyList<ChatMessageDto>>.Success(await Chats.ReadAsync(db, courier.Id, q.Before, q.Limit, true, ct));
    }
}

public sealed record AdminSendChatCommand(Guid CourierId, string? Text);

public sealed class AdminSendChatHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<AdminSendChatCommand, ChatMessageDto>
{
    public async Task<Result<ChatMessageDto>> Handle(AdminSendChatCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actor) return Errors.Unauthorized();
        var (courier, error) = await Schedules.LoadCourierAsync(db, permissions, current, c.CourierId, false, ct);
        if (courier is null) return error!;
        ChatMessage message;
        try { message = ChatMessage.Create(courier.Id, actor, true, c.Text ?? ""); }
        catch (DomainException ex) { return Errors.Validation(ex.Message, "bad_message"); }
        db.ChatMessages.Add(message);
        // Текст переписки в журнал аудита не копируется.
        audit.Log("couriers.chat_send", "User", courier.Id.ToString(), after: new { MessageId = message.Id });
        await db.SaveChangesAsync(ct);
        return (await Chats.MapAsync(db, [message], true, ct))[0];
    }
}

public sealed record ChatConversationsQuery;

public sealed class ChatConversationsHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<ChatConversationsQuery, IReadOnlyList<ChatConversationDto>>
{
    public async Task<Result<IReadOnlyList<ChatConversationDto>>> Handle(ChatConversationsQuery q, CancellationToken ct)
    {
        var (_, zones) = await OrderScope.GetAsync(permissions, current, ct);
        var couriers = (await db.Couriers.AsNoTracking().ToListAsync(ct)).Where(c => CourierScope.CanSee(zones, c)).Select(c => c.Id).ToList();

        var stats = await db.ChatMessages.AsNoTracking().Where(m => couriers.Contains(m.CourierId))
            .GroupBy(m => m.CourierId)
            .Select(g => new { g.Key, LastAt = g.Max(m => m.CreatedAt), Unread = g.Count(m => !m.FromStaff && m.ReadAt == null) })
            .ToListAsync(ct);
        var times = stats.Select(s => s.LastAt).ToList();
        var last = await db.ChatMessages.AsNoTracking().Where(m => couriers.Contains(m.CourierId) && times.Contains(m.CreatedAt)).ToListAsync(ct);
        var ids = stats.Select(s => s.Key).ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return stats.OrderByDescending(s => s.LastAt).Select(s =>
        {
            var message = last.First(m => m.CourierId == s.Key && m.CreatedAt == s.LastAt);
            return new ChatConversationDto(s.Key, names.GetValueOrDefault(s.Key) ?? "", message.Text, message.FromStaff, s.LastAt, s.Unread);
        }).ToList();
    }
}
