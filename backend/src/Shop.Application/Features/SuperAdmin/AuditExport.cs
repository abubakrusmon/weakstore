using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;

namespace Shop.Application.Features.SuperAdmin;

public sealed record FileDto(string FileName, string ContentType, byte[] Content);

internal static class AuditFilter
{
    public static IQueryable<AuditLog> Apply(IQueryable<AuditLog> query, Guid? userId, string? action, string? entity,
        string? entityId, DateTime? from, DateTime? to)
    {
        if (userId is { } uid) query = query.Where(l => l.UserId == uid);
        if (!string.IsNullOrWhiteSpace(action)) query = query.Where(l => l.Action.StartsWith(action));
        if (!string.IsNullOrWhiteSpace(entity)) query = query.Where(l => l.Entity == entity);
        if (!string.IsNullOrWhiteSpace(entityId)) query = query.Where(l => l.EntityId == entityId);
        if (from is { } f) query = query.Where(l => l.CreatedAt >= f);
        if (to is { } t) query = query.Where(l => l.CreatedAt <= t);
        return query;
    }
}

/// <summary>CSV для русского Excel: разделитель «;», UTF-8 с BOM, защита от формул.</summary>
public static class CsvWriter
{
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        // Ячейка, начинающаяся с = + - @, откроется в Excel как формула. Добавляем апостроф.
        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;
        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }

    public static string Row(IEnumerable<string?> cells) => string.Join(';', cells.Select(Escape));

    public static byte[] ToBytes(IEnumerable<string> rows) =>
        Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(string.Join("\r\n", rows) + "\r\n")).ToArray();
}

public sealed record ExportAuditLogQuery(Guid? UserId, string? Action, string? Entity, DateTime? From, DateTime? To, string? EntityId = null);

public sealed class ExportAuditLogHandler(IAppDbContext db, IAuditLogger audit) : IHandler<ExportAuditLogQuery, FileDto>
{
    public const int MaxRows = 50_000;

    public async Task<Result<FileDto>> Handle(ExportAuditLogQuery q, CancellationToken ct)
    {
        var query = AuditFilter.Apply(db.AuditLogs.AsNoTracking(), q.UserId, q.Action, q.Entity, q.EntityId, q.From, q.To);
        var rows = await query.OrderBy(l => l.CreatedAt).Take(MaxRows).ToListAsync(ct);

        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var lines = new List<string>
        {
            CsvWriter.Row(["Время (UTC)", "Сотрудник", "Действие", "Объект", "ID объекта", "Было", "Стало", "IP"])
        };
        foreach (var l in rows)
            lines.Add(CsvWriter.Row([
                l.CreatedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                l.UserId is { } id ? names.GetValueOrDefault(id) : null,
                l.Action, l.Entity, l.EntityId, l.Before, l.After, l.Ip]));

        // Сам экспорт журнала тоже попадает в журнал.
        audit.Log("audit.export", "AuditLog", null, after: new { q.UserId, q.Action, q.Entity, q.EntityId, q.From, q.To, Rows = rows.Count });
        await db.SaveChangesAsync(ct);

        var name = $"audit-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv";
        return new FileDto(name, "text/csv; charset=utf-8", CsvWriter.ToBytes(lines));
    }
}
