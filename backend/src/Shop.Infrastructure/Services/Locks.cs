using System.Collections.Concurrent;
using Npgsql;
using Shop.Application.Common;

namespace Shop.Infrastructure.Services;

/// <summary>
/// Блокировка на PostgreSQL (advisory lock): действует на все экземпляры API с общей базой.
/// Держится на отдельном соединении; при падении процесса соединение закрывается и база сама снимает блокировку.
/// </summary>
public sealed class PostgresDistributedLock(string connectionString) : IDistributedLock
{
    public async Task<IAsyncDisposable?> TryAcquireAsync(string name, CancellationToken ct)
    {
        var connection = new NpgsqlConnection(connectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(hashtext(@name))", connection);
            command.Parameters.AddWithValue("name", "weakstore:" + name);
            if (await command.ExecuteScalarAsync(ct) is true) return new Handle(connection, name);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
        await connection.DisposeAsync();
        return null;
    }

    private sealed class Handle(NpgsqlConnection connection, string name) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(hashtext(@name))", connection);
                command.Parameters.AddWithValue("name", "weakstore:" + name);
                await command.ExecuteNonQueryAsync();
            }
            catch (NpgsqlException)
            {
                // Соединение оборвано — блокировка уже снята базой.
            }
            await connection.DisposeAsync();
        }
    }
}

/// <summary>Режим без PostgreSQL (разработка и тесты): блокировка внутри одного процесса.</summary>
public sealed class InProcessLock : IDistributedLock
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

    public async Task<IAsyncDisposable?> TryAcquireAsync(string name, CancellationToken ct)
    {
        var semaphore = _locks.GetOrAdd(name, _ => new SemaphoreSlim(1, 1));
        return await semaphore.WaitAsync(0, ct) ? new Handle(semaphore) : null;
    }

    private sealed class Handle(SemaphoreSlim semaphore) : IAsyncDisposable
    {
        private int _released;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) semaphore.Release();
            return ValueTask.CompletedTask;
        }
    }
}
