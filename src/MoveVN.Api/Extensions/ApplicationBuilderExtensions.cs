using MoveVN.Api.Middleware;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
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

        // Auto-migrate lúc khởi động không còn mặc định bật: production phải đi qua
        // quy trình triển khai có kiểm soát (DB_AUTO_MIGRATE / DB_AUTO_MIGRATE_ALLOW_PRODUCTION).
        var autoMigrateEnabled = app.Configuration.GetValue<bool>("DB_AUTO_MIGRATE");
        var allowProduction = app.Configuration.GetValue<bool>("DB_AUTO_MIGRATE_ALLOW_PRODUCTION");

        var migrationPlan = await StartupMigrationRunner.RunAsync(
            dbContext,
            app.Logger,
            autoMigrateEnabled,
            allowProduction);

        var pendingAfterDecision = (await dbContext.Database.GetPendingMigrationsAsync()).ToList();
        if (pendingAfterDecision.Count == 0)
        {
            var dbInitializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
            await dbInitializer.SeedAsync();
        }
        else
        {
            app.Logger.LogWarning(
                "[StartupMigration] Bỏ qua DbInitializer.SeedAsync vì còn {Count} migration chưa áp [{Migrations}]. Quyết định={Decision}",
                pendingAfterDecision.Count,
                string.Join(", ", pendingAfterDecision),
                migrationPlan.Decision);
        }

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

        // TTL điểm GPS lấy từ cấu hình admin (mặc định 60 ngày); đọc lỗi thì dùng mặc định.
        var gpsRetentionDays = SystemConfigKeys.GpsRetentionDaysDefault;
        try
        {
            var systemConfigService = scope.ServiceProvider.GetService<ISystemConfigService>();
            if (systemConfigService is not null)
            {
                gpsRetentionDays = await systemConfigService.GetIntAsync(SystemConfigKeys.GpsRetentionDays, gpsRetentionDays);
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Không đọc được cấu hình {Key}, dùng mặc định {Days} ngày.",
                SystemConfigKeys.GpsRetentionDays, gpsRetentionDays);
        }

        var mongoIndexInitializer = default(MongoIndexInitializer);
        try
        {
            mongoIndexInitializer = scope.ServiceProvider.GetService<MongoIndexInitializer>();
            if (mongoIndexInitializer is not null)
            {
                await mongoIndexInitializer.CreateIndexesAsync(gpsRetentionDays);
            }
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "MongoDB index initialization failed; some indexes may not have been created.");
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
