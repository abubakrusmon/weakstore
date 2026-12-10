using Shop.Application.Common;
using Shop.WebApi.Security;

namespace Shop.WebApi.Endpoints;

/// <summary>
/// Фото профиля. Файл лежит на диске (каталог из настройки Storage:AvatarsPath, по умолчанию App_Data/avatars),
/// поэтому схема базы не меняется. Работает для любого вошедшего пользователя; чужую фотографию получить нельзя.
/// </summary>
public static class AvatarEndpoints
{
    private const int MaxBytes = 512 * 1024;

    public static void MapAvatar(this WebApplication app)
    {
        var g = app.MapGroup("/api/avatar").WithTags("Avatar").RequireAuthorization(Policies.Authenticated);

        g.MapGet("/", (ICurrentUser me, IConfiguration cfg, IWebHostEnvironment env) =>
        {
            var path = FileFor(me, cfg, env);
            return path is not null && File.Exists(path) ? Results.File(File.OpenRead(path), "image/jpeg") : Results.NotFound();
        });

        g.MapPut("/", async (HttpRequest req, ICurrentUser me, IConfiguration cfg, IWebHostEnvironment env, CancellationToken ct) =>
        {
            var path = FileFor(me, cfg, env);
            if (path is null) return Results.Unauthorized();

            using var ms = new MemoryStream();
            var buf = new byte[16 * 1024];
            int n;
            while ((n = await req.Body.ReadAsync(buf, ct)) > 0)
            {
                if (ms.Length + n > MaxBytes) return Problem("avatar_too_large", "Фото слишком большое (максимум 512 КБ).");
                ms.Write(buf, 0, n);
            }
            var bytes = ms.ToArray();
            if (!IsImage(bytes)) return Problem("avatar_bad_format", "Нужна картинка в формате JPEG, PNG или WebP.");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, bytes, ct);
            return Results.NoContent();
        });

        g.MapDelete("/", (ICurrentUser me, IConfiguration cfg, IWebHostEnvironment env) =>
        {
            var path = FileFor(me, cfg, env);
            if (path is not null && File.Exists(path)) File.Delete(path);
            return Results.NoContent();
        });
    }

    // Имя файла — только Guid пользователя, так что выйти за пределы каталога нельзя.
    private static string? FileFor(ICurrentUser me, IConfiguration cfg, IWebHostEnvironment env)
    {
        if (me.UserId is not { } id) return null;
        var dir = cfg["Storage:AvatarsPath"] is { Length: > 0 } p ? p : Path.Combine(env.ContentRootPath, "App_Data", "avatars");
        return Path.Combine(dir, id.ToString("N") + ".img");
    }

    private static bool IsImage(byte[] b) =>
        b.Length > 12 && (
            (b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) ||                                        // JPEG
            (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) ||                        // PNG
            (b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P'));

    private static IResult Problem(string code, string detail) =>
        Results.Problem(detail: detail, statusCode: 400, title: detail, extensions: new Dictionary<string, object?> { ["code"] = code });
}
