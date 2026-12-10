using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;

namespace Shop.Application.Features.Admin;

public sealed record UploadProductImageCommand(Guid ProductId, byte[] Content);

public sealed class UploadProductImageHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
    IFileStorage files, IAuditLogger audit) : IHandler<UploadProductImageCommand, AdminProductDto>
{
    public const int MaxBytes = 5 * 1024 * 1024;
    public const int MaxImages = 10;

    public async Task<Result<AdminProductDto>> Handle(UploadProductImageCommand c, CancellationToken ct)
    {
        var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == c.ProductId, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(product.CategoryId)) return Errors.Forbidden("Товар вне вашей области доступа.");

        if (c.Content.Length > MaxBytes) return Errors.Validation("Файл слишком большой (максимум 5 МБ).", "image_too_large");
        if (ImageFormat.Detect(c.Content) is not { Extension: var extension }) return Errors.Validation("Нужна картинка в формате JPEG, PNG или WebP.", "image_bad_format");
        if (product.ImageUrls.Count >= MaxImages) return Errors.Conflict($"У товара уже {MaxImages} фото.", "too_many_images");

        var url = await files.SaveProductImageAsync(c.Content, extension, ct);
        product.Update(product.CategoryId, product.BrandId, product.Name, product.Description, [.. product.ImageUrls, url]);
        audit.Log("catalog.add_image", "Product", product.Id.ToString(), after: new { url });
        await db.SaveChangesAsync(ct);
        return await ProductMapper.ToDtoAsync(db, product, ct);
    }

}

public sealed record DeleteProductImageCommand(Guid ProductId, string? Url);

public sealed class DeleteProductImageHandler(IAppDbContext db, IPermissionService permissions, ICurrentUser current,
    IFileStorage files, IAuditLogger audit) : IHandler<DeleteProductImageCommand, AdminProductDto>
{
    public async Task<Result<AdminProductDto>> Handle(DeleteProductImageCommand c, CancellationToken ct)
    {
        var product = await db.Products.Include(p => p.Variants).FirstOrDefaultAsync(p => p.Id == c.ProductId, ct);
        if (product is null) return Errors.NotFound("Товар не найден.");
        var allowed = await Scope.AllowedCategoriesAsync(permissions, current, ct);
        if (allowed is not null && !allowed.Contains(product.CategoryId)) return Errors.Forbidden("Товар вне вашей области доступа.");
        if (c.Url is null || !product.ImageUrls.Contains(c.Url)) return Errors.NotFound("Такого фото у товара нет.");

        product.Update(product.CategoryId, product.BrandId, product.Name, product.Description, product.ImageUrls.Where(u => u != c.Url).ToList());
        audit.Log("catalog.delete_image", "Product", product.Id.ToString(), new { c.Url });
        await db.SaveChangesAsync(ct);
        // Тот же файл может использоваться другим товаром (вставили ссылку вручную) — тогда его не удаляем.
        var others = await db.Products.AsNoTracking().Where(p => p.Id != product.Id).Select(p => p.ImageUrls).ToListAsync(ct);
        if (!others.Any(list => list.Contains(c.Url))) files.DeleteProductImage(c.Url);
        return await ProductMapper.ToDtoAsync(db, product, ct);
    }
}
