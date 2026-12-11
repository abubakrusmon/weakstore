using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Admin;

public sealed record CustomerDto(Guid Id, string Name, string? Phone, string? Email, bool IsBlocked,
    DateTime CreatedAt, DateTime? LastLoginAt, int OrdersCount, decimal TotalSpent);
public sealed record CustomerAddressDto(Guid Id, string Text, bool IsDefault);
public sealed record CustomerOrderDto(Guid Id, long Number, OrderStatus Status, decimal Total, DateTime CreatedAt);
public sealed record CustomerDetailsDto(CustomerDto Customer, bool Masked, IReadOnlyList<CustomerAddressDto> Addresses,
    IReadOnlyList<CustomerOrderDto> Orders);

internal static class CustomerViews
{
    public static async Task<List<CustomerDto>> ToDtosAsync(IAppDbContext db, IReadOnlyList<Domain.Users.User> users, bool mask, AdminScope scope, CancellationToken ct)
    {
        var ids = users.Select(u => u.Id).ToList();
        var orders = await db.Orders.AsNoTracking().VisibleTo(db, scope).Where(o => ids.Contains(o.UserId))
            .Select(o => new { o.Id, o.UserId, o.Status, o.Total, o.RefundedAmount }).ToListAsync(ct);
        // Сумма покупок — деньги: в неё входят только заказы, целиком лежащие в области админа.
        var whole = scope.LimitsItems()
            ? (await db.Orders.AsNoTracking().VisibleTo(db, scope, whole: true).Where(o => ids.Contains(o.UserId)).Select(o => o.Id).ToListAsync(ct)).ToHashSet()
            : null;
        return users.Select(u =>
        {
            var mine = orders.Where(o => o.UserId == u.Id).ToList();
            return new CustomerDto(u.Id, u.Name,
                mask && u.Phone != null ? PersonalData.MaskPhone(u.Phone) : u.Phone,
                mask && u.Email != null ? PersonalData.MaskEmail(u.Email) : u.Email,
                u.IsBlocked, u.CreatedAt, u.LastLoginAt, mine.Count,
                mine.Where(o => o.Status is OrderStatus.Delivered or OrderStatus.PartiallyDelivered && (whole is null || whole.Contains(o.Id)))
                    .Sum(o => o.Total - o.RefundedAmount));
        }).ToList();
    }
}

public sealed record ListCustomersQuery(string? Search, bool? Blocked, int Page = 1, int PageSize = 30);

public sealed class ListCustomersHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<ListCustomersQuery, PagedResult<CustomerDto>>
{
    public async Task<Result<PagedResult<CustomerDto>>> Handle(ListCustomersQuery q, CancellationToken ct)
    {
        var page = Math.Max(1, q.Page);
        var size = Math.Clamp(q.PageSize, 1, 100);
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);

        var query = db.Users.AsNoTracking().Where(u => u.Type == UserType.Customer && u.DeletedAt == null);
        if (q.Blocked is { } blocked) query = query.Where(u => u.IsBlocked == blocked);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var s = q.Search.Trim().ToLower();
            // Без права на персональные данные поиск только по имени: иначе номер можно подобрать по частям.
            query = mask
                ? query.Where(u => u.Name.ToLower().Contains(s))
                : query.Where(u => u.Name.ToLower().Contains(s) || (u.Email != null && u.Email.Contains(s)) || (u.Phone != null && u.Phone.Contains(s)));
        }

        var total = await query.CountAsync(ct);
        var users = await query.OrderByDescending(u => u.CreatedAt).Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new PagedResult<CustomerDto>(await CustomerViews.ToDtosAsync(db, users, mask, await AdminScope.GetAsync(permissions, current, ct), ct), total, page, size);
    }
}

public sealed record GetCustomerQuery(Guid Id);

public sealed class GetCustomerHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<GetCustomerQuery, CustomerDetailsDto>
{
    public async Task<Result<CustomerDetailsDto>> Handle(GetCustomerQuery q, CancellationToken ct)
    {
        var (mask, _) = await OrderScope.GetAsync(permissions, current, ct);
        var scope = await AdminScope.GetAsync(permissions, current, ct);
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == q.Id && u.Type == UserType.Customer && u.DeletedAt == null, ct);
        if (user is null) return Errors.NotFound("Покупатель не найден.");

        var addresses = await db.Addresses.AsNoTracking().Where(a => a.UserId == user.Id).OrderByDescending(a => a.IsDefault).ToListAsync(ct);
        var query = db.Orders.AsNoTracking().VisibleTo(db, scope).Where(o => o.UserId == user.Id);
        var orders = await query.OrderByDescending(o => o.CreatedAt).Take(50)
            .Select(o => new CustomerOrderDto(o.Id, o.Number, o.Status, o.Total, o.CreatedAt)).ToListAsync(ct);

        return new CustomerDetailsDto((await CustomerViews.ToDtosAsync(db, [user], mask, scope, ct))[0], mask,
            addresses.Select(a => new CustomerAddressDto(a.Id, mask ? PersonalData.MaskAddress(a.Text) : a.Text, a.IsDefault)).ToList(),
            orders);
    }
}

public sealed record BlockCustomerCommand(Guid Id, bool Block);

public sealed class BlockCustomerHandler(IAppDbContext db, IPermissionService permissions, IAuditLogger audit)
    : IHandler<BlockCustomerCommand, Unit>
{
    public async Task<Result<Unit>> Handle(BlockCustomerCommand c, CancellationToken ct)
    {
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == c.Id && u.Type == UserType.Customer && u.DeletedAt == null, ct);
        if (user is null) return Errors.NotFound("Покупатель не найден.");

        if (c.Block)
        {
            user.Block();
            foreach (var t in await db.RefreshTokens.Where(t => t.UserId == user.Id && t.RevokedAt == null).ToListAsync(ct)) t.Revoke();
        }
        else user.Unblock();

        audit.Log(c.Block ? "customers.block" : "customers.unblock", "User", user.Id.ToString());
        await db.SaveChangesAsync(ct);
        permissions.Invalidate(user.Id);
        return Unit.Value;
    }
}
