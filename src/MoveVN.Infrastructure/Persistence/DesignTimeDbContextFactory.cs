using DotNetEnv;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Microsoft.Extensions.Configuration;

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
            Env.Load(envPath);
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
        optionsBuilder.UseNpgsql(connectionString, npgsqlOptions =>
            npgsqlOptions.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName));

        return new AppDbContext(optionsBuilder.Options);
    }
}
