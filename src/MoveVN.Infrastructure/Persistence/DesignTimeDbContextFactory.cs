using System.Net;
using DotNetEnv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace MoveVN.Infrastructure.Persistence;

public class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        // Scaffold/review migrations without loading secrets or contacting an application database.
        if (args.Contains("--offline", StringComparer.Ordinal))
            return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql("Host=127.0.0.1;Port=1;Database=migration_only;Username=offline;Password=offline")
                .Options);
        var currentDirectory = Directory.GetCurrentDirectory();
        var solutionRoot = Path.GetFullPath(Path.Combine(currentDirectory, "..", ".."));
        var envPath = Path.Combine(solutionRoot, ".env");

        if (File.Exists(envPath))
        {
            // Never override an explicit DB_CONNECTION supplied by the caller. The previous
            // default (clobberExistingVars: true) silently replaced an isolated QA connection
            // with the shared database from .env and could migrate the wrong database.
            Env.Load(envPath, new LoadOptions(clobberExistingVars: false));
        }

        var configuration = new ConfigurationBuilder()
            .SetBasePath(Path.Combine(solutionRoot, "src", "MoveVN.Api"))
            .AddJsonFile("appsettings.json", optional: false)
            .AddEnvironmentVariables()
            .Build();

        var connectionString = Environment.GetEnvironmentVariable("DB_CONNECTION")
            ?? configuration.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("DB_CONNECTION environment variable is not configured.");

        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        connectionString = PostgresConnectionSettings.Normalize(connectionString);

        // Extra safety net: design-time commands must target loopback unless the operator
        // explicitly opts in. This keeps `dotnet ef database update` from touching a shared
        // database by accident when .env points at a remote host.
        var allowRemote = args.Contains("--allow-remote", StringComparer.Ordinal)
            || string.Equals(Environment.GetEnvironmentVariable("DB_ALLOW_REMOTE_DESIGNTIME"), "true", StringComparison.OrdinalIgnoreCase);
        if (!allowRemote && !IsLoopbackHost(connectionString))
        {
            throw new InvalidOperationException(
                "Design-time commands are blocked for non-loopback databases. Point DB_CONNECTION at an isolated " +
                "local database, or pass --allow-remote / set DB_ALLOW_REMOTE_DESIGNTIME=true to override explicitly.");
        }

        optionsBuilder.UseNpgsql(connectionString, npgsqlOptions =>
            npgsqlOptions.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));

        return new AppDbContext(optionsBuilder.Options);
    }

    private static bool IsLoopbackHost(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var host = builder.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        // Unix domain socket paths are local by definition (e.g. /var/run/postgresql).
        if (host.StartsWith('/'))
        {
            return true;
        }

        if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address);
    }
}
