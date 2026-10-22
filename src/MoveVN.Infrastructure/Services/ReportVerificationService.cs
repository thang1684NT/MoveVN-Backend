using System.Data;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

/// <summary>Read-only operational counts, independent of incomplete/expiring activity logs.</summary>
public sealed class ReportVerificationService(AppDbContext db) : IReportVerificationService
{
    private static readonly string[] NationalIdStatuses = ["Processing", "Pending", "NeedMoreInfo", "Verified", "Rejected", "Failed"];

    public async Task<VerificationExplorerReport> ReadAsync(ReportPeriod p, CancellationToken ct = default)
    {
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct) : null;
        var snapshotAt = DateTime.UtcNow;
        var codes = db.OtpCodes.AsNoTracking().Where(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc);
        var created = await codes.GroupBy(x => x.Purpose).Select(g => new
        {
            Purpose = g.Key, Created = g.Count(), Used = g.Count(x => x.IsUsed),
            FailedAttempts = g.Sum(x => (long)x.Attempts)
        }).ToListAsync(ct);
        // Include confirmations of codes issued before the period; never substitute CreatedAt for missing UsedAt.
        var successful = await db.OtpCodes.AsNoTracking()
            .Where(x => x.IsUsed && x.UsedAt >= p.StartUtc && x.UsedAt < p.EndUtc)
            .GroupBy(x => x.Purpose).Select(g => new { Purpose = g.Key, Count = g.Count() }).ToListAsync(ct);
        var usedWithoutTimestamp = await codes.CountAsync(x => x.IsUsed && x.UsedAt == null, ct);
        var purposes = Enum.GetNames<OtpPurpose>().Concat(created.Select(x => x.Purpose))
            .Concat(successful.Select(x => x.Purpose)).Distinct().Select(purpose =>
            {
                var cohort = created.FirstOrDefault(x => x.Purpose == purpose);
                return new OtpPurposeReport(purpose, cohort?.Created ?? 0, cohort?.Used ?? 0,
                    (cohort?.Created ?? 0) - (cohort?.Used ?? 0), cohort?.FailedAttempts ?? 0,
                    successful.FirstOrDefault(x => x.Purpose == purpose)?.Count ?? 0);
            }).ToList();
        var otp = new OtpVerificationReport(purposes.Sum(x => x.Created), purposes.Sum(x => x.Used),
            purposes.Sum(x => x.Unused), purposes.Sum(x => x.FailedAttempts),
            purposes.Sum(x => x.SuccessfulInPeriod), usedWithoutTimestamp, purposes);

        var nationalIds = db.VerificationRequests.AsNoTracking().Where(x => x.Type == "NationalId");
        var requests = nationalIds.Where(x => x.CreatedAt >= p.StartUtc && x.CreatedAt < p.EndUtc);
        var statuses = await requests.GroupBy(x => x.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() }).ToListAsync(ct);
        var submitted = statuses.Sum(x => x.Count);
        var applicants = await requests.Select(x => x.UserId).Distinct().CountAsync(ct);
        var verified = await nationalIds.CountAsync(x => x.Status == "Verified"
            && (x.ReviewedAt ?? x.ProcessedAt) >= p.StartUtc && (x.ReviewedAt ?? x.ProcessedAt) < p.EndUtc, ct);
        var undated = await requests.CountAsync(x => x.Status == "Verified" && x.ReviewedAt == null && x.ProcessedAt == null, ct);
        var statusRows = NationalIdStatuses.Concat(statuses.Select(x => x.Status)).Distinct().Select(status =>
        {
            var count = statuses.FirstOrDefault(x => x.Status == status)?.Count ?? 0;
            return new NationalIdStatusReport(status, count, submitted == 0 ? 0 : Math.Round(100m * count / submitted, 2));
        }).ToList();
        if (tx is not null) await tx.CommitAsync(ct);
        return new(snapshotAt, otp, new(submitted, applicants, verified, undated, statusRows));
    }
}
