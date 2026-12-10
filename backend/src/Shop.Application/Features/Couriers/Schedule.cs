using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Common;
using Shop.Domain.Delivery;

namespace Shop.Application.Features.Couriers;

// ================= График смен =================

public sealed record ScheduleEntryDto(Guid Id, Guid CourierId, DateOnly Date, TimeOnly From, TimeOnly To, Guid? ZoneId, string? ZoneName, string? Note);

internal static class Schedules
{
    private const int MaxRangeDays = 92;

    public static async Task<Result<IReadOnlyList<ScheduleEntryDto>>> ListAsync(IAppDbContext db, Guid courierId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var start = from ?? StoreTime.Today;
        var end = to ?? start.AddDays(30);
        if (end < start || end.DayNumber - start.DayNumber > MaxRangeDays)
            return Errors.Validation($"Период — не длиннее {MaxRangeDays} дней, «to» не раньше «from».", "bad_range");
        var entries = await db.CourierSchedule.AsNoTracking()
            .Where(e => e.CourierId == courierId && e.Date >= start && e.Date <= end)
            .OrderBy(e => e.Date).ThenBy(e => e.From).ToListAsync(ct);
        return Result<IReadOnlyList<ScheduleEntryDto>>.Success(await MapAsync(db, entries, ct));
    }

    public static async Task<List<ScheduleEntryDto>> MapAsync(IAppDbContext db, IReadOnlyList<CourierScheduleEntry> entries, CancellationToken ct)
    {
        var zoneIds = entries.Where(e => e.ZoneId != null).Select(e => e.ZoneId!.Value).Distinct().ToList();
        var zones = await db.DeliveryZones.AsNoTracking().Where(z => zoneIds.Contains(z.Id)).ToDictionaryAsync(z => z.Id, z => z.Name, ct);
        return entries.Select(e => new ScheduleEntryDto(e.Id, e.CourierId, e.Date, e.From, e.To, e.ZoneId,
            e.ZoneId is { } z ? zones.GetValueOrDefault(z) : null, e.Note)).ToList();
    }

    public static async Task<(Courier? Courier, Error? Error)> LoadCourierAsync(IAppDbContext db, IPermissionService permissions,
        ICurrentUser current, Guid courierId, bool manage, CancellationToken ct)
    {
        var courier = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == courierId, ct);
        if (courier is null) return (null, Errors.NotFound("Курьер не найден."));
        var (_, zones) = await OrderScope.GetAsync(permissions, current, ct);
        var ok = manage ? CourierScope.CanManage(zones, courier) : CourierScope.CanSee(zones, courier);
        return ok ? (courier, null) : (null, CourierScope.OutOfZone);
    }
}

public sealed record AdminListScheduleQuery(Guid CourierId, DateOnly? From, DateOnly? To);

public sealed class AdminListScheduleHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<AdminListScheduleQuery, IReadOnlyList<ScheduleEntryDto>>
{
    public async Task<Result<IReadOnlyList<ScheduleEntryDto>>> Handle(AdminListScheduleQuery q, CancellationToken ct)
    {
        var (courier, error) = await Schedules.LoadCourierAsync(db, permissions, current, q.CourierId, false, ct);
        return courier is null ? error! : await Schedules.ListAsync(db, courier.Id, q.From, q.To, ct);
    }
}

/// <param name="Id">null — новая смена.</param>
public sealed record SaveScheduleEntryCommand(Guid CourierId, Guid? Id, DateOnly Date, TimeOnly From, TimeOnly To, Guid? ZoneId, string? Note);

public sealed class SaveScheduleEntryHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<SaveScheduleEntryCommand, ScheduleEntryDto>
{
    public async Task<Result<ScheduleEntryDto>> Handle(SaveScheduleEntryCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actor) return Errors.Unauthorized();
        var (courier, error) = await Schedules.LoadCourierAsync(db, permissions, current, c.CourierId, true, ct);
        if (courier is null) return error!;

        CourierScheduleEntry? entry = null;
        if (c.Id is { } id)
        {
            entry = await db.CourierSchedule.FirstOrDefaultAsync(e => e.Id == id && e.CourierId == courier.Id, ct);
            if (entry is null) return Errors.NotFound("Смена не найдена.");
        }
        if (c.Date < StoreTime.Today) return Errors.Validation("Нельзя планировать смену в прошлом.", "date_in_past");
        if (c.ZoneId is { } zone)
        {
            if (!await db.DeliveryZones.AnyAsync(z => z.Id == zone, ct)) return Errors.Validation("Зона не найдена.", "zone_not_found");
            if (courier.ZoneIds.Count > 0 && !courier.ZoneIds.Contains(zone))
                return Errors.Conflict("Курьер не обслуживает эту зону.", "courier_wrong_zone");
        }
        var sameDay = await db.CourierSchedule.AsNoTracking().Where(e => e.CourierId == courier.Id && e.Date == c.Date).ToListAsync(ct);
        if (sameDay.Any(e => e.Id != c.Id && e.Overlaps(c.Date, c.From, c.To)))
            return Errors.Conflict("Смена пересекается с другой сменой курьера.", "shift_overlap");

        try
        {
            if (entry is null) db.CourierSchedule.Add(entry = CourierScheduleEntry.Create(courier.Id, c.Date, c.From, c.To, c.ZoneId, c.Note, actor));
            else entry.Update(c.Date, c.From, c.To, c.ZoneId, c.Note);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        audit.Log(c.Id is null ? "couriers.schedule_add" : "couriers.schedule_update", "CourierScheduleEntry", entry.Id.ToString(),
            after: new { entry.CourierId, entry.Date, entry.From, entry.To, entry.ZoneId });
        await db.SaveChangesAsync(ct);
        return (await Schedules.MapAsync(db, [entry], ct))[0];
    }
}

public sealed record DeleteScheduleEntryCommand(Guid CourierId, Guid Id);

public sealed class DeleteScheduleEntryHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IAuditLogger audit)
    : IHandler<DeleteScheduleEntryCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteScheduleEntryCommand c, CancellationToken ct)
    {
        var (courier, error) = await Schedules.LoadCourierAsync(db, permissions, current, c.CourierId, true, ct);
        if (courier is null) return error!;
        var entry = await db.CourierSchedule.FirstOrDefaultAsync(e => e.Id == c.Id && e.CourierId == courier.Id, ct);
        if (entry is null) return Errors.NotFound("Смена не найдена.");
        db.CourierSchedule.Remove(entry);
        audit.Log("couriers.schedule_delete", "CourierScheduleEntry", entry.Id.ToString(), new { entry.CourierId, entry.Date, entry.From, entry.To });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record MyScheduleQuery(DateOnly? From, DateOnly? To);

public sealed class MyScheduleHandler(IAppDbContext db, ICurrentUser current) : IHandler<MyScheduleQuery, IReadOnlyList<ScheduleEntryDto>>
{
    public async Task<Result<IReadOnlyList<ScheduleEntryDto>>> Handle(MyScheduleQuery q, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        return courier is null ? Errors.Forbidden("Вы не курьер.") : await Schedules.ListAsync(db, courier.Id, q.From, q.To, ct);
    }
}
