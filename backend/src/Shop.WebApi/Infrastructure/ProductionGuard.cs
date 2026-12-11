using Npgsql;

namespace Shop.WebApi.Infrastructure;

/// <summary>В Production приложение не стартует с секретами из примеров и настроек разработки.</summary>
public static class ProductionGuard
{
    private static readonly string[] Placeholders = ["change-me", "changeme", "dev-only", "api-tests", "example", "замените"];
    private static readonly HashSet<string> WeakPasswords = new(StringComparer.OrdinalIgnoreCase)
        { "shop_dev_password", "dev-webhook-secret", "postgres", "password", "admin", "root", "secret", "123456", "12345678" };

    public static bool IsDefault(string? value) =>
        value is not null && (WeakPasswords.Contains(value) || Placeholders.Any(p => value.Contains(p, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Что не так с настройками. Сами значения в сообщения не попадают.</summary>
    public static IReadOnlyList<string> Problems(IConfiguration config)
    {
        var problems = new List<string>();
        if (IsDefault(config["Jwt:Key"]))
            problems.Add("Jwt:Key оставлен значением из примера. Задайте случайный секрет в Jwt__Key.");
        if (!string.Equals(config["Database:Provider"], "InMemory", StringComparison.OrdinalIgnoreCase)
            && config.GetConnectionString("Default") is { Length: > 0 } connection
            && IsDefault(new NpgsqlConnectionStringBuilder(connection).Password))
            problems.Add("Пароль базы данных оставлен значением по умолчанию. Задайте свой в ConnectionStrings__Default.");
        if (IsDefault(config["Payments:WebhookSecret"]))
            problems.Add("Payments:WebhookSecret оставлен значением по умолчанию.");
        return problems;
    }

    public static void Check(IConfiguration config)
    {
        var problems = Problems(config);
        if (problems.Count > 0) throw new InvalidOperationException("Запуск в Production отменён. " + string.Join(" ", problems));
    }
}
