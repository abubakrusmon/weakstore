using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Application.Features.Orders;
using Shop.Domain.Access;
using Shop.Domain.Delivery;
using Shop.Domain.Orders;

namespace Shop.Application.Features.Couriers;

// ================= Фото вручения =================

/// <param name="Url">Ссылка для скачивания (только для сотрудников, нужен токен).</param>
public sealed record DeliveryPhotoDto(Guid Id, Guid OrderId, Guid CourierId, string ContentType, int Size, DateTime CreatedAt, string? Url)
{
    public static DeliveryPhotoDto From(DeliveryPhoto p, bool withUrl) => new(p.Id, p.OrderId, p.CourierId, p.ContentType, p.Size, p.CreatedAt,
        withUrl ? $"/api/admin/orders/{p.OrderId}/photos/{p.Id}" : null);
}

public sealed record UploadDeliveryPhotoCommand(Guid OrderId, byte[] Content);

public sealed class UploadDeliveryPhotoHandler(IAppDbContext db, ICurrentUser current, IFileStorage files)
    : IHandler<UploadDeliveryPhotoCommand, DeliveryPhotoDto>
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxPerOrder = 5;
    private static readonly TimeSpan AfterFinish = TimeSpan.FromHours(24);

    public async Task<Result<DeliveryPhotoDto>> Handle(UploadDeliveryPhotoCommand c, CancellationToken ct)
    {
        var courier = await CourierRules.MeAsync(db, current, ct);
        if (courier is null) return Errors.Forbidden("Вы не курьер.");
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == c.OrderId && o.CourierId == courier.Id, ct);
        if (order is null) return Errors.NotFound("Заказ не найден.");

        var since = DateTime.UtcNow - AfterFinish;
        var allowed = order.Status switch
        {
            OrderStatus.PickedUp or OrderStatus.OnTheWay => true,
            OrderStatus.Delivered or OrderStatus.PartiallyDelivered => order.DeliveredAt >= since,
            OrderStatus.NotDelivered => await db.DeliveryAttempts.AnyAsync(a => a.OrderId == order.Id && a.CourierId == courier.Id && a.CreatedAt >= since, ct),
            _ => false
        };
        if (!allowed) return Errors.Conflict("Фото можно приложить, пока заказ у вас в работе, и в течение суток после.", "photo_not_allowed");

        if (c.Content.Length > MaxBytes) return Errors.Validation("Файл слишком большой (максимум 5 МБ).", "image_too_large");
        if (ImageFormat.Detect(c.Content) is not { } format) return Errors.Validation("Нужна картинка в формате JPEG, PNG или WebP.", "image_bad_format");
        if (await db.DeliveryPhotos.CountAsync(p => p.OrderId == order.Id, ct) >= MaxPerOrder)
            return Errors.Conflict($"К заказу уже приложено {MaxPerOrder} фото.", "too_many_images");

        var key = await files.SaveDeliveryPhotoAsync(c.Content, format.Extension, ct);
        var photo = DeliveryPhoto.Create(order.Id, courier.Id, key, format.ContentType, c.Content.Length);
        db.DeliveryPhotos.Add(photo);
        await db.SaveChangesAsync(ct);
        return DeliveryPhotoDto.From(photo, false);
    }
}

public sealed record ListDeliveryPhotosQuery(Guid OrderId);

public sealed class ListDeliveryPhotosHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current)
    : IHandler<ListDeliveryPhotosQuery, IReadOnlyList<DeliveryPhotoDto>>
{
    public async Task<Result<IReadOnlyList<DeliveryPhotoDto>>> Handle(ListDeliveryPhotosQuery q, CancellationToken ct)
    {
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, q.OrderId, ct);
        if (order is null) return error!;
        var photos = await db.DeliveryPhotos.AsNoTracking().Where(p => p.OrderId == order.Id).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        return Result<IReadOnlyList<DeliveryPhotoDto>>.Success(photos.Select(p => DeliveryPhotoDto.From(p, true)).ToList());
    }
}

public sealed record DeliveryPhotoFile(byte[] Content, string ContentType);
public sealed record GetDeliveryPhotoQuery(Guid OrderId, Guid PhotoId);

public sealed class GetDeliveryPhotoHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current, IFileStorage files)
    : IHandler<GetDeliveryPhotoQuery, DeliveryPhotoFile>
{
    public async Task<Result<DeliveryPhotoFile>> Handle(GetDeliveryPhotoQuery q, CancellationToken ct)
    {
        var (order, error) = await OrderAccess.LoadAsync(db, permissions, current, q.OrderId, ct);
        if (order is null) return error!;
        // На снимке могут быть лицо, дверь квартиры и подпись — это персональные данные.
        var snapshot = current.UserId is { } id ? await permissions.GetAsync(id, ct) : null;
        if (snapshot is null || !snapshot.Has(Permissions.Customers.ViewPersonalData))
            return Errors.Forbidden("Нужно право на просмотр персональных данных.", "personal_data_forbidden");

        var photo = await db.DeliveryPhotos.AsNoTracking().FirstOrDefaultAsync(p => p.Id == q.PhotoId && p.OrderId == order.Id, ct);
        var content = photo is null ? null : await files.ReadDeliveryPhotoAsync(photo.FileKey, ct);
        return content is null ? Errors.NotFound("Фото не найдено.") : new DeliveryPhotoFile(content, photo!.ContentType);
    }
}
