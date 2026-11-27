using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class FinanceReadRepository(AppDbContext db) : IFinanceReadRepository
{
    private IQueryable<WalletTransaction> Transactions(DateTime? from, DateTime? to)
    {
        var query = db.WalletTransactions.AsNoTracking().Where(t => t.Status == "Completed");
        if (from.HasValue) query = query.Where(t => t.CreatedAt >= from.Value);
        if (to.HasValue) query = query.Where(t => t.CreatedAt < to.Value);
        return query;
    }

    private IQueryable<Booking> Held(DateTime? from, DateTime? to)
    {
        var query = db.Bookings.AsNoTracking().Where(b => b.EscrowStatus == "Held" && b.EscrowSettledAt == null);
        if (from.HasValue) query = query.Where(b => (b.EscrowHeldAt ?? b.CreatedAt) >= from.Value);
        if (to.HasValue) query = query.Where(b => (b.EscrowHeldAt ?? b.CreatedAt) < to.Value);
        return query;
    }

    private IQueryable<Booking> Cancellations(DateTime? from, DateTime? to)
    {
        var query = db.Bookings.AsNoTracking().Where(b => b.Status == "Cancelled");
        if (from.HasValue) query = query.Where(b => (b.EscrowSettledAt ?? b.UpdatedAt) >= from.Value);
        if (to.HasValue) query = query.Where(b => (b.EscrowSettledAt ?? b.UpdatedAt) < to.Value);
        return query;
    }

    private IQueryable<WithdrawalRequest> Payouts(DateTime? from, DateTime? to)
    {
        var query = db.WithdrawalRequests.AsNoTracking().Where(w => w.Status == "Completed");
        if (from.HasValue) query = query.Where(w => (w.ProcessedAt ?? w.CreatedAt) >= from.Value);
        if (to.HasValue) query = query.Where(w => (w.ProcessedAt ?? w.CreatedAt) < to.Value);
        return query;
    }

    public async Task<FinanceOverviewResponse> GetOverviewAsync(DateTime? fromUtc, DateTime? toExclusiveUtc, CancellationToken ct)
    {
        var result = await Transactions(fromUtc, toExclusiveUtc).GroupBy(t => 1).Select(g => new FinanceOverviewResponse {
            SystemRevenue = g.Sum(t => t.Type == WalletTransactionType.PlatformFeeRevenue ? t.Amount : 0m),
            CancellationFeeRevenue = g.Sum(t => t.Type == WalletTransactionType.PlatformFeeRevenue && t.IdempotencyKey.StartsWith("booking_cancel_platform_fee_") ? t.Amount : 0m),
            OwnerEarnings = g.Sum(t => t.Type == WalletTransactionType.BookingEarning ? t.Amount : 0m),
            RefundsPaid = g.Sum(t => t.Type == WalletTransactionType.Refund ? t.Amount : 0m),
            TransactionCount = g.Count(), TransactionVolume = g.Sum(t => Math.Abs(t.Amount)),
        }).SingleOrDefaultAsync(ct) ?? new FinanceOverviewResponse();
        var held = await Held(fromUtc, toExclusiveUtc).GroupBy(b => 1)
            .Select(g => new {
                Amount = g.Sum(b => b.EscrowAmount), Count = g.Count(),
                PlannedFee = g.Sum(b => b.PlatformFee < b.EscrowAmount ? b.PlatformFee : b.EscrowAmount),
            }).SingleOrDefaultAsync(ct);
        result.HeldAmount = held?.Amount ?? 0m;
        result.HeldCount = held?.Count ?? 0;
        result.PlannedPlatformFeeAmount = held?.PlannedFee ?? 0m;
        result.PlannedOwnerAmount = Math.Max((held?.Amount ?? 0m) - (held?.PlannedFee ?? 0m), 0m);
        result.AllHeldAmount = await Held(null, null).SumAsync(b => (decimal?)b.EscrowAmount, ct) ?? 0m;
        result.PaidOutAmount = await Payouts(fromUtc, toExclusiveUtc).SumAsync(w => (decimal?)w.Amount, ct) ?? 0m;
        result.CancellationCount = await Cancellations(fromUtc, toExclusiveUtc).CountAsync(ct);
        var refunded = await Cancellations(fromUtc, toExclusiveUtc).GroupBy(b => 1)
            .Select(g => new { Amount = g.Sum(b => b.CancellationRefundAmount), Count = g.Count(b => b.CancellationRefundAmount > 0m) }).SingleOrDefaultAsync(ct);
        result.RefundedAmount = refunded?.Amount ?? 0m;
        result.RefundedCount = refunded?.Count ?? 0;
        var released = db.Bookings.AsNoTracking().Where(b => b.EscrowStatus == "Released");
        if (fromUtc.HasValue) released = released.Where(b => b.EscrowSettledAt >= fromUtc.Value);
        if (toExclusiveUtc.HasValue) released = released.Where(b => b.EscrowSettledAt < toExclusiveUtc.Value);
        var releasedTotal = await released.GroupBy(b => 1).Select(g => new { Amount = g.Sum(b => b.EscrowAmount), Count = g.Count() }).SingleOrDefaultAsync(ct);
        result.ReleasedAmount = releasedTotal?.Amount ?? 0m;
        result.ReleasedCount = releasedTotal?.Count ?? 0;
        var pending = db.WithdrawalRequests.AsNoTracking().Where(w => w.Status == "Pending" || w.Status == "Approved" || w.Status == "NeedsManualReview");
        if (fromUtc.HasValue) pending = pending.Where(w => w.CreatedAt >= fromUtc.Value);
        if (toExclusiveUtc.HasValue) pending = pending.Where(w => w.CreatedAt < toExclusiveUtc.Value);
        var pendingTotal = await pending.GroupBy(w => 1).Select(g => new { Amount = g.Sum(w => w.Amount), Count = g.Count() }).SingleOrDefaultAsync(ct);
        result.PendingWithdrawalAmount = pendingTotal?.Amount ?? 0m;
        result.PendingWithdrawalCount = pendingTotal?.Count ?? 0;
        result.ReconciliationNote = "Phí nền tảng là khoản đã ghi nhận vào ví hệ thống. Tiền về ví chủ xe và tiền đã chuyển ra ngân hàng là hai khoản khác nhau. Tổng giá trị giao dịch ví tính từng bút toán, có thể gồm cả hai chiều của một lần chuyển tiền.";
        return result;
    }

    public async Task<List<RevenueDailyTotal>> GetDailyRevenueAsync(DateTime fromUtc, DateTime toExclusiveUtc, CancellationToken ct)
    {
        var fees = await Transactions(fromUtc, toExclusiveUtc).Where(t => t.Type == WalletTransactionType.PlatformFeeRevenue)
            .GroupBy(t => t.CreatedAt.AddHours(7).Date)
            .Select(g => new { Date = g.Key, Amount = g.Sum(t => t.Amount) }).ToListAsync(ct);
        var payouts = await Payouts(fromUtc, toExclusiveUtc).GroupBy(w => (w.ProcessedAt ?? w.CreatedAt).AddHours(7).Date)
            .Select(g => new { Date = g.Key, Amount = g.Sum(w => w.Amount) }).ToListAsync(ct);
        var planned = await Held(fromUtc, toExclusiveUtc).GroupBy(b => (b.EscrowHeldAt ?? b.CreatedAt).AddHours(7).Date)
            .Select(g => new { Date = g.Key, Amount = g.Sum(b => b.PlatformFee < b.EscrowAmount ? b.PlatformFee : b.EscrowAmount) }).ToListAsync(ct);
        var feeMap = fees.ToDictionary(f => f.Date, f => f.Amount);
        var payoutMap = payouts.ToDictionary(p => p.Date, p => p.Amount);
        var plannedMap = planned.ToDictionary(p => p.Date, p => p.Amount);
        return feeMap.Keys.Union(payoutMap.Keys).Union(plannedMap.Keys).OrderBy(d => d)
            .Select(d => new RevenueDailyTotal(d, feeMap.GetValueOrDefault(d), payoutMap.GetValueOrDefault(d), plannedMap.GetValueOrDefault(d))).ToList();
    }

    public async Task<FinanceDetailResponse> GetDetailsAsync(FinanceDetailRequest request, DateTime? fromUtc, DateTime? toExclusiveUtc, CancellationToken ct)
    {
        var query = BuildDetailsQuery(request, fromUtc, toExclusiveUtc);
        var totals = await BuildTotalsQuery(query, request.Kind).SingleOrDefaultAsync(ct);
        var items = await query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToListAsync(ct);
        return new FinanceDetailResponse {
            Kind = request.Kind, Page = request.Page, PageSize = request.PageSize, Items = items,
            TotalCount = totals?.Count ?? 0, TotalAmount = totals?.Amount ?? 0m,
            TotalPlatformFee = totals?.Fee ?? 0m, TotalOwnerAmount = totals?.Owner ?? 0m, TotalRefundAmount = totals?.Refund ?? 0m,
            TotalPaidAmount = totals?.Paid ?? 0m, TotalPendingAmount = totals?.Pending ?? 0m, TotalOutstandingAmount = totals?.Outstanding ?? 0m,
        };
    }

    public async Task<FinanceAlertScan> GetStuckDepositScanAsync(DateTime now, int returningStuckHours, CancellationToken ct)
    {
        var held = db.Bookings.AsNoTracking().Where(b => b.EscrowStatus == "Held" && b.EscrowSettledAt == null);

        var completedMissingCheckout = held.Where(b => b.Status == "Completed"
            && !db.InspectionReports.Any(r => r.BookingId == b.Id && r.Type == "CheckOut"));

        var inProgressOverdue = held.Where(b => b.Status == "InProgress" && b.EndDate < now);

        var returningThreshold = now.AddHours(-Math.Max(1, returningStuckHours));
        var returningStuck = held.Where(b => b.Status == "Returning" && b.UpdatedAt <= returningThreshold);

        var completedAgg = await completedMissingCheckout.GroupBy(b => 1)
            .Select(g => new { Amount = g.Sum(b => b.EscrowAmount), Count = g.Count() }).SingleOrDefaultAsync(ct);
        var inProgressAgg = await inProgressOverdue.GroupBy(b => 1)
            .Select(g => new { Amount = g.Sum(b => b.EscrowAmount), Count = g.Count() }).SingleOrDefaultAsync(ct);
        var returningAgg = await returningStuck.GroupBy(b => 1)
            .Select(g => new { Amount = g.Sum(b => b.EscrowAmount), Count = g.Count() }).SingleOrDefaultAsync(ct);

        return new FinanceAlertScan(
            completedAgg?.Count ?? 0, completedAgg?.Amount ?? 0m,
            inProgressAgg?.Count ?? 0, inProgressAgg?.Amount ?? 0m,
            returningAgg?.Count ?? 0, returningAgg?.Amount ?? 0m,
            await PendingPlatformFeeCountAsync(ct));
    }

    private async Task<int> PendingPlatformFeeCountAsync(CancellationToken ct)
        => await db.Bookings.AsNoTracking()
            .Where(b => b.EscrowSettledAt != null
                && b.EscrowStatus != "Held"
                && ((b.EscrowStatus == "Released" && b.PlatformFee > 0)
                    || (b.EscrowStatus != "Released" && b.CancellationPlatformFee > 0))
                && !db.WalletTransactions.Any(t =>
                    t.IdempotencyKey == "booking_platform_fee_" + b.Id
                    || t.IdempotencyKey == "booking_cancel_platform_fee_" + b.Id))
            .CountAsync(ct);

    internal IQueryable<FinanceEntryResponse> BuildDetailsQuery(FinanceDetailRequest request, DateTime? fromUtc, DateTime? toExclusiveUtc)
    {
        IQueryable<FinanceEntryResponse> query;
        if (request.Kind is "held" or "cancellations")
        {
            var bookings = request.Kind == "held" ? Held(fromUtc, toExclusiveUtc) : Cancellations(fromUtc, toExclusiveUtc);
            var isHeld = request.Kind == "held";
            query = from b in bookings
                join owner in db.Users on b.OwnerId equals owner.Id into owners
                from owner in owners.DefaultIfEmpty()
                join customer in db.Users on b.CustomerId equals customer.Id into customers
                from customer in customers.DefaultIfEmpty()
                let checkOutAt = db.InspectionReports
                    .Where(r => r.BookingId == b.Id && r.Type == "CheckOut")
                    .OrderBy(r => r.CreatedAt)
                    .Select(r => (DateTime?)r.CreatedAt)
                    .FirstOrDefault()
                select new FinanceEntryResponse {
                    // Bind absent fields explicitly so EF can translate shared searches and totals.
                    Id = b.Id, BookingId = b.Id, BookingCode = b.BookingCode,
                    WalletId = null, WithdrawalId = null, UserId = null, UserName = null, TransactionType = null,
                    OccurredAt = isHeld ? b.EscrowHeldAt ?? b.CreatedAt : b.EscrowSettledAt ?? b.UpdatedAt,
                    Status = b.EscrowStatus, Source = isHeld ? null : b.CancellationSource,
                    OwnerId = b.OwnerId, OwnerName = owner == null ? null : owner.FullName,
                    CustomerId = b.CustomerId, CustomerName = customer == null ? null : customer.FullName,
                    Amount = isHeld ? b.EscrowAmount : b.CancellationRefundAmount + b.CancellationForfeitedAmount,
                    // Held: phí sẽ trích khi giải ngân = min(phí, cọc); phần còn lại về chủ xe.
                    PlatformFee = isHeld ? (b.PlatformFee < b.EscrowAmount ? b.PlatformFee : b.EscrowAmount) : b.CancellationPlatformFee,
                    OwnerAmount = isHeld ? (b.PlatformFee < b.EscrowAmount ? b.EscrowAmount - b.PlatformFee : 0m) : b.CancellationOwnerCompensation,
                    RefundAmount = isHeld ? 0m : b.CancellationRefundAmount,
                    Note = isHeld ? null : b.CancelReason,
                    BookingStatus = isHeld ? b.Status : null,
                    BookingEndDate = isHeld ? b.EndDate : null,
                    // Mốc giữ 48h = CompletedAt ?? biên bản check-out (cùng quy tắc với BookingWalletService).
                    EscrowHoldBaseAt = isHeld ? (b.CompletedAt ?? checkOutAt) : null,
                    HasCheckOutReport = isHeld && checkOutAt != null,
                };
        }
        else if (request.Kind == "surcharges")
        {
            var surcharges = db.BookingSurcharges.AsNoTracking().Where(f => f.Status != "Cancelled");
            if (fromUtc.HasValue) surcharges = surcharges.Where(f => f.CreatedAt >= fromUtc.Value);
            if (toExclusiveUtc.HasValue) surcharges = surcharges.Where(f => f.CreatedAt < toExclusiveUtc.Value);
            query = from f in surcharges
                join b in db.Bookings on f.BookingId equals b.Id
                join owner in db.Users on b.OwnerId equals owner.Id into owners
                from owner in owners.DefaultIfEmpty()
                join customer in db.Users on b.CustomerId equals customer.Id into customers
                from customer in customers.DefaultIfEmpty()
                select new FinanceEntryResponse {
                    Id = f.Id, OccurredAt = f.CreatedAt, Status = f.Status,
                    TransactionType = null, Source = f.FeeType,
                    BookingId = f.BookingId, BookingCode = b.BookingCode,
                    WalletId = null, WithdrawalId = null,
                    UserId = null, UserName = null,
                    OwnerId = b.OwnerId, OwnerName = owner == null ? null : owner.FullName,
                    CustomerId = b.CustomerId, CustomerName = customer == null ? null : customer.FullName,
                    Amount = f.Amount, PlatformFee = 0m, OwnerAmount = 0m, RefundAmount = 0m,
                    Note = f.Name,
                };
        }
        else if (request.Kind == "payouts")
        {
            query = from w in Payouts(fromUtc, toExclusiveUtc)
                join user in db.Users on w.UserId equals user.Id into users
                from user in users.DefaultIfEmpty()
                select new FinanceEntryResponse {
                    Id = w.Id, WithdrawalId = w.Id, UserId = w.UserId, UserName = user == null ? null : user.FullName,
                    BookingId = null, BookingCode = null, WalletId = null, TransactionType = null,
                    OwnerId = null, OwnerName = null, CustomerId = null, CustomerName = null,
                    OccurredAt = w.ProcessedAt ?? w.CreatedAt, Amount = w.Amount, Status = w.Status,
                    PlatformFee = 0m, OwnerAmount = 0m, RefundAmount = 0m,
                    Note = w.ProcessNote, Source = w.ExternalTransactionRef,
                };
        }
        else
        {
            var transactions = Transactions(fromUtc, toExclusiveUtc);
            var filterType = request.Kind switch {
                "fees" => WalletTransactionType.PlatformFeeRevenue,
                "owner-earnings" => WalletTransactionType.BookingEarning,
                "refunds" => WalletTransactionType.Refund, _ => request.TransactionType,
            };
            if (!string.IsNullOrWhiteSpace(filterType)) transactions = transactions.Where(t => t.Type == filterType);
            string[] bookingTypes = [WalletTransactionType.PlatformFeeRevenue, WalletTransactionType.BookingEarning,
                WalletTransactionType.BookingPayment, WalletTransactionType.Penalty, WalletTransactionType.DisputeCompensation,
                WalletTransactionType.BookingEarningReversal];
            query = from t in transactions
                join wallet in db.Wallets on t.WalletId equals wallet.Id into wallets
                from wallet in wallets.DefaultIfEmpty()
                join user in db.Users on (wallet == null ? 0 : wallet.UserId) equals user.Id into users
                from user in users.DefaultIfEmpty()
                join booking in db.Bookings on (t.ReferenceId ?? 0) equals booking.Id into bookings
                from booking in bookings.DefaultIfEmpty()
                select new FinanceEntryResponse {
                    Id = t.Id, OccurredAt = t.CreatedAt, TransactionType = t.Type, Status = t.Status,
                    WithdrawalId = null, OwnerId = null, OwnerName = null, CustomerId = null, CustomerName = null,
                    WalletId = t.WalletId, UserId = wallet == null ? null : wallet.UserId,
                    UserName = user == null ? null : user.FullName,
                    BookingId = booking != null && bookingTypes.Contains(t.Type) ? booking.Id : null,
                    BookingCode = booking != null && bookingTypes.Contains(t.Type) ? booking.BookingCode : null,
                    Amount = t.Amount, PlatformFee = t.Type == WalletTransactionType.PlatformFeeRevenue ? t.Amount : 0m,
                    OwnerAmount = t.Type == WalletTransactionType.BookingEarning ? t.Amount : 0m,
                    RefundAmount = t.Type == WalletTransactionType.Refund ? t.Amount : 0m,
                    Source = t.IdempotencyKey.StartsWith("booking_cancel_") ? "Cancellation" : null, Note = t.Note,
                };
        }

        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var keyword = request.Keyword.Trim().ToLower();
            var numericId = long.TryParse(keyword, out var id) ? id : -1;
            query = query.Where(e => e.Id == numericId || e.BookingId == numericId || e.UserId == numericId
                || (e.BookingCode != null && e.BookingCode.ToLower().Contains(keyword))
                || (e.UserName != null && e.UserName.ToLower().Contains(keyword))
                || (e.OwnerName != null && e.OwnerName.ToLower().Contains(keyword))
                || (e.CustomerName != null && e.CustomerName.ToLower().Contains(keyword)));
        }
        return query;
    }

    internal static IQueryable<DetailTotals> BuildTotalsQuery(IQueryable<FinanceEntryResponse> query, string kind)
        => query.GroupBy(e => 1).Select(g => new DetailTotals {
            Count = g.Count(), Amount = kind == "transactions" ? g.Sum(e => Math.Abs(e.Amount)) : g.Sum(e => e.Amount),
            Fee = g.Sum(e => e.PlatformFee), Owner = g.Sum(e => e.OwnerAmount), Refund = g.Sum(e => e.RefundAmount),
            Paid = g.Sum(e => e.Status == "Charged" || e.Status == "PaidExternal" ? e.Amount : 0m),
            Pending = g.Sum(e => e.Status == "ExternalPending" || e.Status == "PendingConfirmation" ? e.Amount : 0m),
            Outstanding = g.Sum(e => e.Status == "Unpaid" ? e.Amount : 0m),
        });

    internal sealed class DetailTotals
    {
        public int Count { get; init; }
        public decimal Amount { get; init; }
        public decimal Fee { get; init; }
        public decimal Owner { get; init; }
        public decimal Refund { get; init; }
        public decimal Paid { get; init; }
        public decimal Pending { get; init; }
        public decimal Outstanding { get; init; }
    }
}
