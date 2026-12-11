using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Access;
using Shop.Domain.Catalog;
using Shop.Domain.Users;

namespace Shop.Application.Features.Catalog;

/// <param name="SessionId">Случайный идентификатор сессии; в базе остаётся только его хеш.</param>
public sealed record RecordProductViewCommand(Guid ProductId, string SessionId);

public sealed class RecordProductViewHandler(IAppDbContext db, ICurrentUser current) : IHandler<RecordProductViewCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RecordProductViewCommand c, CancellationToken ct)
    {
        // Считаются только покупатели: сотрудники, открывающие карточки по работе, портили бы конверсию.
        if (current.Type is { } type && type != UserType.Customer) return Unit.Value;

        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(c.SessionId)))[..32];
        var day = StoreTime.Today;
        var view = await db.ProductViews.FirstOrDefaultAsync(v => v.ProductId == c.ProductId && v.SessionKey == key && v.Day == day, ct);
        if (view is null) db.ProductViews.Add(ProductView.Create(c.ProductId, key, day));
        else view.Register();
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
