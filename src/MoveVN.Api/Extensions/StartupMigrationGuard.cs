using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Extensions;

public enum StartupMigrationDecision
{
    Apply,
    Skip,
    BlockedProduction
}

public sealed record StartupMigrationPlan(StartupMigrationDecision Decision, string Reason);

/// <summary>
/// Quyết định có được tự động áp migration lúc khởi động hay không.
/// Mặc định KHÔNG auto-migrate; production luôn bị chặn trừ khi được bật tường minh
/// bằng biến môi trường trong quy trình triển khai có kiểm soát.
/// Không phụ thuộc vào việc người vận hành chọn đúng file .env.
/// </summary>
public static class StartupMigrationPolicy
{
    public static StartupMigrationPlan Evaluate(
        bool autoMigrateEnabled,
        bool allowProduction,
        string? connectionString)
    {
        if (!autoMigrateEnabled)
        {
            return new StartupMigrationPlan(
                StartupMigrationDecision.Skip,
                "DB_AUTO_MIGRATE chưa bật (auto-migrate là tùy chọn). Migration phải chạy qua quy trình triển khai có kiểm soát.");
        }

        if (LooksLikeProduction(connectionString) && !allowProduction)
        {
            return new StartupMigrationPlan(
                StartupMigrationDecision.BlockedProduction,
                "DB đích trông như production; auto-migrate bị chặn. Chỉ bật DB_AUTO_MIGRATE_ALLOW_PRODUCTION trong triển khai có kiểm soát.");
        }

        return new StartupMigrationPlan(
            StartupMigrationDecision.Apply,
            LooksLikeProduction(connectionString)
                ? "Auto-migrate được cho phép tường minh cho production."
                : "Auto-migrate được bật cho DB không phải production.");
    }

    public static bool LooksLikeProduction(string? connectionString)
    {
        var host = TryGetHost(connectionString);
        if (host is not null)
        {
            return !IsLoopbackHost(host);
        }

        // Không xác định được host (ví dụ SQLite file / in-memory). Coi là dev cục bộ;
        // mọi connection string có host thật đều đã bị xử lý ở trên.
        return !LooksLikeLocalFileProvider(connectionString);
    }

    public static string? TryGetHost(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var value = connectionString.Trim();

        foreach (var segment in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = segment.IndexOf('=');
            if (separator <= 0)
            {
                continue;
            }

            var key = segment[..separator].Trim();
            if (key.Equals("Host", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Server", StringComparison.OrdinalIgnoreCase))
            {
                var raw = segment[(separator + 1)..].Trim().Trim('"');
                var hostPart = raw.Split(',')[0].Trim();
                return hostPart.Length == 0 ? null : hostPart;
            }
        }

        var uriMatch = Regex.Match(value, @"^[a-zA-Z][a-zA-Z0-9+.-]*://(?:[^@/?#]*@)?(?<host>[^:/?#]+)", RegexOptions.CultureInvariant);
        if (uriMatch.Success)
        {
            return uriMatch.Groups["host"].Value;
        }

        return null;
    }

    private static bool IsLoopbackHost(string host)
    {
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || host.Equals("::1", StringComparison.OrdinalIgnoreCase)
            || host.Equals("0.0.0.0", StringComparison.OrdinalIgnoreCase);
    }

    private static bool LooksLikeLocalFileProvider(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return false;
        }

        return connectionString.Contains("Data Source", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains("DataSource", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains("Filename", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains(":memory:", StringComparison.OrdinalIgnoreCase)
            || connectionString.Contains("InMemory", StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Thực thi quyết định migration và trả về kết quả để kiểm thử được
/// mà không cần dựng cả WebApplication host.
/// </summary>
public static class StartupMigrationRunner
{
    public static async Task<StartupMigrationPlan> RunAsync(
        AppDbContext dbContext,
        ILogger logger,
        bool autoMigrateEnabled,
        bool allowProduction,
        CancellationToken cancellationToken = default)
    {
        var connectionString = dbContext.Database.GetConnectionString();
        var plan = StartupMigrationPolicy.Evaluate(autoMigrateEnabled, allowProduction, connectionString);
        var host = StartupMigrationPolicy.TryGetHost(connectionString) ?? "(unknown)";

        if (plan.Decision == StartupMigrationDecision.Apply)
        {
            logger.LogInformation(
                "[StartupMigration] Áp migration. Host={Host} Lý do={Reason}",
                host,
                plan.Reason);
            await dbContext.Database.MigrateAsync(cancellationToken);
            return plan;
        }

        if (plan.Decision == StartupMigrationDecision.BlockedProduction)
        {
            // Từ chối tường minh: KHÔNG kết nối DB production, không đọc/ghi gì.
            logger.LogError(
                "[StartupMigration] CHẶN auto-migrate tới host giống production {Host}. {Reason}",
                host,
                plan.Reason);
            return plan;
        }

        var pending = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

        if (pending.Count > 0)
        {
            logger.LogWarning(
                "[StartupMigration] Auto-migrate đang tắt; {Count} migration chưa được áp: [{Migrations}]. {Reason}",
                pending.Count,
                string.Join(", ", pending),
                plan.Reason);
        }
        else
        {
            logger.LogInformation(
                "[StartupMigration] Bỏ qua (schema đã cập nhật). Host={Host} Lý do={Reason}",
                host,
                plan.Reason);
        }

        return plan;
    }
}
