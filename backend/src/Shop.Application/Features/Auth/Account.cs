using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Orders;
using Shop.Domain.Users;

namespace Shop.Application.Features.Auth;

// ---------- Профиль покупателя ----------

public sealed record UpdateProfileCommand(string Name, string? Email);

public sealed class UpdateProfileHandler(IAppDbContext db, ICurrentUser current) : IHandler<UpdateProfileCommand, UserDto>
{
    public async Task<Result<UserDto>> Handle(UpdateProfileCommand r, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        if (string.IsNullOrWhiteSpace(r.Name)) return Errors.Validation("Укажите имя.");

        var email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim().ToLowerInvariant();
        if (email is not null && !email.Contains('@')) return Errors.Validation("Некорректный email.");

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return Errors.Unauthorized();
        if (email is not null && await db.Users.AnyAsync(u => u.Email == email && u.Id != id, ct))
            return Errors.Conflict("Этот email уже занят.");

        if (string.IsNullOrWhiteSpace(email) && string.IsNullOrWhiteSpace(user.Phone))
            return Errors.Validation("Нужно оставить email или телефон.");

        user.ChangeEmailAndName(r.Name, email);
        await db.SaveChangesAsync(ct);
        return AuthHelper.ToDto(user);
    }
}

// ---------- Адреса ----------

public sealed record AddressDto(Guid Id, string Text, double? Lat, double? Lng, string? Entrance, string? Floor,
    string? Apartment, string? Intercom, string? Comment, bool IsDefault);

internal static class AddressMapper
{
    public const int MaxPerUser = 20;

    public static AddressDto ToDto(Address a) =>
        new(a.Id, a.Text, a.Lat, a.Lng, a.Entrance, a.Floor, a.Apartment, a.Intercom, a.Comment, a.IsDefault);
}

public sealed record ListAddressesQuery;

public sealed class ListAddressesHandler(IAppDbContext db, ICurrentUser current) : IHandler<ListAddressesQuery, IReadOnlyList<AddressDto>>
{
    public async Task<Result<IReadOnlyList<AddressDto>>> Handle(ListAddressesQuery q, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var list = await db.Addresses.AsNoTracking().Where(a => a.UserId == id)
            .OrderByDescending(a => a.IsDefault).ToListAsync(ct);
        return list.Select(AddressMapper.ToDto).ToList();
    }
}

public sealed record AddressInput(string Text, double? Lat, double? Lng, string? Entrance, string? Floor,
    string? Apartment, string? Intercom, string? Comment, bool IsDefault = false);

public sealed record CreateAddressCommand(AddressInput Address);

public sealed class CreateAddressHandler(IAppDbContext db, ICurrentUser current) : IHandler<CreateAddressCommand, AddressDto>
{
    public async Task<Result<AddressDto>> Handle(CreateAddressCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var a = c.Address;
        if (string.IsNullOrWhiteSpace(a.Text)) return Errors.Validation("Укажите адрес.");

        var existing = await db.Addresses.Where(x => x.UserId == id).ToListAsync(ct);
        if (existing.Count >= AddressMapper.MaxPerUser) return Errors.Validation($"Можно сохранить не более {AddressMapper.MaxPerUser} адресов.", "too_many_addresses");

        var makeDefault = a.IsDefault || existing.Count == 0;
        if (makeDefault) foreach (var x in existing) x.SetDefault(false);

        var address = Address.Create(id, a.Text, a.Lat, a.Lng, a.Entrance, a.Floor, a.Apartment, a.Intercom, a.Comment, makeDefault);
        db.Addresses.Add(address);
        await db.SaveChangesAsync(ct);
        return AddressMapper.ToDto(address);
    }
}

public sealed record UpdateAddressCommand(Guid Id, AddressInput Address);

public sealed class UpdateAddressHandler(IAppDbContext db, ICurrentUser current) : IHandler<UpdateAddressCommand, AddressDto>
{
    public async Task<Result<AddressDto>> Handle(UpdateAddressCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var a = c.Address;
        if (string.IsNullOrWhiteSpace(a.Text)) return Errors.Validation("Укажите адрес.");

        var all = await db.Addresses.Where(x => x.UserId == id).ToListAsync(ct);
        var address = all.FirstOrDefault(x => x.Id == c.Id);
        if (address is null) return Errors.NotFound("Адрес не найден.");

        address.Update(a.Text, a.Lat, a.Lng, a.Entrance, a.Floor, a.Apartment, a.Intercom, a.Comment);
        if (a.IsDefault)
        {
            foreach (var x in all) x.SetDefault(x.Id == address.Id);
        }
        await db.SaveChangesAsync(ct);
        return AddressMapper.ToDto(address);
    }
}

public sealed record SetDefaultAddressCommand(Guid Id);

public sealed class SetDefaultAddressHandler(IAppDbContext db, ICurrentUser current) : IHandler<SetDefaultAddressCommand, Unit>
{
    public async Task<Result<Unit>> Handle(SetDefaultAddressCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var all = await db.Addresses.Where(x => x.UserId == id).ToListAsync(ct);
        if (all.All(x => x.Id != c.Id)) return Errors.NotFound("Адрес не найден.");
        foreach (var x in all) x.SetDefault(x.Id == c.Id);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record DeleteAddressCommand(Guid Id);

public sealed class DeleteAddressHandler(IAppDbContext db, ICurrentUser current) : IHandler<DeleteAddressCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteAddressCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var all = await db.Addresses.Where(x => x.UserId == id).ToListAsync(ct);
        var address = all.FirstOrDefault(x => x.Id == c.Id);
        if (address is null) return Errors.NotFound("Адрес не найден.");

        db.Addresses.Remove(address);
        if (address.IsDefault) all.FirstOrDefault(x => x.Id != address.Id)?.SetDefault(true);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

// ---------- Удаление аккаунта ----------

public sealed record DeleteAccountCommand(string? Password);

public sealed class DeleteAccountHandler(IAppDbContext db, ICurrentUser current, IPasswordHasher hasher) : IHandler<DeleteAccountCommand, Unit>
{
    private static readonly OrderStatus[] Finished =
        [OrderStatus.Delivered, OrderStatus.PartiallyDelivered, OrderStatus.NotDelivered, OrderStatus.Cancelled, OrderStatus.Returned];

    public async Task<Result<Unit>> Handle(DeleteAccountCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } id) return Errors.Unauthorized();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == id && u.DeletedAt == null, ct);
        if (user is null) return Errors.Unauthorized();
        if (user.Type != UserType.Customer) return Errors.Forbidden("Учётные записи сотрудников удаляет супер-админ.");

        if (user.HasPassword && !hasher.Verify(c.Password ?? "", user.PasswordHash))
            return Errors.Validation("Неверный пароль.", "bad_password");

        if (await db.Orders.AnyAsync(o => o.UserId == id && !Finished.Contains(o.Status), ct))
            return Errors.Conflict("Есть незавершённые заказы. Дождитесь их завершения или отмените.", "active_orders");

        user.Anonymize();

        db.Addresses.RemoveRange(await db.Addresses.Where(a => a.UserId == id).ToListAsync(ct));
        db.Carts.RemoveRange(await db.Carts.Where(x => x.UserId == id).ToListAsync(ct));
        AuthHelper.RevokeAll(await db.RefreshTokens.Where(t => t.UserId == id && t.RevokedAt == null).ToListAsync(ct));

        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
