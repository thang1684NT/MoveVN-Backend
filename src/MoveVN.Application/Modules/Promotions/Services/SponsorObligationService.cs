using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Promotions.Services;

public class SponsorObligationService : ISponsorObligationService
{
    private readonly ISponsorObligationRepository _repo;
    private readonly IPromotionRepository _promoRepo;
    private readonly IPaymentRepository _paymentRepo;
    private readonly IFeeReceivableService? _feeReceivableService;
    private readonly IBookingRepository? _bookingRepo;
    private readonly ISystemConfigService? _systemConfig;
    private readonly IWalletRepository? _walletRepo;
    private readonly ISponsorBudgetRepository? _budgetRepo;

    public SponsorObligationService(
        ISponsorObligationRepository repo,
        IPromotionRepository promoRepo,
        IPaymentRepository paymentRepo,
        IFeeReceivableService? feeReceivableService = null,
        IBookingRepository? bookingRepo = null,
        ISystemConfigService? systemConfig = null,
        IWalletRepository? walletRepo = null,
        ISponsorBudgetRepository? budgetRepo = null)
    {
        _repo = repo;
        _promoRepo = promoRepo;
        _paymentRepo = paymentRepo;
        _feeReceivableService = feeReceivableService;
        _bookingRepo = bookingRepo;
        _systemConfig = systemConfig;
        _walletRepo = walletRepo;
        _budgetRepo = budgetRepo;
    }

    public async Task<SponsorObligation> RecordObligationAsync(
        long bookingId,
        long promotionId,
        string sponsorType,
        decimal discountAmount,
        decimal systemShare,
        string idempotencyKey,
        CancellationToken ct = default)
    {
        var obligation = SponsorObligationLifecycle.CreateObligation(
            bookingId, promotionId, sponsorType, discountAmount, systemShare, idempotencyKey);

        var existing = await _repo.GetByIdempotencyKeyAsync(obligation.IdempotencyKey, ct);
        if (existing is not null)
            throw new ValidationException(["Nghĩa vụ tài trợ đã được ghi nhận (trùng idempotency key)."]);

        await _repo.AddAsync(obligation, ct);
        await _repo.SaveChangesAsync(ct);
        return obligation;
    }

    public async Task<SponsorObligation?> GetByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default)
        => await _repo.GetByIdempotencyKeyAsync(idempotencyKey, ct);

    public async Task<BookingSponsorStatement> GetBookingStatementAsync(long bookingId, CancellationToken ct = default)
    {
        var usages = await _promoRepo.GetUsagesByBookingAsync(bookingId, ct);
        var obligations = await _repo.GetByBookingAsync(bookingId, ct);
        var payments = await _paymentRepo.FindAsync(p => p.BookingId == bookingId, ct);
        var booking = _bookingRepo is null ? null : await _bookingRepo.GetByIdAsync(bookingId, ct);

        var voucherApplied = usages.Sum(u => u.DiscountAmount);
        var ownerShare = usages.Sum(u => u.OwnerPaidAmount);
        var platformShare = usages.Sum(u => u.SystemPaidAmount);
        var voucherCancelled = false;

        // When the promotion usage is gone (e.g. the booking was cancelled, which releases the
        // usage), rebuild the attribution from the persisted sponsor obligation so the statement
        // keeps the original voucher value for reconciliation. Display only — budget, reversal and
        // obligation logic are untouched.
        if (voucherApplied == 0m && ownerShare == 0m && platformShare == 0m && obligations.Count > 0)
        {
            voucherApplied = obligations.Sum(o => o.DiscountAmount);
            ownerShare = obligations.Sum(o => o.OwnerShare);
            platformShare = obligations.Sum(o => o.DiscountAmount - o.OwnerShare);
            voucherCancelled = obligations.All(o =>
                o.Status == SponsorObligationStatus.Cancelled || o.CancelledAmount >= o.DiscountAmount);
        }

        var promotionIds = obligations.Select(o => o.PromotionId).Distinct().ToList();
        var promotionCodeById = promotionIds.Count == 0
            ? new Dictionary<long, string>()
            : (await _promoRepo.GetByIdsAsync(promotionIds, ct)).ToDictionary(p => p.Id, p => p.Code);

        var obligatedTotal = obligations.Sum(o => o.ObligatedAmount);
        var paidTotal = obligations.Sum(o => o.PaidAmount);
        var cancelledTotal = obligations.Sum(o => o.CancelledAmount);

        var feeDue = booking?.PlatformFee ?? 0m;
        var escrow = booking?.EscrowAmount ?? 0m;
        var feeCollected = booking is null ? 0m : Math.Min(Math.Max(feeDue, 0m), Math.Max(escrow, 0m));

        var receivable = _feeReceivableService is null
            ? null
            : await _feeReceivableService.GetByBookingAsync(bookingId, ct);
        var receivablePayments = _feeReceivableService is null
            ? new List<BookingFeeReceivablePayment>()
            : await _feeReceivableService.GetPaymentsAsync(bookingId, ct);

        var escrowStatus = booking?.EscrowStatus;
        var payoutStatus = escrowStatus switch
        {
            "Released" => "Released",
            "Refunded" or "PartiallyForfeited" or "Forfeited" => "RefundedOrCancelled",
            "Held" => "Held",
            _ => "Unknown",
        };

        // Verified sponsor cash comes from the real ledger (positive SponsorSubsidy
        // transfers for this booking) — never inferred from obligation state.
        decimal? sponsorPaid = null;
        var sponsorPaidStatus = SponsorPaidStatuses.NotTracked;
        if (_walletRepo is not null)
        {
            var subsidyTx = await _walletRepo.FindTransactionsAsync(
                t => t.ReferenceId == bookingId
                    && t.Type == WalletTransactionType.SponsorSubsidy
                    && t.Amount > 0m, ct);
            sponsorPaid = subsidyTx.Sum(t => t.Amount);
            sponsorPaidStatus = SponsorPaidStatuses.Tracked;
        }

        return new BookingSponsorStatement
        {
            BookingId = bookingId,
            AttributedDiscount = voucherApplied,
            AttributedOwnerShare = ownerShare,
            AttributedSystemShare = platformShare,
            VerifiedCollected = VerifiedBookingCollections.NetVerified(payments, bookingId),
            SponsorPaid = sponsorPaid,
            SponsorPaidStatus = sponsorPaidStatus,
            Obligations = obligations.Select(o => new SponsorObligationLine
            {
                Id = o.Id,
                PromotionId = o.PromotionId,
                PromotionCode = promotionCodeById.TryGetValue(o.PromotionId, out var code) ? code : null,
                SponsorType = o.SponsorType,
                DiscountAmount = o.DiscountAmount,
                OwnerShare = o.OwnerShare,
                ObligatedAmount = o.ObligatedAmount,
                EligibleAmount = o.EligibleAmount,
                PaidAmount = o.PaidAmount,
                CancelledAmount = o.CancelledAmount,
                Status = o.Status,
            }).ToList(),
            VoucherApplied = voucherApplied,
            OwnerShareOfVoucher = ownerShare,
            PlatformShareOfVoucher = platformShare,
            VoucherCancelled = voucherCancelled,
            SponsorObligationAmount = obligatedTotal,
            SponsorPaidAmount = sponsorPaid ?? 0m,
            SponsorRemainingToPay = Math.Max(obligatedTotal - paidTotal - cancelledTotal, 0m),
            PlatformFeeDue = feeDue,
            PlatformFeeCollected = feeCollected,
            FeeReceivableDue = receivable?.AmountDue ?? 0m,
            FeeReceivableCollected = receivable?.AmountCollected ?? 0m,
            FeeReceivableWaived = receivablePayments
                .Where(p => p.Method == FeeReceivableService.WaiverMethod)
                .Sum(p => p.Amount),
            FeeReceivableOutstanding = receivable?.AmountOutstanding ?? 0m,
            FeeReceivableStatus = receivable?.Status,
            EscrowStatus = escrowStatus,
            EscrowAmount = escrow,
            EscrowSettledAt = booking?.EscrowSettledAt,
            PayoutStatus = payoutStatus,
        };
    }

    public async Task<SponsorBudgetSnapshot> GetBudgetSnapshotAsync(CancellationToken ct = default)
    {
        var flag = _systemConfig is not null
            && await _systemConfig.GetBoolAsync(SystemConfigKeys.SponsorSystemSharedEnabled, false, ct);
        var record = _systemConfig is not null
            && await _systemConfig.GetBoolAsync(SystemConfigKeys.SponsorObligationRecording, false, ct);
        var budgetTotal = _systemConfig is null ? 0m
            : await _systemConfig.GetDecimalAsync(SystemConfigKeys.SponsorBudgetTotal, 0m, ct);
        var periodDays = _systemConfig is null ? 30
            : await _systemConfig.GetIntAsync(SystemConfigKeys.SponsorBudgetPeriodDays, 30, ct);
        var perVoucherCap = _systemConfig is null ? 0m
            : await _systemConfig.GetDecimalAsync(SystemConfigKeys.SponsorMaxPerVoucher, 0m, ct);

        var periodStart = SponsorBudgetGate.PeriodStart(DateTime.UtcNow, periodDays);
        var committed = _budgetRepo is not null
            ? await _budgetRepo.GetCommittedAsync(SponsorBudgetGate.PeriodKey(DateTime.UtcNow, periodDays), ct)
            : await _repo.GetCommittedTotalSinceAsync(periodStart, ct);
        var spent = await _repo.GetPaidTotalSinceAsync(periodStart, ct);

        return new SponsorBudgetSnapshot
        {
            FeatureEnabled = flag,
            RecordObligationEnabled = record,
            BudgetTotal = budgetTotal,
            BudgetCommitted = committed,
            BudgetSpent = spent,
            BudgetRemaining = budgetTotal > 0m ? Math.Max(budgetTotal - committed, 0m) : 0m,
            BudgetPeriodDays = periodDays,
            PeriodStart = periodStart,
            MaxPerVoucher = perVoucherCap,
        };
    }
}
