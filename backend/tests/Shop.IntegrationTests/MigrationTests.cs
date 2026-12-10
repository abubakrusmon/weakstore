using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Shop.ApiTests;
using Shop.Infrastructure.Persistence;

namespace Shop.IntegrationTests;

[Collection("postgres")]
public class MigrationTests
{
    /// <summary>База предыдущего выпуска с данными должна обновиться без потерь.</summary>
    [PostgresFact]
    public async Task Previous_release_with_reviews_upgrades()
    {
        var server = Environment.GetEnvironmentVariable(ApiFactory.PostgresVariable)!;
        var name = "weakstore_upgrade_" + Guid.NewGuid().ToString("N");
        await ExecuteAsync(server, $"CREATE DATABASE {name}");
        var connection = new NpgsqlConnectionStringBuilder(server) { Database = name, Pooling = false }.ConnectionString;
        try
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
            await db.GetService<IMigrator>().MigrateAsync("DeliveryNotificationsReviews");

            // Отзыв, созданный до появления фотографий.
            await ExecuteAsync(connection, """
                INSERT INTO reviews ("Id", "ProductId", "UserId", "OrderId", "Rating", "Text", "Status", "CreatedAt")
                VALUES (gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 5, 'ok', 'Published', now());
                """);

            await db.Database.MigrateAsync();
            var review = Assert.Single(await db.Reviews.AsNoTracking().ToListAsync());
            Assert.Empty(review.PhotoUrls);
        }
        finally { await ExecuteAsync(server, $"DROP DATABASE IF EXISTS {name} WITH (FORCE)"); }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }
}
