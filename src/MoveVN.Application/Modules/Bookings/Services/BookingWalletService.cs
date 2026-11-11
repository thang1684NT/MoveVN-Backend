using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace MoveVN.Application.Modules.Bookings.Services;

public class BookingWalletService : IBookingWalletService
{
    private readonly IWalletRepository _walletRepo;
    private readonly IPaymentRepository _paymentRepo;
    private readonly IDisputeRepository _disputeRepository;
    private readonly IUserRepository _userRepo;
    private readonly IPayOsService _payOsService;
    private readonly IBookingRepository _bookingRepo;
    private readonly IPlatformWalletService _platformWallet;
    private readonly IRedisLockService _lockService;
    private readonly ILogger<BookingWalletService> _logger;
    private readonly IAuditLogService _auditLog;
    private readonly IWithdrawalRepository? _withdrawalRepo;
    private readonly IFeeReceivableService? _feeReceivableService;
    private readonly ISponsorDisbursementService? _sponsorDisbursementService;
    private readonly ISponsorObligationRepository? _sponsorObligationRepo;
    private readonly ISponsorBudgetRepository? _sponsorBudgetRepo;

    public BookingWalletService(
        IWalletRepository walletRepo,
        IPaymentRepository paymentRepo,
        IDisputeRepository disputeRepository,
        IUserRepository userRepo,
        IPayOsService payOsService,
        IBookingRepository bookingRepo,
        IPlatformWalletService platformWallet,
        IRedisLockService lockService,
        ILogger<BookingWalletService> logger,
        IAuditLogService auditLog,
        IWithdrawalRepository? withdrawalRepo = null,
        IFeeReceivableService? feeReceivableService = null,
        ISponsorDisbursementService? sponsorDisbursementService = null,
        ISponsorObligationRepository? sponsorObligationRepo = null,
        ISponsorBudgetRepository? sponsorBudgetRepo = null)
    {
        _walletRepo = walletRepo;
        _paymentRepo = paymentRepo;
        _disputeRepository = disputeRepository;
        _userRepo = userRepo;
        _payOsService = payOsService;
        _bookingRepo = bookingRepo;
        _platformWallet = platformWallet;
        _lockService = lockService;
        _logger = logger;
        _auditLog = auditLog;
        _withdrawalRepo = withdrawalRepo;
        _feeReceivableService = feeReceivableService;
        _sponsorDisbursementService = sponsorDisbursementService;
        _sponsorObligationRepo = sponsorObligationRepo;
        _sponsorBudgetRepo = sponsorBudgetRepo;
    }

    public async Task<decimal> GetPaidDepositAmountAsync(long bookingId, CancellationToken ct = default)
    {
        var booking = await _bookingRepo.GetByIdAsync(bookingId, ct);
        return booking is { EscrowStatus: "Held", EscrowSettledAt: null }
            ? Math.Max(booking.EscrowAmount, 0m) : 0m;
    }

    public async Task<decimal> GetOutstandingBalanceAsync(Booking booking, CancellationToken ct = default)
    {
        // NetVerified already subtracts per-payment refunds and ignores Pending /
        // Expired / Cancelled / Failed links, so a created-but-unpaid link is not
        // mistaken for money in hand.
        var payments = await _paymentRepo.FindAsync(p => p.BookingId == booking.Id, ct);
        var collected = VerifiedBookingCollections.NetVerified(payments, booking.Id);
        return RemainingBalanceCalculator.ComputeOutstanding(booking.TotalAmount, collected, 0m);
    }

    public BookingCancellationQuote BuildCancellationQuote(Booking booking, decimal paidDeposit, DateTime now)
    {
        var cancellableStatuses = new[] { "Pending", "Approved", "DepositPaid" };
        var canCancel = cancellableStatuses.Contains(booking.Status) && now < booking.StartDate;

        // The cancellation policy applies to the actual deposit only. If the customer
        // prepaid rent (remaining balance / deposit top-up), that excess is not a
        // deposit and must be returned in full — otherwise a 0% tier would keep money
        // the customer never agreed to forfeit.
        var policyBase = Math.Min(Math.Max(paidDeposit, 0m), Math.Max(booking.DepositAmount, 0m));
        var prepaidExcess = Math.Max(paidDeposit - policyBase, 0m);
        var calculation = BookingCancellationPolicy.Calculate(policyBase, booking.StartDate, now);
        var message = canCancel
            ? paidDeposit > 0 ? calculation.PolicyMessage : "Booking chưa thanh toán cọc nên được hủy miễn phí."
            : now >= booking.StartDate
                ? "Đã đến giờ nhận xe, booking không thể hủy theo chính sách thông thường."
                : "Booking ở trạng thái hiện tại không thể hủy.";

        return new BookingCancellationQuote
        {
            BookingId = booking.Id,
            CanCancel = canCancel,
            HasPaidDeposit = paidDeposit > 0,
            PaidDepositAmount = paidDeposit,
            RefundPercent = paidDeposit > 0 ? calculation.RefundPercent : 100,
            RefundAmount = calculation.RefundAmount + prepaidExcess,
            ForfeitedAmount = calculation.ForfeitedAmount,
            HoursBeforePickup = Math.Max((booking.StartDate - now).TotalHours, 0),
            PolicyMessage = message,
        };
    }

    public BookingCancellationQuote BuildContractOverdueQuote(Booking booking, decimal paidDeposit, DateTime now, string? policyMessage = null)
    {
        // Overdue do chưa ký đủ hợp đồng trước giờ nhận xe KHÔNG phải lỗi của khách
        // (Owner chưa ký / OTP không tới / khách không thể hoàn tất kịp). Hoàn 100% tiền cọc,
        // KHÔNG tính theo BookingCancellationPolicy theo số ngày: tại thời điểm Overdue luôn có
        // now >= StartDate nên chính sách theo ngày luôn trả 0% (bug cũ áp nhầm mức này).
        return new BookingCancellationQuote
        {
            BookingId = booking.Id,
            CanCancel = true,
            HasPaidDeposit = paidDeposit > 0m,
            PaidDepositAmount = paidDeposit,
            RefundPercent = 100,
            RefundAmount = paidDeposit,
            ForfeitedAmount = 0m,
            HoursBeforePickup = Math.Max((booking.StartDate - now).TotalHours, 0),
            PolicyMessage = policyMessage ?? "Booking bị hủy do quá hạn ký hợp đồng: hoàn 100% tiền cọc cho khách hàng."
        };
    }

    public BookingCancellationQuote BuildAutoCancellationQuote(
        Booking booking,
        decimal paidDeposit,
        DateTime now,
        bool customerFault,
        bool ownerFault,
        bool pickupDelayed)
    {
        // Khách KHÔNG có lỗi (xe chuyến trước trả muộn, hoặc chủ xe lỗi) → hoàn 100%.
        // Chỉ khi lỗi thuộc về khách mới áp chính sách theo số ngày.
        // Quy tắc thống nhất này chặn việc cùng một booking bị 2 job tự động xử lý
        // với 2 kết luận khác nhau (100% hoàn vs khấu trừ toàn bộ).
        var fullRefund = pickupDelayed || ownerFault || !customerFault;
        if (fullRefund)
        {
            var message = pickupDelayed
                ? "Xe chưa sẵn sàng do chuyến trước trả muộn: hoàn toàn bộ cọc, không phạt khách."
                : ownerFault
                    ? "Chủ xe không hoàn tất nghĩa vụ trước giờ nhận xe: hoàn 100% tiền cọc cho khách hàng."
                    : "Booking bị hủy mà khách hàng không có lỗi: hoàn 100% tiền cọc.";
            return BuildContractOverdueQuote(booking, paidDeposit, now, message);
        }

        return BuildCancellationQuote(booking, paidDeposit, now);
    }

    public async Task ReleaseCompletedEscrowAsync(
        Booking booking,
        DateTime settledAt,
        CancellationToken ct = default)
    {
        if (booking.Status != "Completed"
            || booking.EscrowStatus != "Held" || booking.EscrowSettledAt.HasValue
            || await _walletRepo.TransactionExistsAsync($"booking_escrow_owner_release_{booking.Id}", ct))
            return;

        // Khóa quyết toán theo booking: serialize bấm tay (RequestSettlement) với job auto
        // và các lần retry, tránh 2 luồng cùng chia escrow + gọi PayOS payout 2 lần.
        // Key idempotency + unique index vẫn là lớp bảo vệ cuối nếu lock tuột giữa chừng.
        var settleLock = await _lockService.AcquireLockAsync($"booking:settle:{booking.Id}", TimeSpan.FromSeconds(30), ct);
        if (settleLock is null)
            throw new ValidationException(["Booking đang được quyết toán ở nơi khác, vui lòng thử lại."]);

        try
        {
            // Re-check trong lock: luồng khác có thể đã quyết toán xong trong lúc chờ lock.
            if (booking.EscrowStatus == "Released"
                || await _walletRepo.TransactionExistsAsync($"booking_escrow_owner_release_{booking.Id}", ct))
                return;
            if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, ct))
                throw new ValidationException(["Đang có tranh chấp, chưa thể giải ngân booking."]);

            // Never pay the owner out of the deposit while the customer still owes the
            // rent. Without this gate a 20% deposit is released as if it were the whole
            // trip, shortchanging the owner and closing collection before the balance
            // is actually paid. Manual paths throw a clear error before reaching here;
            // background paths skip the booking instead of failing the whole batch.
            var outstanding = await GetOutstandingBalanceAsync(booking, ct);
            if (outstanding > 0m)
            {
                await _auditLog.LogAsync(null, "System", "Booking.EscrowReleaseHeld", "Booking", booking.Id,
                    "Held", System.Text.Json.JsonSerializer.Serialize(new
                    {
                        reason = "CustomerOutstandingBalance",
                        outstanding,
                        booking.TotalAmount,
                        settledAt,
                    }), ct: ct);
                _logger.LogWarning(
                    "Escrow release skipped for booking {BookingId}: customer still owes {Outstanding:N0}đ.",
                    booking.Id, outstanding);
                return;
            }

        // Cọc = tiền thuê trả trước: khi hoàn tất, toàn bộ escrow là của chủ xe sau khi trừ
        // phí nền tảng. Không trừ bồi thường tranh chấp, hoàn cọc hay phạt trễ từ escrow —
        // các khoản đó chuyển qua ví của chính bên trả tiền (xem TransferBetweenUsersAsync).
        // Phí nền tảng KHÔNG ghi trong transaction này (tiền người dùng all-or-nothing);
        // caller gọi TrySettlePlatformFeeAsync sau khi commit để ghi doanh thu sàn riêng.
        var escrowAmount = booking.EscrowAmount;
        if (escrowAmount <= 0m)
            throw new ValidationException(["Không có tiền escrow thực thu để giải ngân; cần đối soát booking."]);
        // Phần tài trợ do SÀN chịu cho voucher (0 với voucher OWNER): lấy từ nghĩa vụ đã ghi.
        var sponsorSubsidy = 0m;
        if (_sponsorObligationRepo is not null)
        {
            var obligation = await _sponsorObligationRepo
                .GetByIdempotencyKeyAsync($"sponsor_obligation_{booking.Id}", ct);
            if (obligation is not null && obligation.Status != SponsorObligationStatus.Cancelled)
                sponsorSubsidy = Math.Max(
                    obligation.ObligatedAmount - obligation.PaidAmount - obligation.CancelledAmount, 0m);
        }

        var settlement = SponsorSettlementCalculator.Compute(escrowAmount, booking.PlatformFee, sponsorSubsidy);

        // D3: khoản phí sàn còn thiếu phải được tất toán TRƯỚC khi giải ngân cuối cùng.
        if (_feeReceivableService is not null && settlement.FeeReceivable > 0m)
        {
            var receivable = await _feeReceivableService.GetByBookingAsync(booking.Id, ct);
            receivable ??= await _feeReceivableService.EnsureReceivableAsync(
                booking.Id, booking.OwnerId, settlement.FeeReceivable,
                $"booking_fee_receivable_{booking.Id}", ct);

            if (receivable is not null && receivable.AmountOutstanding > 0m)
            {
                await _auditLog.LogAsync(null, "System", "Booking.EscrowReleaseHeld", "Booking", booking.Id,
                    "Held", System.Text.Json.JsonSerializer.Serialize(new
                    {
                        reason = "FeeReceivableOutstanding",
                        feeReceivable = settlement.FeeReceivable,
                        outstanding = receivable.AmountOutstanding,
                        settledAt,
                    }), ct: ct);
                return;
            }
        }

        // D2: phần tài trợ phải được cấp đủ từ ví nền tảng trước khi giải ngân.
        if (sponsorSubsidy > 0m && _sponsorDisbursementService is not null)
        {
            var gateWallet = await _platformWallet.GetOrCreatePlatformWalletAsync(settledAt, ct);
            await _bookingRepo.SaveChangesAsync(ct);
            gateWallet = (await _walletRepo.FindAsync(w => w.UserId == gateWallet.UserId, ct)).FirstOrDefault()
                ?? gateWallet;
            var fundingDecision = SponsorFundingGate.Evaluate(
                sponsorSubsidy, gateWallet.Balance + settlement.PlatformFeeCollected,
                $"sponsor_disbursement_{booking.Id}");
            if (fundingDecision.Outcome == SponsorFundingOutcome.HoldPending)
            {
                await _auditLog.LogAsync(null, "System", "Booking.EscrowReleaseHeld", "Booking", booking.Id,
                    "Held", System.Text.Json.JsonSerializer.Serialize(new
                    {
                        reason = "SponsorFundingShortfall",
                        subsidy = sponsorSubsidy,
                        shortfall = fundingDecision.Shortfall,
                        settledAt,
                    }), ct: ct);
                return;
            }
        }

        await CreditPlatformFeeToAdminAsync(booking, settledAt, ct, settlement.PlatformFeeCollected);

        var disbursedSubsidy = 0m;
        if (sponsorSubsidy > 0m && _sponsorDisbursementService is not null)
        {
            var disb = await _sponsorDisbursementService.DisburseAsync(
                booking.Id, booking.OwnerId, sponsorSubsidy, settledAt, ct);
            if (disb.Outcome == SponsorDisbursementOutcome.Disbursed)
                disbursedSubsidy = disb.Amount;
            else if (disb.Outcome != SponsorDisbursementOutcome.AlreadyDisbursed)
            {
                await _auditLog.LogAsync(null, "System", "Booking.EscrowReleaseHeld", "Booking", booking.Id,
                    "Held", System.Text.Json.JsonSerializer.Serialize(new
                    {
                        reason = "SponsorDisbursementFailed",
                        outcome = disb.Outcome.ToString(),
                        settledAt,
                    }), ct: ct);
                return;
            }
        }

        var ownerEscrowCredit = settlement.OwnerEscrowCredit;
        if (ownerEscrowCredit > 0m)
        {
            var ownerWallet = (await _walletRepo.FindAsync(wallet => wallet.UserId == booking.OwnerId, ct)).FirstOrDefault();
            if (ownerWallet is null)
            {
                ownerWallet = new Wallet { UserId = booking.OwnerId };
                await _walletRepo.AddAsync(ownerWallet, ct);
                await _bookingRepo.SaveChangesAsync(ct);
            }

            ownerWallet.Balance += ownerEscrowCredit;
            ownerWallet.TotalEarned += ownerEscrowCredit;
            ownerWallet.UpdatedAt = settledAt;
            _walletRepo.Update(ownerWallet);
            await _walletRepo.AddTransactionAsync(new WalletTransaction
            {
                WalletId = ownerWallet.Id,
                Type = WalletTransactionType.BookingEarning,
                Amount = ownerEscrowCredit,
                BalanceAfter = ownerWallet.Balance,
                ReferenceId = booking.Id,
                IdempotencyKey = $"booking_escrow_owner_release_{booking.Id}",
                Note = $"Thu nhập từ booking {booking.BookingCode}: +{ownerEscrowCredit:N0}đ (Phí nền tảng: {settlement.PlatformFeeCollected:N0}đ)",
                Status = "Completed",
                CreatedAt = settledAt,
            }, ct);
        }

        var payoutTotal = ownerEscrowCredit + disbursedSubsidy;
        if (payoutTotal > 0m)
        {
            await AutoPayoutToOwnerAsync(booking, payoutTotal, ct);
        }

        booking.EscrowAmount = escrowAmount;
        booking.EscrowStatus = "Released";
        booking.EscrowSettledAt = settledAt;
        _bookingRepo.Update(booking);

        // Budget reservation lifecycle: the money is now definitively spent, so the
        // reservation stops being "Held". Idempotent (WHERE status = 'Held') and does
        // not touch the period counter — the budget stays consumed, as intended.
        if (_sponsorBudgetRepo is not null)
        {
            await _sponsorBudgetRepo.CommitByBookingAsync(booking.Id, ct);
        }

        await _auditLog.LogAsync(null, "System", "Booking.EscrowRelease", "Booking", booking.Id,
            "Held", System.Text.Json.JsonSerializer.Serialize(new
            {
                escrowAmount,
                platformFee = settlement.PlatformFeeCollected,
                sponsorSubsidy = disbursedSubsidy,
                ownerAmount = ownerEscrowCredit,
                payoutTotal,
                settledAt,
            }), ct: ct);
        }
        finally
        {
            await _lockService.ReleaseLockAsync(settleLock, ct);
        }
    }

    public async Task ApplyCancellationWalletSettlementAsync(
        Booking booking,
        BookingCancellationQuote quote,
        DateTime cancelledAt,
        CancellationToken ct = default,
        string cancellationSource = "Customer")
    {
        if (!quote.HasPaidDeposit || quote.PaidDepositAmount <= 0m)
            return;

        if (booking.EscrowStatus != "Held" || booking.EscrowSettledAt.HasValue)
            return;
        if (quote.PaidDepositAmount != booking.EscrowAmount)
            throw new ValidationException(["Số tiền cọc đã thay đổi; vui lòng tải lại trước khi hủy."]);

        // Policy applies to the deposit portion; any prepaid rent above the deposit
        // (remaining-balance or extension top-up) is refunded in full.
        var policyBase = Math.Min(Math.Max(quote.PaidDepositAmount, 0m), Math.Max(booking.DepositAmount, 0m));
        var prepaidExcess = Math.Max(quote.PaidDepositAmount - policyBase, 0m);
        var policySettlement = EscrowSettlementCalculator.ForCancellation(policyBase, quote.RefundPercent);
        var settlement = policySettlement with
        {
            RefundAmount = policySettlement.RefundAmount + prepaidExcess,
        };
        booking.CancellationRefundAmount = settlement.RefundAmount;
        booking.CancellationForfeitedAmount = settlement.ForfeitedAmount;
        booking.CancellationOwnerCompensation = settlement.OwnerAmount;
        booking.CancellationPlatformFee = settlement.PlatformFee;
        booking.CancellationPolicyTier = quote.RefundPercent switch
        {
            100 => "AtLeast7Days",
            50 => "From3To7Days",
            _ => "LessThan3Days"
        };
        booking.CancellationSource = cancellationSource;
        booking.EscrowStatus = settlement.RefundAmount == quote.PaidDepositAmount
            ? "Refunded"
            : settlement.RefundAmount > 0m ? "PartiallyForfeited" : "Forfeited";
        booking.EscrowSettledAt = cancelledAt;

        // Escrow thật: khi hủy, tiền cọc đang được GIỮ ở platform (EscrowStatus="Held").
        // Phân bổ trực tiếp từ escrow theo chính sách — không cần reversal ví owner/admin
        // vì không có khoản nào được credit sớm lúc thanh toán cọc.

        if (settlement.OwnerAmount > 0m
            && !await _walletRepo.TransactionExistsAsync($"booking_cancel_compensation_{booking.Id}", ct))
        {
            var ownerWallet = (await _walletRepo.FindAsync(w => w.UserId == booking.OwnerId, ct)).FirstOrDefault();
            if (ownerWallet is null)
            {
                ownerWallet = new Wallet { UserId = booking.OwnerId };
                await _walletRepo.AddAsync(ownerWallet, ct);
                await _bookingRepo.SaveChangesAsync(ct);
            }

            ownerWallet.Balance += settlement.OwnerAmount;
            ownerWallet.TotalEarned += settlement.OwnerAmount;
            ownerWallet.UpdatedAt = cancelledAt;
            _walletRepo.Update(ownerWallet);
            await _walletRepo.AddTransactionAsync(new WalletTransaction
            {
                WalletId = ownerWallet.Id,
                Type = WalletTransactionType.BookingEarning,
                Amount = settlement.OwnerAmount,
                BalanceAfter = ownerWallet.Balance,
                ReferenceId = booking.Id,
                IdempotencyKey = $"booking_cancel_compensation_{booking.Id}",
                Note = $"Bồi hoàn do khách hủy booking {booking.BookingCode}",
                Status = "Completed",
                CreatedAt = cancelledAt,
            }, ct);
        }

        if (settlement.RefundAmount > 0m
            && !await _walletRepo.TransactionExistsAsync($"booking_cancellation_refund_{booking.Id}", ct))
        {
            var customerWallet = (await _walletRepo.FindAsync(w => w.UserId == booking.CustomerId, ct)).FirstOrDefault();
            if (customerWallet is null)
            {
                customerWallet = new Wallet { UserId = booking.CustomerId };
                await _walletRepo.AddAsync(customerWallet, ct);
                await _bookingRepo.SaveChangesAsync(ct);
            }

            customerWallet.Balance += settlement.RefundAmount;
            customerWallet.TotalSpent = Math.Max(customerWallet.TotalSpent - settlement.RefundAmount, 0m);
            customerWallet.UpdatedAt = cancelledAt;
            _walletRepo.Update(customerWallet);
            await _walletRepo.AddTransactionAsync(new WalletTransaction
            {
                WalletId = customerWallet.Id,
                Type = WalletTransactionType.Refund,
                Amount = settlement.RefundAmount,
                BalanceAfter = customerWallet.Balance,
                ReferenceId = booking.Id,
                IdempotencyKey = $"booking_cancellation_refund_{booking.Id}",
                Note = $"Hoàn {quote.RefundPercent}% tiền cọc booking {booking.BookingCode}",
                Status = "Completed",
                CreatedAt = cancelledAt,
            }, ct);
        }

        // Bước ghi phí nền tảng CỐ Ý không nằm trong transaction này:
        // tiền hoàn khách + bồi thường chủ xe là TIỀN NGƯỜI DÙNG (all-or-nothing),
        // phí nền tảng chỉ là doanh thu sàn — caller gọi TrySettlePlatformFeeAsync
        // SAU KHI transaction này commit, lỗi cấu hình ví nền tảng không kéo sập hoàn cọc.
        // Số phí vẫn được ghi trên booking (CancellationPlatformFee) để job đối soát thu lại.

        var paidPayments = await _paymentRepo.FindAsync(
            p => p.BookingId == booking.Id
                && (p.Type == "BookingDeposit"
                    || p.Type == "BookingDepositTopUp"
                    || p.Type == PaymentService.BookingBalanceType)
                && p.Status == PaymentStatus.Paid,
            ct);
        // Allocate the refund to prepaid rent first (it is always returned in full),
        // then to the deposit that the policy actually governs. Multiple Paid rows can
        // exist because of webhook retries, so never stamp the full refund on each.
        var refundRemaining = settlement.RefundAmount;
        foreach (var payment in paidPayments
                     .OrderBy(p => p.Type == PaymentService.BookingBalanceType ? 0
                         : p.Type == "BookingDepositTopUp" ? 1 : 2)
                     .ThenBy(p => p.PaidAt ?? p.CreatedAt)
                     .ThenBy(p => p.Id))
        {
            var alreadyRefunded = payment.RefundedAmount;
            var refundableForPayment = Math.Max(payment.Amount - alreadyRefunded, 0m);
            var refundForPayment = Math.Min(refundRemaining, refundableForPayment);
            payment.RefundedAmount = alreadyRefunded + refundForPayment;
            refundRemaining -= refundForPayment;
            payment.RefundedAt = payment.RefundedAmount > 0m ? cancelledAt : null;
            if (payment.RefundedAmount == payment.Amount)
                payment.Status = PaymentStatus.Refunded;
            else if (payment.RefundedAmount > 0m)
                payment.Status = PaymentStatus.PartiallyRefunded;
            payment.Note = $"Khách hủy booking: hoàn {quote.RefundPercent}% tiền cọc, hoàn đủ phần thuê trả trước.";
            _paymentRepo.Update(payment);
        }

        await _auditLog.LogAsync(null, "System", "Booking.CancellationSettle", "Booking", booking.Id,
            "Held", System.Text.Json.JsonSerializer.Serialize(new
            {
                refundAmount = settlement.RefundAmount,
                forfeitedAmount = settlement.ForfeitedAmount,
                ownerCompensation = settlement.OwnerAmount,
                platformFee = settlement.PlatformFee,
                escrowStatus = booking.EscrowStatus,
                cancellationSource,
                cancelledAt,
            }), ct: ct);
    }

    public async Task<decimal> CreditPlatformFeeToAdminAsync(
        Booking booking,
        DateTime completedAt,
        CancellationToken ct,
        decimal? amountOverride = null,
        string? note = null)
    {
        var feeAmount = amountOverride
            ?? Math.Min(Math.Max(booking.PlatformFee, 0m), Math.Max(booking.DepositAmount, 0m));
        var idempotencyKey = $"booking_platform_fee_{booking.Id}";
        if (feeAmount <= 0m || await _walletRepo.TransactionExistsAsync(idempotencyKey, ct))
        {
            return 0m;
        }

        var adminWallet = await _platformWallet.GetOrCreatePlatformWalletAsync(completedAt, ct);
        await _bookingRepo.SaveChangesAsync(ct);
        adminWallet = (await _walletRepo.FindAsync(w => w.UserId == adminWallet.UserId, ct)).FirstOrDefault() ?? adminWallet;

        adminWallet.Balance += feeAmount;
        adminWallet.TotalEarned += feeAmount;
        adminWallet.UpdatedAt = completedAt;
        _walletRepo.Update(adminWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = adminWallet.Id,
            Type = WalletTransactionType.PlatformFeeRevenue,
            Amount = feeAmount,
            BalanceAfter = adminWallet.Balance,
            ReferenceId = booking.Id,
            IdempotencyKey = idempotencyKey,
            Note = note ?? $"Phí nền tảng từ booking {booking.BookingCode}: {feeAmount:N0}đ (Chủ xe nhận: {Math.Max((booking.EscrowAmount > 0m ? booking.EscrowAmount : booking.DepositAmount) - feeAmount, 0m):N0}đ)",
            Status = "Completed"
        }, ct);

        await _auditLog.LogAsync(null, "System", "Wallet.PlatformFee", "Wallet", adminWallet.Id,
            null, System.Text.Json.JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                feeAmount,
            }), ct: ct);

        return feeAmount;
    }

    /// <summary>
    /// Phí nền tảng PHẢI thu cho một booking đã quyết toán escrow, kèm idempotency key tương ứng.
    /// Hủy: dùng CancellationPlatformFee đã ghi khi quyết toán. Giải ngân: tính lại từ escrow + phí cấu hình.
    /// </summary>
    private static (decimal Fee, string Key, string Note) DescribeOwedPlatformFee(Booking booking)
    {
        if (booking.EscrowSettledAt is null || booking.EscrowStatus == "Held")
            return (0m, string.Empty, string.Empty);

        if (booking.EscrowStatus == "Released")
        {
            var fee = Math.Min(Math.Max(booking.PlatformFee, 0m), Math.Max(booking.EscrowAmount, 0m));
            return (fee, $"booking_platform_fee_{booking.Id}",
                $"Phí nền tảng từ booking {booking.BookingCode}: {fee:N0}đ");
        }

        // Trạng thái hủy đã phân bổ escrow: Refunded / PartiallyForfeited / Forfeited.
        var cancellationFee = Math.Max(booking.CancellationPlatformFee, 0m);
        return (cancellationFee, $"booking_cancel_platform_fee_{booking.Id}",
            $"Phí nền tảng giữ lại khi hủy booking {booking.BookingCode}");
    }

    public async Task<bool> TrySettlePlatformFeeAsync(Booking booking, DateTime settledAt, CancellationToken ct = default)
    {
        var (feeAmount, idempotencyKey, note) = DescribeOwedPlatformFee(booking);
        if (feeAmount <= 0m || string.IsNullOrEmpty(idempotencyKey))
            return true;
        if (await _walletRepo.TransactionExistsAsync(idempotencyKey, ct))
            return true;

        try
        {
            await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
            {
                if (await _walletRepo.TransactionExistsAsync(idempotencyKey, innerCt))
                    return;

                var adminWallet = await _platformWallet.TryGetOrCreatePlatformWalletAsync(settledAt, innerCt);
                if (adminWallet is null)
                    throw new ValidationException(["Chưa cấu hình ví nền tảng hợp lệ (platform_wallet_user_id)."]);
                await _bookingRepo.SaveChangesAsync(innerCt);
                adminWallet = (await _walletRepo.FindAsync(w => w.UserId == adminWallet.UserId, innerCt)).FirstOrDefault() ?? adminWallet;

                adminWallet.Balance += feeAmount;
                adminWallet.TotalEarned += feeAmount;
                adminWallet.UpdatedAt = settledAt;
                _walletRepo.Update(adminWallet);
                await _walletRepo.AddTransactionAsync(new WalletTransaction
                {
                    WalletId = adminWallet.Id,
                    Type = WalletTransactionType.PlatformFeeRevenue,
                    Amount = feeAmount,
                    BalanceAfter = adminWallet.Balance,
                    ReferenceId = booking.Id,
                    IdempotencyKey = idempotencyKey,
                    Note = note,
                    Status = "Completed",
                    CreatedAt = settledAt,
                }, innerCt);
                await _bookingRepo.SaveChangesAsync(innerCt);

                await _auditLog.LogAsync(null, "System", "Wallet.PlatformFee", "Wallet", adminWallet.Id,
                    null, System.Text.Json.JsonSerializer.Serialize(new
                    {
                        bookingId = booking.Id,
                        bookingCode = booking.BookingCode,
                        feeAmount,
                    }), ct: innerCt);
            }, ct);
            return true;
        }
        catch (Exception exception)
        {
            // KHÔNG ném exception ra ngoài: tiền khách/chủ xe đã quyết toán xong trong transaction
            // riêng; phí nền tảng là doanh thu sàn — ghi log rõ lý do và để job đối soát thu lại sau.
            var reason = exception is ValidationException validation
                ? string.Join("; ", validation.Errors)
                : exception.Message;
            _logger.LogError(exception,
                "Không thể ghi phí nền tảng {FeeAmount:N0}đ cho booking {BookingId} ({BookingCode}): {Reason}. " +
                "Tiền khách/chủ xe đã quyết toán xong; phí nền tảng sẽ được job đối soát thu lại sau khi sửa cấu hình ví nền tảng.",
                feeAmount, booking.Id, booking.BookingCode, reason);
            return false;
        }
    }

    public async Task<int> CollectPendingPlatformFeesAsync(int batchSize, CancellationToken ct = default)
    {
        var candidates = await _bookingRepo.GetSettledWithPendingPlatformFeeAsync(batchSize, ct);
        var collected = 0;
        foreach (var booking in candidates)
        {
            var settledAt = booking.EscrowSettledAt ?? DateTime.UtcNow;
            if (await TrySettlePlatformFeeAsync(booking, settledAt, ct))
                collected++;
        }
        return collected;
    }

    public async Task AutoPayoutToOwnerAsync(Booking booking, decimal ownerAmount, CancellationToken ct = default)
    {
        // Called inside escrow settlement's database transaction. Queue a durable withdrawal,
        // but do not make any bank call until that transaction has committed.
        if (_withdrawalRepo is null || ownerAmount <= 0m
            || ownerAmount != decimal.Truncate(ownerAmount) || ownerAmount > int.MaxValue) return;
        var key = $"auto_payout_booking_{booking.Id}";
        if (await _walletRepo.TransactionExistsAsync(key, ct)) return;
        var active = await _withdrawalRepo.FindAsync(w => w.UserId == booking.OwnerId
            && (w.Status == "Pending" || w.Status == "Approved" || w.Status == "NeedsManualReview"), ct);
        if (active.Count > 0) return; // Keep earnings available in the owner's wallet.
        var bank = await _userRepo.GetOwnerProfileByUserIdAsync(booking.OwnerId, ct);
        if (bank is null || string.IsNullOrWhiteSpace(bank.BankAccountNumber) || string.IsNullOrWhiteSpace(bank.BankName)) return;
        var wallet = (await _walletRepo.FindAsync(w => w.UserId == booking.OwnerId, ct)).Single();
        if (wallet.Balance < ownerAmount)
            throw new ValidationException(["Số dư ví không đủ để giữ tiền chi trả booking."]);
        var tx = new WalletTransaction
        {
            WalletId = wallet.Id, Type = WalletTransactionType.AutoPayout,
            Amount = -ownerAmount, BalanceAfter = wallet.Balance - ownerAmount,
            ReferenceId = booking.Id, IdempotencyKey = key,
            Status = "Pending", Note = $"Booking {booking.BookingCode}: reserved for bank transfer"
        };
        wallet.Balance -= ownerAmount;
        wallet.TotalSpent += ownerAmount;
        wallet.UpdatedAt = DateTime.UtcNow;
        _walletRepo.Update(wallet);
        await _walletRepo.AddTransactionAsync(tx, ct);
        await _bookingRepo.SaveChangesAsync(ct);
        await _withdrawalRepo.AddAsync(new WithdrawalRequest
        {
            UserId = booking.OwnerId, WalletTransactionId = tx.Id, Amount = ownerAmount,
            BankAccountNumber = bank.BankAccountNumber, BankName = bank.BankName,
            BankAccountHolderName = bank.BankAccountHolderName ?? "",
            BankBin = BankBinResolver.Resolve(bank.BankBin, bank.BankName), Status = "Pending",
            ProcessNote = $"Automatic payout for booking {booking.BookingCode}"
        }, ct);
    }

    public async Task<decimal> GetUserWalletBalanceAsync(long userId, CancellationToken ct = default)
    {
        var wallet = (await _walletRepo.FindAsync(w => w.UserId == userId, ct)).FirstOrDefault();
        return wallet?.Balance ?? 0m;
    }

    /// <summary>
    /// Chuyển tiền giữa hai thành viên qua ví nội bộ (không chạm escrow). Dùng cho phạt trả xe trễ
    /// (customer → owner) và quyết toán bồi thường tranh chấp (bên thua → bên thắng).
    /// Idempotent theo idempotencyKey. Trả về số tiền thực chuyển; nếu người trả không đủ ví
    /// (hoặc đã chuyển rồi) trả 0 để caller fallback sang thanh toán ngoài/nợ.
    /// Lưu ý: IdempotencyKey được index UNIQUE bởi từng dòng nên debit/credit dùng key riêng.
    /// </summary>
    public async Task<decimal> TransferBetweenUsersAsync(
        Booking booking,
        decimal amount,
        long payerUserId,
        long payeeUserId,
        string transactionType,
        string idempotencyKey,
        string note,
        DateTime occurredAt,
        CancellationToken ct = default)
    {
        var transferAmount = Math.Max(amount, 0m);
        if (transferAmount <= 0m || payerUserId == payeeUserId)
        {
            return 0m;
        }

        var debitKey = $"{idempotencyKey}_debit";
        var creditKey = $"{idempotencyKey}_credit";
        if (await _walletRepo.TransactionExistsAsync(debitKey, ct)
            || await _walletRepo.TransactionExistsAsync(creditKey, ct))
        {
            return 0m;
        }

        var payerWallet = (await _walletRepo.FindAsync(w => w.UserId == payerUserId, ct)).FirstOrDefault();
        if (payerWallet is null || payerWallet.Balance < transferAmount)
        {
            return 0m;
        }

        var payeeWallet = (await _walletRepo.FindAsync(w => w.UserId == payeeUserId, ct)).FirstOrDefault();
        if (payeeWallet is null)
        {
            payeeWallet = new Wallet { UserId = payeeUserId };
            await _walletRepo.AddAsync(payeeWallet, ct);
            await _bookingRepo.SaveChangesAsync(ct);
        }

        payerWallet.Balance -= transferAmount;
        payerWallet.TotalSpent += transferAmount;
        payerWallet.UpdatedAt = occurredAt;
        _walletRepo.Update(payerWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = payerWallet.Id,
            Type = transactionType,
            Amount = -transferAmount,
            BalanceAfter = payerWallet.Balance,
            ReferenceId = booking.Id,
            IdempotencyKey = debitKey,
            Note = $"{note} (trừ của {payerUserId})",
            Status = "Completed",
            CreatedAt = occurredAt,
        }, ct);

        payeeWallet.Balance += transferAmount;
        payeeWallet.TotalEarned += transferAmount;
        payeeWallet.UpdatedAt = occurredAt;
        _walletRepo.Update(payeeWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = payeeWallet.Id,
            Type = transactionType,
            Amount = transferAmount,
            BalanceAfter = payeeWallet.Balance,
            ReferenceId = booking.Id,
            IdempotencyKey = creditKey,
            Note = $"{note} (nhận của {payeeUserId})",
            Status = "Completed",
            CreatedAt = occurredAt,
        }, ct);

        await _auditLog.LogAsync(null, "System", "Wallet.TransferBetweenUsers", "Wallet", payeeWallet.Id,
            null, System.Text.Json.JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                payerUserId,
                payeeUserId,
                amount = transferAmount,
                transactionType,
                idempotencyKey,
            }), ct: ct);

        return transferAmount;
    }

    /// <summary>
    /// Thu hồi các khoản phạt trễ còn Unpaid khi khách đã nạp thêm ví trong 48h chờ giải ngân.
    /// Không chặn giải ngân escrow: thiếu vẫn giữ Unpaid để thu ngoài. Idempotent theo surcharge Id.
    /// Trả về tổng số tiền thu thêm được.
    /// </summary>
    public async Task<decimal> TryCollectUnpaidSurchargesAsync(Booking booking, DateTime now, CancellationToken ct = default)
    {
        decimal collected = 0m;
        await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
        {
            if (booking.Status is not ("Returned" or "Completed")
                || await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, innerCt))
                return;
            collected = await CollectAcceptedSurchargesAsync(booking, now, innerCt);
        }, ct);
        return collected;
    }

    private async Task<decimal> CollectAcceptedSurchargesAsync(Booking booking, DateTime now, CancellationToken ct)
    {
        var unpaid = (await _bookingRepo.GetSurchargesAsync(booking.Id, ct))
            .Where(s => CheckoutReportService.IsCheckoutFee(s.FeeType) && s.Status == "Unpaid" && s.Amount > 0m)
            .OrderBy(s => s.Id)
            .ToList();
        if (unpaid.Count == 0)
            return 0m;

        var collected = 0m;
        foreach (var surcharge in unpaid)
        {
            var key = $"booking_late_return_fee_{booking.Id}_surcharge_{surcharge.Id}";
            if (await _walletRepo.TransactionExistsAsync($"{key}_debit", ct)
                || await _walletRepo.TransactionExistsAsync($"{key}_credit", ct))
                continue;

            var payerId = booking.CustomerId;
            var payeeId = booking.OwnerId;
            // Compensation and other fee directions belong to their own settlement workflow.
            var transferred = await TransferBetweenUsersAsync(
                booking, surcharge.Amount, payerId, payeeId,
                WalletTransactionType.Penalty, key,
                $"Thu phụ phí {surcharge.Name} {booking.BookingCode} (surcharge #{surcharge.Id})",
                now, ct);
            if (transferred >= surcharge.Amount && transferred > 0m)
            {
                surcharge.Status = "Charged";
                surcharge.UpdatedAt = now;
                surcharge.EvidenceNote = $"{surcharge.EvidenceNote} | Đã thu hồi {transferred:N0}đ lúc {now:HH:mm dd/MM/yyyy}.";
                collected += transferred;
            }
        }

        if (collected > 0m)
        {
            // Serialize money collection with new disputes using the booking revision.
            booking.UpdatedAt = now;
            _bookingRepo.Update(booking);
            await _bookingRepo.SaveChangesAsync(ct);
        }

        return collected;
    }
}
