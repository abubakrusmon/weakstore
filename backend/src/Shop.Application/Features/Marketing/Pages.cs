using Microsoft.EntityFrameworkCore;
using Shop.Application.Common;
using Shop.Domain.Common;
using Shop.Domain.Content;

namespace Shop.Application.Features.Marketing;

// ================= Статические страницы =================

public sealed record PageDto(Guid Id, string Slug, string Title, string Body, bool IsPublished, DateTime UpdatedAt)
{
    public static PageDto From(StaticPage p) => new(p.Id, p.Slug, p.Title, p.Body, p.IsPublished, p.UpdatedAt);
}

public sealed record PageListItemDto(Guid Id, string Slug, string Title, bool IsPublished, DateTime UpdatedAt);
public sealed record StorePageLinkDto(string Slug, string Title);
public sealed record StorePageDto(string Slug, string Title, string Body, DateTime UpdatedAt);

public sealed record ListPagesQuery;

public sealed class ListPagesHandler(IAppDbContext db) : IHandler<ListPagesQuery, IReadOnlyList<PageListItemDto>>
{
    public async Task<Result<IReadOnlyList<PageListItemDto>>> Handle(ListPagesQuery q, CancellationToken ct) =>
        Result<IReadOnlyList<PageListItemDto>>.Success(await db.Pages.AsNoTracking().OrderBy(p => p.Title)
            .Select(p => new PageListItemDto(p.Id, p.Slug, p.Title, p.IsPublished, p.UpdatedAt)).ToListAsync(ct));
}

public sealed record GetPageQuery(Guid Id);

public sealed class GetPageHandler(IAppDbContext db) : IHandler<GetPageQuery, PageDto>
{
    public async Task<Result<PageDto>> Handle(GetPageQuery q, CancellationToken ct)
    {
        var page = await db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.Id == q.Id, ct);
        return page is null ? Errors.NotFound("Страница не найдена.") : PageDto.From(page);
    }
}

/// <param name="Id">null — новая страница.</param>
public sealed record SavePageCommand(Guid? Id, string Slug, string Title, string Body, bool IsPublished);

public sealed class SavePageHandler(IAppDbContext db, ICurrentUser current, IAuditLogger audit) : IHandler<SavePageCommand, PageDto>
{
    public async Task<Result<PageDto>> Handle(SavePageCommand c, CancellationToken ct)
    {
        if (current.UserId is not { } actor) return Errors.Unauthorized();
        var slug = c.Slug?.Trim().ToLowerInvariant() ?? "";
        if (await db.Pages.AnyAsync(p => p.Slug == slug && p.Id != (c.Id ?? Guid.Empty), ct))
            return Errors.Conflict("Страница с таким slug уже есть.", "slug_taken");

        StaticPage? page = null;
        if (c.Id is { } id)
        {
            page = await db.Pages.FirstOrDefaultAsync(p => p.Id == id, ct);
            if (page is null) return Errors.NotFound("Страница не найдена.");
        }
        var before = page is null ? null : new { page.Slug, page.Title, page.IsPublished };
        try
        {
            if (page is null) db.Pages.Add(page = StaticPage.Create(slug, c.Title, c.Body, c.IsPublished, actor));
            else page.Update(slug, c.Title, c.Body, c.IsPublished, actor);
        }
        catch (DomainException ex) { return Errors.Validation(ex.Message); }

        audit.Log("content.save_page", "StaticPage", page.Id.ToString(), before, new { page.Slug, page.Title, page.IsPublished });
        await db.SaveChangesAsync(ct);
        return PageDto.From(page);
    }
}

public sealed record DeletePageCommand(Guid Id);

public sealed class DeletePageHandler(IAppDbContext db, IAuditLogger audit) : IHandler<DeletePageCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeletePageCommand c, CancellationToken ct)
    {
        var page = await db.Pages.FirstOrDefaultAsync(p => p.Id == c.Id, ct);
        if (page is null) return Errors.NotFound("Страница не найдена.");
        db.Pages.Remove(page);
        audit.Log("content.delete_page", "StaticPage", page.Id.ToString(), new { page.Slug, page.Title });
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public sealed record ListStorePagesQuery;

public sealed class ListStorePagesHandler(IAppDbContext db) : IHandler<ListStorePagesQuery, IReadOnlyList<StorePageLinkDto>>
{
    public async Task<Result<IReadOnlyList<StorePageLinkDto>>> Handle(ListStorePagesQuery q, CancellationToken ct) =>
        Result<IReadOnlyList<StorePageLinkDto>>.Success(await db.Pages.AsNoTracking().Where(p => p.IsPublished)
            .OrderBy(p => p.Title).Select(p => new StorePageLinkDto(p.Slug, p.Title)).ToListAsync(ct));
}

public sealed record GetStorePageQuery(string Slug);

public sealed class GetStorePageHandler(IAppDbContext db) : IHandler<GetStorePageQuery, StorePageDto>
{
    public async Task<Result<StorePageDto>> Handle(GetStorePageQuery q, CancellationToken ct)
    {
        var slug = q.Slug.Trim().ToLowerInvariant();
        var page = await db.Pages.AsNoTracking().FirstOrDefaultAsync(p => p.Slug == slug && p.IsPublished, ct);
        return page is null ? Errors.NotFound("Страница не найдена.") : new StorePageDto(page.Slug, page.Title, page.Body, page.UpdatedAt);
    }
}
