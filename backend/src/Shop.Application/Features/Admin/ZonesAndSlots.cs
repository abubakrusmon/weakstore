using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Common;
using Shop.Domain.Delivery;

namespace Shop.Application.Features.Admin;

// ---------- Зоны: изменение и удаление ----------

public sealed record UpdateZoneCommand(Guid Id, string Name, decimal Price, decimal? FreeFrom, decimal MinOrderAmount,
    string? PolygonGeoJson, IReadOnlyList<string>? Districts, bool ExpressEnabled, bool IsActive);

public sealed class UpdateZoneHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<UpdateZoneCommand, ZoneDto>
{
    public async Task<Result<ZoneDto>> Handle(UpdateZoneCommand c, CancellationToken ct)
    {
        var zone = await db.DeliveryZones.FirstOrDefaultAsync(z => z.Id == c.Id, ct);
        if (zone is null) return Errors.NotFound("Зона не найдена.");
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsZone(zone.Id)) return AdminScope.ForeignZone;
        var before = new { zone.Name, zone.Price, zone.IsActive };
        try
        {
            zone.Update(c.Name, c.Price, c.FreeFrom, c.MinOrderAmount, c.PolygonGeoJson, c.Districts, c.ExpressEnabled, c.IsActive);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message, "bad_zone"); }
        audit.Log("delivery.update_zone", "DeliveryZone", zone.Id.ToString(), before, new { zone.Name, zone.Price, zone.IsActive });
        await db.SaveChangesAsync(ct);
        return ZoneDto.From(zone);
    }
}

public sealed record DeleteZoneCommand(Guid Id);

/// <summary>Зону, по которой были заказы, удалить нельзя — её можно только отключить.</summary>
public sealed class DeleteZoneHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<DeleteZoneCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteZoneCommand c, CancellationToken ct)
    {
        var zone = await db.DeliveryZones.FirstOrDefaultAsync(z => z.Id == c.Id, ct);
        if (zone is null) return Errors.NotFound("Зона не найдена.");
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsZone(zone.Id)) return AdminScope.ForeignZone;
        if (await db.Orders.AnyAsync(o => o.DeliveryZoneId == c.Id, ct))
            return Errors.Conflict("По этой зоне есть заказы: отключите её вместо удаления.", "zone_in_use");

        db.DeliverySlots.RemoveRange(await db.DeliverySlots.Where(s => s.ZoneId == c.Id).ToListAsync(ct));
        db.DeliveryZones.Remove(zone);
        audit.Log("delivery.delete_zone", "DeliveryZone", zone.Id.ToString(), new { zone.Name });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Слоты ----------

public sealed record AdminSlotDto(Guid Id, Guid ZoneId, DateOnly Date, TimeOnly From, TimeOnly To, int Capacity, int Booked)
{
    public static AdminSlotDto Of(DeliverySlot s) => new(s.Id, s.ZoneId, s.Date, s.From, s.To, s.Capacity, s.Booked);
}

public sealed record AdminListSlotsQuery(Guid? ZoneId, DateOnly? FromDate, DateOnly? ToDate);

public sealed class AdminListSlotsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<AdminListSlotsQuery, IReadOnlyList<AdminSlotDto>>
{
    public async Task<Result<IReadOnlyList<AdminSlotDto>>> Handle(AdminListSlotsQuery q, CancellationToken ct)
    {
        var from = q.FromDate ?? StoreTime.Today;
        var to = q.ToDate ?? from.AddDays(14);
        var query = db.DeliverySlots.AsNoTracking().Where(s => s.Date >= from && s.Date <= to);
        if (q.ZoneId is { } zone) query = query.Where(s => s.ZoneId == zone);
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        if (scope.Zones.Count > 0) query = query.Where(s => scope.Zones.Contains(s.ZoneId));
        var rows = await query.OrderBy(s => s.Date).ThenBy(s => s.From).Take(1000).ToListAsync(ct);
        return Result<IReadOnlyList<AdminSlotDto>>.Success(rows.Select(AdminSlotDto.Of).ToList());
    }
}

public sealed record CreateSlotCommand(Guid ZoneId, DateOnly Date, TimeOnly From, TimeOnly To, int Capacity);

public sealed class CreateSlotHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<CreateSlotCommand, AdminSlotDto>
{
    public async Task<Result<AdminSlotDto>> Handle(CreateSlotCommand c, CancellationToken ct)
    {
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsZone(c.ZoneId)) return AdminScope.ForeignZone;
        if (!await db.DeliveryZones.AnyAsync(z => z.Id == c.ZoneId, ct)) return Errors.NotFound("Зона не найдена.");
        if (await db.DeliverySlots.AnyAsync(s => s.ZoneId == c.ZoneId && s.Date == c.Date && s.From == c.From, ct))
            return Errors.Conflict("Такой слот уже есть.", "slot_exists");
        DeliverySlot slot;
        try { slot = DeliverySlot.Create(c.ZoneId, c.Date, c.From, c.To, c.Capacity); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        db.DeliverySlots.Add(slot);
        audit.Log("delivery.create_slot", "DeliverySlot", slot.Id.ToString(), after: c);
        await db.SaveChangesAsync(ct);
        return AdminSlotDto.Of(slot);
    }
}

public sealed record UpdateSlotCommand(Guid Id, TimeOnly From, TimeOnly To, int Capacity);

public sealed class UpdateSlotHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<UpdateSlotCommand, AdminSlotDto>
{
    public async Task<Result<AdminSlotDto>> Handle(UpdateSlotCommand c, CancellationToken ct)
    {
        var slot = await db.DeliverySlots.FirstOrDefaultAsync(s => s.Id == c.Id, ct);
        if (slot is null) return Errors.NotFound("Слот не найден.");
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsZone(slot.ZoneId)) return AdminScope.ForeignZone;
        if (await db.DeliverySlots.AnyAsync(s => s.Id != slot.Id && s.ZoneId == slot.ZoneId && s.Date == slot.Date && s.From == c.From, ct))
            return Errors.Conflict("Такой слот уже есть.", "slot_exists");
        // Время слота с заказами не меняем: клиентам уже назвали интервал.
        if (slot.Booked > 0 && (slot.From != c.From || slot.To != c.To))
            return Errors.Conflict("В слоте есть заказы: можно изменить только вместимость.", "slot_booked");
        try { slot.Update(c.From, c.To, c.Capacity); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        audit.Log("delivery.update_slot", "DeliverySlot", slot.Id.ToString(), after: c);
        await db.SaveChangesAsync(ct);
        return AdminSlotDto.Of(slot);
    }
}

public sealed record DeleteSlotCommand(Guid Id);

public sealed class DeleteSlotHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<DeleteSlotCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteSlotCommand c, CancellationToken ct)
    {
        var slot = await db.DeliverySlots.FirstOrDefaultAsync(s => s.Id == c.Id, ct);
        if (slot is null) return Errors.NotFound("Слот не найден.");
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsZone(slot.ZoneId)) return AdminScope.ForeignZone;
        if (slot.Booked > 0) return Errors.Conflict("В слоте есть заказы.", "slot_booked");
        db.DeliverySlots.Remove(slot);
        audit.Log("delivery.delete_slot", "DeliverySlot", slot.Id.ToString());
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
