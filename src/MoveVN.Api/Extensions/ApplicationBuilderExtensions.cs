using MoveVN.Api.Middleware;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence.Mongo.Migrations;
using Microsoft.EntityFrameworkCore;

namespace MoveVN.Api.Extensions;

public static class ApplicationBuilderExtensions
{
    public static IApplicationBuilder UseGlobalExceptionMiddleware(this IApplicationBuilder app)
    {
        return app.UseMiddleware<GlobalExceptionMiddleware>();
    }

    public static async Task<WebApplication> ApplyDatabaseMigrationsAsync(this WebApplication app)
    {
        using var scope = app.Services.CreateScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await dbContext.Database.MigrateAsync();

        var dbInitializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
        await dbInitializer.SeedAsync();

        var mongoMigrationRunner = default(MongoMigrationRunner);
        try
        {
            mongoMigrationRunner = scope.ServiceProvider.GetService<MongoMigrationRunner>();
            if (mongoMigrationRunner is not null)
            {
                await mongoMigrationRunner.RunAsync();
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Skipped MongoDB migration: MongoDB is unavailable.");
        }

        var mongoIndexInitializer = default(MongoIndexInitializer);
        try
        {
            mongoIndexInitializer = scope.ServiceProvider.GetService<MongoIndexInitializer>();
            if (mongoIndexInitializer is not null)
            {
                await mongoIndexInitializer.CreateIndexesAsync();
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Skipped MongoDB index creation: MongoDB is unavailable.");
        }

        if (!app.Configuration.GetValue<bool>("Assistant:StorageMaintenance"))
        {
            var assistantDocuments = scope.ServiceProvider.GetRequiredService<MongoAssistantDocuments>();
            await assistantDocuments.EnsureReadyAsync(default);
            await assistantDocuments.EnsureIndexesAsync(default);
            // Makes an unsafe downgrade fail closed as soon as the new runtime is enabled.
            await dbContext.Database.ExecuteSqlRawAsync("INSERT INTO assistant_storage_cutover(name,digest,verified_at) VALUES ('runtime_enabled','enabled',now()) ON CONFLICT(name) DO NOTHING");
        }
        return app;
    }
}
