using Hangfire;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

// Independent of auto-cancel: disabling cancellation must not disable review deadlines.
public class InspectionAutoConfirmJob(IServiceScopeFactory scopes, ILogger<InspectionAutoConfirmJob> logger)
{
    [DisableConcurrentExecution(timeoutInSeconds: 120)]
    [AutomaticRetry(Attempts = 0)]
    public async Task RunAsync(CancellationToken ct)
    {
        foreach (var type in new[] { "CheckIn", "CheckOut" })
        {
            using var scope = scopes.CreateScope();
            var config = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
            var checkIn = type == "CheckIn";
            if (!await config.GetBoolAsync(checkIn ? SystemConfigKeys.CheckInReportAutoConfirmEnabled : SystemConfigKeys.CheckOutReportAutoConfirmEnabled, false, ct)) continue;
            var hours = await config.GetIntAsync(checkIn ? SystemConfigKeys.CheckInReportAutoConfirmHours : SystemConfigKeys.CheckOutReportAutoConfirmHours, 1, ct);
            if (hours is < 1 or > 720) continue;
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var threshold = DateTime.UtcNow.AddHours(-hours);
            long after = 0;
            // Keyset batches prevent a blocked oldest report from starving other customers.
            for (var batch = 0; batch < 10; batch++)
            {
                var candidates = await DueReports(db, type, threshold).Where(r => r.Id > after)
                    .OrderBy(r => r.Id).Take(50).Select(r => new { r.Id, r.BookingId, r.Version }).ToListAsync(ct);
                if (candidates.Count == 0) break;
                foreach (var candidate in candidates)
                {
                    ct.ThrowIfCancellationRequested();
                    after = candidate.Id;
                    try
                    {
                        // Failed transactions cannot leave tracked stale entities in the next item.
                        using var itemScope = scopes.CreateScope();
                        await itemScope.ServiceProvider.GetRequiredService<IBookingService>()
                            .AutoConfirmInspectionAsync(candidate.BookingId, type, candidate.Version, ct);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                    catch (Exception ex) { logger.LogWarning(ex, "Auto review deferred for booking {BookingId}, type {Type}.", candidate.BookingId, type); }
                }
                if (candidates.Count < 50) break;
            }
        }
    }

    internal static IQueryable<InspectionReport> DueReports(AppDbContext db, string type, DateTime threshold)
        => db.InspectionReports.AsNoTracking().Where(r => r.Type == type && !r.RequiresRevision && r.CreatedAt <= threshold
            && !db.Set<InspectionReportRevision>().Any(v => v.InspectionReportId == r.Id && v.CreatedAt > threshold)
            && db.Bookings.Any(b => b.Id == r.BookingId && (type == "CheckIn" ? b.Status == "DepositPaid" : b.Status == "Returning" || b.Status == "InProgress")));
}
