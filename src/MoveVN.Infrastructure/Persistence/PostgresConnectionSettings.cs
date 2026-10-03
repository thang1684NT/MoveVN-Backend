using Npgsql;

namespace MoveVN.Infrastructure.Persistence;

public static class PostgresConnectionSettings
{
    public static string Normalize(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        // Session pooler connections reserve server slots even while idle in Npgsql.
        // Leave capacity for Python, migrations and other clients on the same project.
        var sessionPooler = settings.Port == 5432 && (settings.Host ?? string.Empty).Split(',')
            .Any(host => host.Trim().EndsWith(".pooler.supabase.com", StringComparison.OrdinalIgnoreCase));
        if (sessionPooler && settings.Pooling)
        {
            // ContainsKey reports supported keywords, including ones absent from the input.
            bool IsExplicit(string key) => settings.Keys.Cast<string>().Contains(key, StringComparer.OrdinalIgnoreCase);
            if (!IsExplicit("Maximum Pool Size")) settings.MaxPoolSize = 10;
            if (!IsExplicit("Minimum Pool Size")) settings.MinPoolSize = 0;
            if (!IsExplicit("Connection Idle Lifetime")) settings.ConnectionIdleLifetime = 30;
            if (!IsExplicit("Connection Pruning Interval")) settings.ConnectionPruningInterval = 10;
            if (!IsExplicit("Connection Lifetime")) settings.ConnectionLifetime = 300;
            if (settings.MinPoolSize > settings.MaxPoolSize)
                throw new InvalidOperationException("PostgreSQL Minimum Pool Size must not exceed Maximum Pool Size.");
        }
        // Hangfire canonicalizes its input too. Feed every consumer the same string
        // to avoid creating separate Npgsql pools solely from spelling/order differences.
        return settings.ConnectionString;
    }
}
