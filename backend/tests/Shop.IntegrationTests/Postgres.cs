using Shop.ApiTests;
using Testcontainers.PostgreSql;

namespace Shop.IntegrationTests;

/// <summary>
/// PostgreSQL для тестов: уже запущенный сервер из переменной WEAKSTORE_TEST_PG, иначе контейнер Testcontainers (нужен Docker).
/// Если нет ни того, ни другого, тесты помечаются пропущенными, а не проходят «вхолостую».
/// </summary>
internal static class PostgresServer
{
    public static readonly Lazy<string?> Unavailable = new(Start);

    private static string? Start()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ApiFactory.PostgresVariable))) return null;
        try
        {
            // Контейнер удаляет служебный контейнер Testcontainers после завершения процесса тестов.
            var container = new PostgreSqlBuilder("postgres:17-alpine").Build();
            container.StartAsync().GetAwaiter().GetResult();
            Environment.SetEnvironmentVariable(ApiFactory.PostgresVariable, container.GetConnectionString());
            return null;
        }
        catch (Exception ex)
        {
            return $"Нет PostgreSQL: задайте {ApiFactory.PostgresVariable} или запустите Docker ({ex.GetType().Name}).";
        }
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute() => Skip = PostgresServer.Unavailable.Value;
}

/// <summary>Один API на настоящей базе на все сценарии.</summary>
public sealed class PostgresApi : IDisposable
{
    private ApiFactory? _factory;

    public ApiFactory Factory
    {
        get
        {
            if (_factory is not null) return _factory;
            Assert.Null(PostgresServer.Unavailable.Value);
            return _factory = new ApiFactory();
        }
    }

    public void Dispose() => _factory?.Dispose();
}

[CollectionDefinition("postgres")]
public sealed class PostgresCollection : ICollectionFixture<PostgresApi>;
