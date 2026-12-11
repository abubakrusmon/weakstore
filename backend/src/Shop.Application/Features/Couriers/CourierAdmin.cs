using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Common;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;
using Shop.Domain.Settings;
using Shop.Domain.Users;

namespace Shop.Application.Features.Couriers;

// ================= Управление курьерами (админ) =================

public sealed record CourierAdminDto(
    Guid Id, string Name, string? Phone, string? Email, bool IsBlocked, TransportType Transport, CourierStatus Status,
    IReadOnlyList<Guid> ZoneIds, double? Lat, double? Lng, DateTime? LocationUpdatedAt, decimal Rating,
    double? LocationAccuracy, bool LocationSuspicious)
{
    public static CourierAdminDto From(User u, Courier c) => new(u.Id, u.Name, u.Phone, u.Email, u.IsBlocked, c.Transport, c.Status,
        c.ZoneIds, c.CurrentLat, c.CurrentLng, c.LocationUpdatedAt, c.Rating, c.LocationAccuracy, c.LocationSuspicious);
}

public sealed record ListCouriersQuery;

public sealed class ListCouriersHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<ListCouriersQuery, IReadOnlyList<CourierAdminDto>>
{
    public async Task<Result<IReadOnlyList<CourierAdminDto>>> Handle(ListCouriersQuery q, CancellationToken ct)
    {
        var rows = await (from c in db.Couriers.AsNoTracking()
                          join u in db.Users.AsNoTracking() on c.Id equals u.Id
                          where u.DeletedAt == null
                          orderby u.Name
                          select new { c, u }).ToListAsync(ct);
        var zones = (await AdminScope.GetAsync(permissions, current, ct)).Zones;
        return Result<IReadOnlyList<CourierAdminDto>>.Success(rows.Where(r => CourierScope.CanSee(zones, r.c))
            .Select(r => CourierAdminDto.From(r.u, r.c)).ToList());
    }
}

public sealed record CreateCourierCommand(string Name, string Phone, string? Email, TransportType Transport, IReadOnlyList<Guid>? ZoneIds);
public sealed record CreatedCourierDto(CourierAdminDto Courier, string TemporaryPassword);

public sealed class CreateCourierHandler(IAppDbContext db, ICurrentUser current, IPasswordHasher hasher, IAuditLogger audit,
    IPermissionService permissions)
    : IHandler<CreateCourierCommand, CreatedCourierDto>
{
    public async Task<Result<CreatedCourierDto>> Handle(CreateCourierCommand c, CancellationToken ct)
    {
        var adminZones = (await AdminScope.GetAsync(permissions, current, ct)).Zones;
        if (!CourierScope.CanManage(adminZones, new Courier { ZoneIds = c.ZoneIds?.ToList() ?? [] })) return CourierScope.OutOfZone;
        if (string.IsNullOrWhiteSpace(c.Phone)) return Errors.Validation("Укажите телефон курьера.");
        var phone = PhoneNormalizer.Normalize(c.Phone);
        if (phone is null) return Errors.Validation("Некорректный номер телефона.");
        if (await db.Users.AnyAsync(u => u.Phone == phone, ct)) return Errors.Conflict("Пользователь с таким телефоном уже есть.");

        var password = SuperAdmin.AdminPasswords.Generate();
        User user;
        try { user = User.Create(UserType.Courier, c.Name, c.Email, phone, hasher.Hash(password), current.UserId, mustChangePassword: true); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        db.Users.Add(user);
        var courier = new Courier { Id = user.Id, Transport = c.Transport, ZoneIds = c.ZoneIds?.ToList() ?? [] };
        db.Couriers.Add(courier);
        audit.Log("couriers.create", "User", user.Id.ToString(), after: new { user.Name, user.Phone });
        await db.SaveChangesAsync(ct);

        return new CreatedCourierDto(CourierAdminDto.From(user, courier), password);
    }
}

public sealed record UpdateCourierCommand(Guid Id, string Name, string Phone, string? Email, TransportType Transport, IReadOnlyList<Guid>? ZoneIds);

public sealed class UpdateCourierHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<UpdateCourierCommand, CourierAdminDto>
{
    public async Task<Result<CourierAdminDto>> Handle(UpdateCourierCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.Type == UserType.Courier && u.DeletedAt == null, ct);
        var courier = await db.Couriers.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        if (user is null || courier is null) return Errors.NotFound("Курьер не найден.");
        var adminZones = (await AdminScope.GetAsync(permissions, current, ct)).Zones;
        // Нельзя ни трогать чужого курьера, ни увести своего в чужую зону.
        if (!CourierScope.CanManage(adminZones, courier) || !CourierScope.CanManage(adminZones, new Courier { ZoneIds = c.ZoneIds?.ToList() ?? [] }))
            return CourierScope.OutOfZone;

        var phone = PhoneNormalizer.Normalize(c.Phone);
        if (phone is null) return Errors.Validation("Некорректный номер телефона.");
        var email = c.Email?.Trim().ToLowerInvariant();
        if (await db.Users.AnyAsync(u => u.Id != c.Id && (u.Phone == phone || (email != null && email != "" && u.Email == email)), ct))
            return Errors.Conflict("Телефон или email уже используется.");
        if (!Enum.IsDefined(c.Transport)) return Errors.Validation("Неизвестный тип транспорта.", "bad_transport");

        try { user.UpdateProfile(c.Name, c.Email, phone); }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }
        courier.Transport = c.Transport;
        courier.ZoneIds = c.ZoneIds?.ToList() ?? [];
        audit.Log("couriers.update", "User", user.Id.ToString(), after: new { user.Name, courier.Transport, courier.ZoneIds });
        await db.SaveChangesAsync(ct);
        return CourierAdminDto.From(user, courier);
    }
}

public sealed record BlockCourierCommand(Guid Id, bool Block);

public sealed class BlockCourierHandler(IAppDbContext db, IPermissionService permissions, IAuditLogger audit, ICurrentUser current) : IHandler<BlockCourierCommand, Unit>
{
    public async Task<Result<Unit>> Handle(BlockCourierCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.Type == UserType.Courier && u.DeletedAt == null, ct);
        if (user is null) return Errors.NotFound("Курьер не найден.");
        var profile = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        var adminZones = (await AdminScope.GetAsync(permissions, current, ct)).Zones;
        if (!CourierScope.CanManage(adminZones, profile ?? new Courier())) return CourierScope.OutOfZone;

        if (c.Block)
        {
            if (await db.Orders.AnyAsync(o => o.CourierId == c.Id && CourierRules.InProgress.Contains(o.Status), ct))
                return Errors.Conflict("У курьера есть активные заказы. Сначала переназначьте их.", "active_orders");
            user.Block();
            var tokens = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct);
            foreach (var t in tokens) t.Revoke();
            var courier = await db.Couriers.FirstOrDefaultAsync(x => x.Id == c.Id, ct);
            if (courier is not null) courier.Status = CourierStatus.OffShift;
        }
        else user.Unblock();

        permissions.Invalidate(user.Id);
        audit.Log(c.Block ? "couriers.block" : "couriers.unblock", "User", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

/// <summary>Новый временный пароль курьера. Старый узнать нельзя: хранится только хеш.</summary>
public sealed record ResetCourierPasswordCommand(Guid Id);
public sealed record CourierPasswordDto(string TemporaryPassword);

public sealed class ResetCourierPasswordHandler(IAppDbContext db, IPasswordHasher hasher, IPermissionService permissions, IAuditLogger audit,
    ICurrentUser current) : IHandler<ResetCourierPasswordCommand, CourierPasswordDto>
{
    public async Task<Result<CourierPasswordDto>> Handle(ResetCourierPasswordCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.Type == UserType.Courier && u.DeletedAt == null, ct);
        if (user is null) return Errors.NotFound("Курьер не найден.");
        var profile = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.Id, ct);
        var adminZones = (await AdminScope.GetAsync(permissions, current, ct)).Zones;
        if (!CourierScope.CanManage(adminZones, profile ?? new Courier())) return CourierScope.OutOfZone;

        var password = SuperAdmin.AdminPasswords.Generate();
        user.SetPassword(hasher.Hash(password), mustChange: true);
        // Со старым паролем могли войти на чужом телефоне: завершаем все сессии.
        var tokens = await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct);
        foreach (var t in tokens) t.Revoke();
        permissions.Invalidate(user.Id);
        audit.Log("couriers.reset_password", "User", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        return new CourierPasswordDto(password);
    }
}

// ---------- Диспетчерская ----------

public sealed record DispatchOrderDto(Guid Id, long Number, OrderStatus Status, string? AddressText, double? Lat, double? Lng,
    DateTime? DueAt, DateTime? AcceptedAt, Guid? ZoneId, decimal Total);
public sealed record LiveCourierDto(Guid Id, string Name, string? Phone, TransportType Transport, CourierStatus Status,
    double? Lat, double? Lng, DateTime? LocationUpdatedAt, IReadOnlyList<DispatchOrderDto> Orders,
    double? LocationAccuracy, bool LocationSuspicious);
public sealed record LiveDispatchDto(IReadOnlyList<LiveCourierDto> Couriers, IReadOnlyList<DispatchOrderDto> Unassigned);

public sealed record LiveCouriersQuery;

public sealed class LiveCouriersHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<LiveCouriersQuery, LiveDispatchDto>
{
    public async Task<Result<LiveDispatchDto>> Handle(LiveCouriersQuery q, CancellationToken ct)
    {
        var (mask, zones) = await OrderScope.GetAsync(permissions, current, ct);

        var couriers = await (from c in db.Couriers.AsNoTracking()
                              join u in db.Users.AsNoTracking() on c.Id equals u.Id
                              where u.DeletedAt == null && !u.IsBlocked && c.Status != CourierStatus.OffShift
                              orderby u.Name
                              select new { c, u }).ToListAsync(ct);
        couriers = couriers.Where(x => CourierScope.CanSee(zones, x.c)).ToList();

        var query = db.Orders.AsNoTracking().Where(o => o.DeliveryType == DeliveryType.Courier
            && (o.Status == OrderStatus.ReadyForDelivery || CourierRules.InProgress.Contains(o.Status)))
            .VisibleTo(db, await AdminScope.GetAsync(permissions, current, ct));
        var orders = await query.OrderBy(o => o.DueAt ?? o.CreatedAt).Take(500).ToListAsync(ct);

        DispatchOrderDto Map(Order o) => new(o.Id, o.Number, o.Status, mask ? PersonalData.MaskAddress(o.AddressText) : o.AddressText,
            mask ? null : o.Lat, mask ? null : o.Lng, o.DueAt, o.CourierAcceptedAt, o.DeliveryZoneId, o.Total);

        return new LiveDispatchDto(
            couriers.Select(x => new LiveCourierDto(x.c.Id, x.u.Name, mask ? PersonalData.MaskPhone(x.u.Phone) : x.u.Phone,
                x.c.Transport, x.c.Status, x.c.CurrentLat, x.c.CurrentLng, x.c.LocationUpdatedAt,
                orders.Where(o => o.CourierId == x.c.Id && o.Status != OrderStatus.ReadyForDelivery).Select(Map).ToList(),
                x.c.LocationAccuracy, x.c.LocationSuspicious)).ToList(),
            orders.Where(o => o.Status == OrderStatus.ReadyForDelivery).Select(Map).ToList());
    }
}

// ---------- История геопозиции ----------

public sealed record CourierLocationDto(double Lat, double Lng, double? Accuracy, DateTime At, bool Suspicious, string? Reason);

public sealed record CourierLocationsQuery(Guid Id, DateTime? From, DateTime? To, bool OnlySuspicious);

/// <summary>Точки за период (по умолчанию за последние сутки), новые сверху, не больше 1000.</summary>
public sealed class CourierLocationsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions)
    : IHandler<CourierLocationsQuery, IReadOnlyList<CourierLocationDto>>
{
    public async Task<Result<IReadOnlyList<CourierLocationDto>>> Handle(CourierLocationsQuery q, CancellationToken ct)
    {
        var courier = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == q.Id, ct);
        if (courier is null) return Errors.NotFound("Курьер не найден.");
        if (!CourierScope.CanSee((await AdminScope.GetAsync(permissions, current, ct)).Zones, courier)) return CourierScope.OutOfZone;

        var to = q.To ?? DateTime.UtcNow;
        var from = q.From ?? to.AddDays(-1);
        if (to < from) return Errors.Validation("Конец периода раньше начала.", "bad_range");
        var query = db.CourierLocations.AsNoTracking().Where(p => p.CourierId == q.Id && p.At >= from && p.At <= to);
        if (q.OnlySuspicious) query = query.Where(p => p.IsSuspicious);
        var rows = await query.OrderByDescending(p => p.At).Take(1000)
            .Select(p => new CourierLocationDto(p.Lat, p.Lng, p.AccuracyMeters, p.At, p.IsSuspicious, p.Reason)).ToListAsync(ct);
        return Result<IReadOnlyList<CourierLocationDto>>.Success(rows);
    }
}

// ---------- Тарифы, статистика, приём наличных ----------

public sealed record TariffsDto(decimal RatePerOrder, decimal RatePerFailed);
public sealed record GetTariffsQuery;

public sealed class GetTariffsHandler(IAppDbContext db) : IHandler<GetTariffsQuery, TariffsDto>
{
    public async Task<Result<TariffsDto>> Handle(GetTariffsQuery q, CancellationToken ct) => new TariffsDto(
        await db.NumberAsync(SettingKeys.CourierRatePerOrder, ct), await db.NumberAsync(SettingKeys.CourierRatePerFailed, ct));
}

public sealed record SetTariffsCommand(decimal RatePerOrder, decimal RatePerFailed);

public sealed class SetTariffsHandler(IAppDbContext db, ICurrentUser current, IAuditLogger audit) : IHandler<SetTariffsCommand, TariffsDto>
{
    public async Task<Result<TariffsDto>> Handle(SetTariffsCommand c, CancellationToken ct)
    {
        if (c.RatePerOrder is < 0 or > 10000 || c.RatePerFailed is < 0 or > 10000) return Errors.Validation("Ставка — от 0 до 10000 сомони.");
        await SettingsWriter.SetAsync(db, SettingKeys.CourierRatePerOrder, c.RatePerOrder.ToString(System.Globalization.CultureInfo.InvariantCulture), current.UserId, ct);
        await SettingsWriter.SetAsync(db, SettingKeys.CourierRatePerFailed, c.RatePerFailed.ToString(System.Globalization.CultureInfo.InvariantCulture), current.UserId, ct);
        audit.Log("couriers.set_tariffs", "AppSetting", "couriers", after: c);
        await db.SaveChangesAsync(ct);
        return new TariffsDto(c.RatePerOrder, c.RatePerFailed);
    }
}

internal static class SettingsWriter
{
    public static async Task SetAsync(IAppDbContext db, string key, string value, Guid? by, CancellationToken ct)
    {
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == key, ct);
        if (row is null) db.Settings.Add(row = new AppSetting { Key = key });
        row.Value = value;
        row.UpdatedAt = DateTime.UtcNow;
        row.UpdatedBy = by;
    }
}

public sealed record AdminCourierStatsQuery(Guid Id, DateTime? From, DateTime? To);

public sealed class AdminCourierStatsHandler(IAppDbContext db, ICurrentUser current, IPermissionService permissions) : IHandler<AdminCourierStatsQuery, CourierStatsDto>
{
    public async Task<Result<CourierStatsDto>> Handle(AdminCourierStatsQuery q, CancellationToken ct)
    {
        var courier = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == q.Id, ct);
        if (courier is null) return Errors.NotFound("Курьер не найден.");
        if (!CourierScope.CanManage((await AdminScope.GetAsync(permissions, current, ct)).Zones, courier)) return CourierScope.OutOfZone;
        return await CourierStatistics.BuildAsync(db, courier, q.From, q.To, ct);
    }
}

public sealed record CashHandoverCommand(Guid CourierId, decimal Amount);
public sealed record CashHandoverDto(decimal Accepted, decimal CashToHandOver);

/// <summary>Приём наличных у курьера: сумма гасит долги по сменам, начиная с самой старой.</summary>
public sealed class CashHandoverHandler(IAppDbContext db, IAuditLogger audit, ICurrentUser current, IPermissionService permissions) : IHandler<CashHandoverCommand, CashHandoverDto>
{
    public async Task<Result<CashHandoverDto>> Handle(CashHandoverCommand c, CancellationToken ct)
    {
        var courier = await db.Couriers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == c.CourierId, ct);
        if (courier is null) return Errors.NotFound("Курьер не найден.");
        if (!CourierScope.CanManage((await AdminScope.GetAsync(permissions, current, ct)).Zones, courier)) return CourierScope.OutOfZone;
        var amount = Math.Round(c.Amount, 2);
        if (amount <= 0) return Errors.Validation("Сумма должна быть больше нуля.");

        var shifts = await db.CourierShifts.Where(s => s.CourierId == c.CourierId && s.CashCollected > s.CashHandedOver)
            .OrderBy(s => s.StartedAt).ToListAsync(ct);
        var outstanding = await CourierRules.CashToHandOverAsync(db, c.CourierId, ct);
        if (amount > outstanding) return Errors.Conflict($"К сдаче только {outstanding:0.##} сомони.", "amount_too_large");

        var left = amount;
        foreach (var shift in shifts)
        {
            if (left <= 0) break;
            var part = Math.Min(left, shift.CashCollected - shift.CashHandedOver);
            shift.HandOver(part);
            left -= part;
        }
        audit.Log("couriers.cash_handover", "User", c.CourierId.ToString(), after: new { Amount = amount });
        await db.SaveChangesAsync(ct);
        return new CashHandoverDto(amount, outstanding - amount);
    }
}
