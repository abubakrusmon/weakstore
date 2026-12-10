using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Shop.Infrastructure.Persistence;

public static class DbInitializer
{
    /// <summary>Применяет миграции. InMemory (разработка без PostgreSQL, тесты) миграций не имеет — там схема создаётся целиком.</summary>
    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct = default)
    {
        if (!db.Database.IsRelational())
        {
            await db.Database.EnsureCreatedAsync(ct);
            return;
        }

        // База, созданная прежним EnsureCreated, не знает о миграциях: накатить их поверх нельзя.
        var creator = db.GetService<IRelationalDatabaseCreator>();
        if (await creator.ExistsAsync(ct) && await creator.HasTablesAsync(ct) && !(await db.Database.GetAppliedMigrationsAsync(ct)).Any())
            throw new InvalidOperationException(
                "База создана до появления миграций (EnsureCreated). Пересоздайте её — см. README, раздел «Миграции БД».");

        await db.Database.MigrateAsync(ct);
    }
}
