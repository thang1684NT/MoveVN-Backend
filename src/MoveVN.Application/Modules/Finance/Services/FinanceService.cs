using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Finance.Services;

public class FinanceService : IFinanceService
{
    private const int MaxReportDays = 366;

    private readonly IWalletRepository _walletRepo;
    private readonly IWithdrawalRepository _withdrawalRepo;
    private readonly IBookingRepository _bookingRepo;

    public FinanceService(
        IWalletRepository walletRepo,
        IWithdrawalRepository withdrawalRepo,
        IBookingRepository bookingRepo)
    {
        _walletRepo = walletRepo;
        _withdrawalRepo = withdrawalRepo;
        _bookingRepo = bookingRepo;
    }

    public async Task<FinanceOverviewResponse> GetOverviewAsync(CancellationToken ct = default)
    {
        var feeTxs = await _walletRepo.FindTransactionsAsync(
            t => t.Type == WalletTransactionType.PlatformFeeRevenue && t.Status == "Completed", ct);
        var allTxs = await _walletRepo.FindTransactionsAsync(t => t.Status == "Completed", ct);
        var held = await _bookingRepo.FindAsync(b => b.EscrowStatus == "Held", ct);
        var released = await _bookingRepo.FindAsync(b => b.EscrowStatus == "Released", ct);
        var refunded = await _bookingRepo.FindAsync(
            b => b.EscrowStatus == "Refunded" || b.EscrowStatus == "PartiallyForfeited" || b.EscrowStatus == "Forfeited", ct);
        var paidOut = await _withdrawalRepo.FindAsync(w => w.Status == "Completed", ct);
        var pendingWithdrawals = await _withdrawalRepo.FindAsync(
            w => w.Status == "Pending" || w.Status == "Approved" || w.Status == "NeedsManualReview", ct);

        return new FinanceOverviewResponse
        {
            SystemRevenue = feeTxs.Sum(t => t.Amount),
            HeldAmount = held.Sum(b => b.EscrowAmount),
            HeldCount = held.Count,
            ReleasedAmount = released.Sum(b => b.EscrowAmount),
            ReleasedCount = released.Count,
            RefundedAmount = refunded.Sum(b => b.CancellationRefundAmount),
            RefundedCount = refunded.Count,
            PendingWithdrawalAmount = pendingWithdrawals.Sum(w => w.Amount),
            PendingWithdrawalCount = pendingWithdrawals.Count,
            PaidOutAmount = paidOut.Sum(w => w.Amount),
            TransactionCount = allTxs.Count,
            TransactionVolume = allTxs.Sum(t => Math.Abs(t.Amount)),
            ReconciliationNote = $"Merchant PayOS ≈ Held({held.Sum(b => b.EscrowAmount):N0}) + Treo rút({pendingWithdrawals.Sum(w => w.Amount):N0}) + tồn ví user. Đã release {released.Count} booking, hoàn {refunded.Count} booking. So với PayOS dashboard (Collect - Payout) nếu lệch kiểm tra Withdrawal NeedsManualReview + auto_payout_booking_*.",
        };
    }

    public async Task<RevenueReportResponse> GetRevenueReportAsync(DateTime from, DateTime to, string granularity, CancellationToken ct = default)
    {
        var mode = (granularity ?? "day").Trim().ToLowerInvariant();
        if (mode != "day" && mode != "week" && mode != "month")
            mode = "day";

        var fromDate = from.Date;
        var toDate = to.Date;
        if (toDate < fromDate)
            (fromDate, toDate) = (toDate, fromDate);
        if ((toDate - fromDate).TotalDays > MaxReportDays)
            fromDate = toDate.AddDays(-MaxReportDays);

        var fromUtc = DateTime.SpecifyKind(fromDate, DateTimeKind.Utc);
        var toExclusiveUtc = DateTime.SpecifyKind(toDate.AddDays(1), DateTimeKind.Utc);

        var feeTxs = await _walletRepo.FindTransactionsAsync(
            t => t.Type == WalletTransactionType.PlatformFeeRevenue
                && t.Status == "Completed"
                && t.CreatedAt >= fromUtc
                && t.CreatedAt < toExclusiveUtc, ct);
        var withdrawals = await _withdrawalRepo.FindAsync(
            w => w.Status == "Completed"
                && (w.ProcessedAt ?? w.CreatedAt) >= fromUtc
                && (w.ProcessedAt ?? w.CreatedAt) < toExclusiveUtc, ct);

        var buckets = BuildBuckets(fromDate, toDate, mode);
        var feeByBucket = feeTxs
            .GroupBy(t => BucketKey(t.CreatedAt.Date, mode))
            .ToDictionary(g => g.Key, g => g.Sum(t => t.Amount));
        var payoutByBucket = withdrawals
            .GroupBy(w => BucketKey((w.ProcessedAt ?? w.CreatedAt).Date, mode))
            .ToDictionary(g => g.Key, g => g.Sum(w => w.Amount));

        var points = buckets.Select(b => new RevenuePoint
        {
            Period = b.Key,
            Label = b.Label,
            PlatformFeeRevenue = feeByBucket.GetValueOrDefault(b.Key),
            WithdrawalsPaid = payoutByBucket.GetValueOrDefault(b.Key),
        }).ToList();

        return new RevenueReportResponse
        {
            Granularity = mode,
            From = fromUtc,
            To = DateTime.SpecifyKind(toDate, DateTimeKind.Utc),
            Points = points,
            TotalPlatformFeeRevenue = points.Sum(p => p.PlatformFeeRevenue),
            TotalWithdrawalsPaid = points.Sum(p => p.WithdrawalsPaid),
        };
    }

    private static List<(string Key, string Label)> BuildBuckets(DateTime from, DateTime to, string mode)
    {
        var result = new List<(string Key, string Label)>();
        if (mode == "month")
        {
            var cursor = new DateTime(from.Year, from.Month, 1);
            var end = new DateTime(to.Year, to.Month, 1);
            while (cursor <= end)
            {
                result.Add((cursor.ToString("yyyy-MM"), cursor.ToString("MM/yyyy")));
                cursor = cursor.AddMonths(1);
            }
            return result;
        }

        if (mode == "week")
        {
            var cursor = StartOfWeek(from);
            var end = StartOfWeek(to);
            while (cursor <= end)
            {
                result.Add((cursor.ToString("yyyy-MM-dd"), cursor.ToString("dd/MM")));
                cursor = cursor.AddDays(7);
            }
            return result;
        }

        for (var cursor = from; cursor <= to; cursor = cursor.AddDays(1))
            result.Add((cursor.ToString("yyyy-MM-dd"), cursor.ToString("dd/MM")));
        return result;
    }

    private static string BucketKey(DateTime date, string mode)
    {
        if (mode == "month")
            return new DateTime(date.Year, date.Month, 1).ToString("yyyy-MM");
        if (mode == "week")
            return StartOfWeek(date).ToString("yyyy-MM-dd");
        return date.ToString("yyyy-MM-dd");
    }

    private static DateTime StartOfWeek(DateTime date)
    {
        var mondayBased = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-mondayBased).Date;
    }
}
