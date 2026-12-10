using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Common;
using Shop.Domain.Delivery;

namespace Shop.Application.Features.Admin;

public sealed record ZoneDto(Guid Id, string Name, decimal Price, decimal? FreeFrom, decimal MinOrderAmount, bool ExpressEnabled, bool IsActive,
    IReadOnlyList<string> Districts, string? PolygonGeoJson = null)
{
    public static ZoneDto From(DeliveryZone z) => new(z.Id, z.Name, z.Price, z.FreeFrom, z.MinOrderAmount, z.ExpressEnabled, z.IsActive,
        z.Districts, z.PolygonGeoJson);
}

public sealed record ListZonesQuery;

public sealed class ListZonesHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<ListZonesQuery, IReadOnlyList<ZoneDto>>
{
    public async Task<Result<IReadOnlyList<ZoneDto>>> Handle(ListZonesQuery q, CancellationToken ct)
    {
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        var zones = db.DeliveryZones.AsNoTracking();
        if (scope.Zones.Count > 0) zones = zones.Where(z => scope.Zones.Contains(z.Id));
        var list = await zones.OrderBy(z => z.Name).ToListAsync(ct);
        return Result<IReadOnlyList<ZoneDto>>.Success(list.Select(ZoneDto.From).ToList());
    }
}

public sealed record CreateZoneCommand(string Name, decimal Price, decimal? FreeFrom, decimal MinOrderAmount, string? PolygonGeoJson,
    IReadOnlyList<string>? Districts = null, bool ExpressEnabled = false);

public sealed class CreateZoneHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<CreateZoneCommand, ZoneDto>
{
    public async Task<Result<ZoneDto>> Handle(CreateZoneCommand c, CancellationToken ct)
    {
        // Новая зона не входит ни в чью область.
        if ((await AdminScope.GetAsync(permissions, current, ct)).Zones.Count > 0) return AdminScope.ForeignZone;
        if (c.Price < 0 || c.MinOrderAmount < 0) return Errors.Validation("Цена и минимальная сумма не могут быть отрицательными.");
        try
        {
            var zone = DeliveryZone.Create(c.Name, c.Price, c.FreeFrom, c.MinOrderAmount, c.PolygonGeoJson, c.Districts);
            if (c.ExpressEnabled) zone.Update(zone.Name, zone.Price, zone.FreeFrom, zone.MinOrderAmount, zone.PolygonGeoJson, zone.Districts, true, true);
            db.DeliveryZones.Add(zone);
            audit.Log("delivery.create_zone", "DeliveryZone", zone.Id.ToString(), after: new { zone.Name, zone.Price });
            await db.SaveChangesAsync(ct);
            return ZoneDto.From(zone);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
    }
}

public sealed record SlotTemplate(TimeOnly From, TimeOnly To, int Capacity);

/// <summary>Создаёт слоты в зоне на период дат. Уже существующие слоты пропускаются.</summary>
public sealed record GenerateSlotsCommand(Guid ZoneId, DateOnly FromDate, DateOnly ToDate, IReadOnlyList<SlotTemplate> Templates);

public sealed record GeneratedSlotsDto(int Created, int Skipped);

public sealed class GenerateSlotsHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<GenerateSlotsCommand, GeneratedSlotsDto>
{
    public async Task<Result<GeneratedSlotsDto>> Handle(GenerateSlotsCommand c, CancellationToken ct)
    {
        if (!(await AdminScope.GetAsync(permissions, current, ct)).AllowsZone(c.ZoneId)) return AdminScope.ForeignZone;
        if (!await db.DeliveryZones.AnyAsync(z => z.Id == c.ZoneId, ct)) return Errors.NotFound("Зона не найдена.");
        if (c.ToDate < c.FromDate) return Errors.Validation("Конечная дата раньше начальной.");
        if (c.ToDate.DayNumber - c.FromDate.DayNumber > 62) return Errors.Validation("Можно создать слоты не более чем на 2 месяца за раз.");
        if (c.Templates is null || c.Templates.Count == 0) return Errors.Validation("Укажите хотя бы один интервал.");

        var existing = await db.DeliverySlots.AsNoTracking()
            .Where(s => s.ZoneId == c.ZoneId && s.Date >= c.FromDate && s.Date <= c.ToDate)
            .Select(s => new { s.Date, s.From }).ToListAsync(ct);
        var taken = existing.Select(e => (e.Date, e.From)).ToHashSet();

        int created = 0, skipped = 0;
        try
        {
            for (var d = c.FromDate; d <= c.ToDate; d = d.AddDays(1))
                foreach (var t in c.Templates)
                {
                    if (taken.Contains((d, t.From))) { skipped++; continue; }
                    db.DeliverySlots.Add(DeliverySlot.Create(c.ZoneId, d, t.From, t.To, t.Capacity));
                    created++;
                }
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        audit.Log("delivery.generate_slots", "DeliveryZone", c.ZoneId.ToString(), after: new { c.FromDate, c.ToDate, created });
        await db.SaveChangesAsync(ct);
        return new GeneratedSlotsDto(created, skipped);
    }
}

public sealed record SlotDto(Guid Id, Guid ZoneId, DateOnly Date, TimeOnly From, TimeOnly To, int FreePlaces);

/// <summary>Свободные слоты для покупателя (публичный запрос).</summary>
public sealed record ListFreeSlotsQuery(Guid? ZoneId, DateOnly? Date);

public sealed class ListFreeSlotsHandler(IAppDbContext db) : IHandler<ListFreeSlotsQuery, IReadOnlyList<SlotDto>>
{
    public async Task<Result<IReadOnlyList<SlotDto>>> Handle(ListFreeSlotsQuery q, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var query = db.DeliverySlots.AsNoTracking().Where(s => s.Date >= today && s.Booked < s.Capacity);

        var zoneId = q.ZoneId;
        if (zoneId is null)
            zoneId = await db.DeliveryZones.Where(z => z.IsActive).OrderBy(z => z.Name).Select(z => (Guid?)z.Id).FirstOrDefaultAsync(ct);
        if (zoneId is null) return Result<IReadOnlyList<SlotDto>>.Success([]);

        query = query.Where(s => s.ZoneId == zoneId);
        if (q.Date is { } date) query = query.Where(s => s.Date == date);

        var list = await query.OrderBy(s => s.Date).ThenBy(s => s.From).Take(200)
            .Select(s => new SlotDto(s.Id, s.ZoneId, s.Date, s.From, s.To, s.Capacity - s.Booked)).ToListAsync(ct);
        return Result<IReadOnlyList<SlotDto>>.Success(list);
    }
}
