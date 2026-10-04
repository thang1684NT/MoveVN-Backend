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
    private readonly ILogger<BookingWalletService> _logger;
    private readonly IAuditLogService _auditLog;

    public BookingWalletService(
        IWalletRepository walletRepo,
        IPaymentRepository paymentRepo,
        IDisputeRepository disputeRepository,
        IUserRepository userRepo,
        IPayOsService payOsService,
        IBookingRepository bookingRepo,
        ILogger<BookingWalletService> logger,
        IAuditLogService auditLog)
    {
        _walletRepo = walletRepo;
        _paymentRepo = paymentRepo;
        _disputeRepository = disputeRepository;
        _userRepo = userRepo;
        _payOsService = payOsService;
        _bookingRepo = bookingRepo;
        _logger = logger;
        _auditLog = auditLog;
    }

    public async Task<decimal> GetPaidDepositAmountAsync(long bookingId, CancellationToken ct = default)
    {
        var payments = await _paymentRepo.FindAsync(
            payment => payment.BookingId == bookingId
                && (payment.Type == "BookingDeposit" || payment.Type == "BookingDepositTopUp")
                && payment.Status == PaymentStatus.Paid,
            ct);

        return payments.Sum(payment => payment.Amount);
    }

    public BookingCancellationQuote BuildCancellationQuote(Booking booking, decimal paidDeposit, DateTime now)
    {
        var cancellableStatuses = new[] { "Pending", "Approved", "DepositPaid" };
        var canCancel = cancellableStatuses.Contains(booking.Status) && now < booking.StartDate;
        var calculation = BookingCancellationPolicy.Calculate(paidDeposit, booking.StartDate, now);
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
            RefundAmount = calculation.RefundAmount,
            ForfeitedAmount = calculation.ForfeitedAmount,
            HoursBeforePickup = Math.Max((booking.StartDate - now).TotalHours, 0),
            PolicyMessage = message,
        };
    }

    public BookingCancellationQuote BuildContractOverdueQuote(Booking booking, decimal paidDeposit, DateTime now)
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
            PolicyMessage = "Booking bị hủy do quá hạn ký hợp đồng: hoàn 100% tiền cọc cho khách hàng."
        };
    }

    public async Task ReleaseCompletedEscrowAsync(
        Booking booking,
        decimal completedDisputePayouts,
        decimal completedDepositRefunds,
        DateTime settledAt,
        CancellationToken ct = default,
        decimal lateReturnFee = 0m)
    {
        if (booking.Status != "Completed"
            || booking.EscrowStatus == "Released"
            || await _walletRepo.TransactionExistsAsync($"booking_escrow_owner_release_{booking.Id}", ct))
            return;

        var escrowAmount = booking.EscrowAmount > 0m ? booking.EscrowAmount : booking.DepositAmount;
        var settlement = EscrowSettlementCalculator.ForCompletion(escrowAmount, booking.PlatformFee);
        await CreditPlatformFeeToAdminAsync(booking, settledAt, ct, settlement.PlatformFee);

        var ownerAmount = Math.Max(settlement.OwnerAmount - completedDisputePayouts - completedDepositRefunds - lateReturnFee, 0m);
        if (ownerAmount > 0m)
        {
            var ownerWallet = (await _walletRepo.FindAsync(wallet => wallet.UserId == booking.OwnerId, ct)).FirstOrDefault();
            if (ownerWallet is null)
            {
                ownerWallet = new Wallet { UserId = booking.OwnerId };
                await _walletRepo.AddAsync(ownerWallet, ct);
                await _bookingRepo.SaveChangesAsync(ct);
            }

            ownerWallet.Balance += ownerAmount;
            ownerWallet.TotalEarned += ownerAmount;
            ownerWallet.UpdatedAt = settledAt;
            _walletRepo.Update(ownerWallet);
            await _walletRepo.AddTransactionAsync(new WalletTransaction
            {
                WalletId = ownerWallet.Id,
                Type = WalletTransactionType.BookingEarning,
                Amount = ownerAmount,
                BalanceAfter = ownerWallet.Balance,
                ReferenceId = booking.Id,
                IdempotencyKey = $"booking_escrow_owner_release_{booking.Id}",
                Note = $"Thu nhập từ booking {booking.BookingCode}: +{ownerAmount:N0}đ (Phí nền tảng: {settlement.PlatformFee:N0}đ){(lateReturnFee > 0m ? $"; Trừ phí trễ trả xe: -{lateReturnFee:N0}đ" : string.Empty)}",
                Status = "Completed",
                CreatedAt = settledAt,
            }, ct);

            await AutoPayoutToOwnerAsync(booking, ownerAmount, ct);
        }

        if (lateReturnFee > 0m
            && !await _walletRepo.TransactionExistsAsync($"booking_late_return_penalty_{booking.Id}", ct))
        {
            await RecordLateReturnPenaltyAsync(booking, lateReturnFee, settledAt, ct);
        }

        booking.EscrowAmount = escrowAmount;
        booking.EscrowStatus = "Released";
        booking.EscrowSettledAt = settledAt;
        _bookingRepo.Update(booking);

        await _auditLog.LogAsync(null, "System", "Booking.EscrowRelease", "Booking", booking.Id,
            "Held", System.Text.Json.JsonSerializer.Serialize(new
            {
                escrowAmount,
                platformFee = settlement.PlatformFee,
                ownerAmount,
                lateReturnFee,
                completedDisputePayouts,
                completedDepositRefunds,
                settledAt,
            }), ct: ct);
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

        var settlement = EscrowSettlementCalculator.ForCancellation(quote.PaidDepositAmount, quote.RefundPercent);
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

        if (settlement.PlatformFee > 0m
            && !await _walletRepo.TransactionExistsAsync($"booking_cancel_platform_fee_{booking.Id}", ct))
        {
            var adminId = (await _disputeRepository.GetAdminUserIdsAsync(ct)).OrderBy(id => id).FirstOrDefault();
            if (adminId > 0)
            {
                var adminWallet = (await _walletRepo.FindAsync(w => w.UserId == adminId, ct)).FirstOrDefault();
                if (adminWallet is null)
                {
                    adminWallet = new Wallet { UserId = adminId };
                    await _walletRepo.AddAsync(adminWallet, ct);
                    await _bookingRepo.SaveChangesAsync(ct);
                }

                adminWallet.Balance += settlement.PlatformFee;
                adminWallet.TotalEarned += settlement.PlatformFee;
                adminWallet.UpdatedAt = cancelledAt;
                _walletRepo.Update(adminWallet);
                await _walletRepo.AddTransactionAsync(new WalletTransaction
                {
                    WalletId = adminWallet.Id,
                    Type = WalletTransactionType.PlatformFeeRevenue,
                    Amount = settlement.PlatformFee,
                    BalanceAfter = adminWallet.Balance,
                    ReferenceId = booking.Id,
                    IdempotencyKey = $"booking_cancel_platform_fee_{booking.Id}",
                    Note = $"Phí nền tảng giữ lại khi khách hủy booking {booking.BookingCode}",
                    Status = "Completed",
                    CreatedAt = cancelledAt,
                }, ct);
            }
        }

        var paidPayments = await _paymentRepo.FindAsync(
            p => p.BookingId == booking.Id
                && p.Type == "BookingDeposit"
                && p.Status == PaymentStatus.Paid,
            ct);
        // Phân bổ khoản hoàn theo thứ tự payment. Không gán toàn bộ số tiền hoàn cho từng
        // payment vì webhook/retry có thể để lại nhiều payment Paid cho cùng booking.
        var refundRemaining = settlement.RefundAmount;
        foreach (var payment in paidPayments.OrderBy(p => p.PaidAt ?? p.CreatedAt).ThenBy(p => p.Id))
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
            payment.Note = $"Khách hủy booking: hoàn {quote.RefundPercent}% tiền cọc.";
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

        var adminId = (await _disputeRepository.GetAdminUserIdsAsync(ct)).OrderBy(id => id).FirstOrDefault();
        if (adminId <= 0)
        {
            throw new ValidationException(["Khong the quyet toan phi nen tang vi chua co tai khoan Admin."]);
        }

        var adminWallet = (await _walletRepo.FindAsync(w => w.UserId == adminId, ct)).FirstOrDefault();
        if (adminWallet is null)
        {
            adminWallet = new Wallet { UserId = adminId };
            await _walletRepo.AddAsync(adminWallet, ct);
            await _bookingRepo.SaveChangesAsync(ct);
        }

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

    private async Task RecordLateReturnPenaltyAsync(Booking booking, decimal lateReturnFee, DateTime settledAt, CancellationToken ct)
    {
        // Phí này được giữ lại từ escrow, không phải bị trừ từ số dư ví khách. Vì vậy không
        // tạo WalletTransaction trên ví khách (Amount dương nhưng BalanceAfter không đổi sẽ
        // làm sai sổ cái); dấu vết quyết toán nằm tại booking/escrow và giao dịch doanh thu bên dưới.
        var penaltyRevenueKey = $"booking_late_return_revenue_{booking.Id}";
        if (!await _walletRepo.TransactionExistsAsync(penaltyRevenueKey, ct))
        {
            var adminId = (await _disputeRepository.GetAdminUserIdsAsync(ct)).OrderBy(id => id).FirstOrDefault();
            if (adminId > 0)
            {
                var adminWallet = (await _walletRepo.FindAsync(w => w.UserId == adminId, ct)).FirstOrDefault();
                if (adminWallet is null)
                {
                    adminWallet = new Wallet { UserId = adminId };
                    await _walletRepo.AddAsync(adminWallet, ct);
                    await _bookingRepo.SaveChangesAsync(ct);
                }

                adminWallet.Balance += lateReturnFee;
                adminWallet.TotalEarned += lateReturnFee;
                adminWallet.UpdatedAt = settledAt;
                _walletRepo.Update(adminWallet);
                await _walletRepo.AddTransactionAsync(new WalletTransaction
                {
                    WalletId = adminWallet.Id,
                    Type = WalletTransactionType.PlatformFeeRevenue,
                    Amount = lateReturnFee,
                    BalanceAfter = adminWallet.Balance,
                    ReferenceId = booking.Id,
                    IdempotencyKey = penaltyRevenueKey,
                    Note = $"Doanh thu phạt trả xe trễ booking {booking.BookingCode}: {lateReturnFee:N0}đ",
                    Status = "Completed",
                    CreatedAt = settledAt,
                }, ct);

                await _auditLog.LogAsync(null, "System", "Wallet.LateReturnPenalty", "Wallet", adminWallet.Id,
                    null, System.Text.Json.JsonSerializer.Serialize(new
                    {
                        bookingId = booking.Id,
                        bookingCode = booking.BookingCode,
                        lateReturnFee,
                        settledAt,
                    }), ct: ct);
            }
        }
    }

    public async Task AutoPayoutToOwnerAsync(Booking booking, decimal ownerAmount, CancellationToken ct = default)
    {
        // ReferenceId ổn định theo booking để PayOS dedupe khi retry: lần chạy lại
        // sau sự cố (payout đã tạo nhưng chưa lưu DB) sẽ không tạo payout thứ 2.
        var idempotencyKey = $"auto_payout_booking_{booking.Id}";
        if (await _walletRepo.TransactionExistsAsync(idempotencyKey, ct))
            return;

        var ownerProfile = await _userRepo.GetOwnerProfileByUserIdAsync(booking.OwnerId, ct);
        if (ownerProfile is null || string.IsNullOrEmpty(ownerProfile.BankAccountNumber) || string.IsNullOrEmpty(ownerProfile.BankName))
        {
            _logger.LogInformation("Auto-payout skipped for booking #{Id}: owner has no bank details", booking.Id);
            return;
        }

        PayoutResult? payoutResult;
        try
        {
            payoutResult = await _payOsService.CreatePayoutAsync(new CreatePayoutInput
            {
                ReferenceId = idempotencyKey,
                Amount = (int)ownerAmount,
                Description = $"PAYOUT BK#{booking.Id}",
                ToBin = BankBinResolver.Resolve(ownerProfile.BankBin, ownerProfile.BankName),
                ToAccountNumber = ownerProfile.BankAccountNumber
            });
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auto-payout PayOS call failed for booking #{BookingId}, will retry on next settlement run", booking.Id);
            return;
        }

        _logger.LogInformation("Auto-payout #{PayoutId} created for booking #{BookingId}, amount={Amount}",
            payoutResult.PayoutId, booking.Id, ownerAmount);

        try
        {
            // Re-check guard: nếu tx đã tồn tại (race hiếm giữa payout và lưu DB),
            // không trừ ví lần nữa — log Critical để đối chiếu thủ công.
            if (await _walletRepo.TransactionExistsAsync(idempotencyKey, ct))
            {
                _logger.LogCritical(
                    "Auto-payout #{PayoutId} created for booking #{BookingId} but wallet tx already exists. DO NOT retry payout; reconcile PayOS & DB manually.",
                    payoutResult.PayoutId, booking.Id);
                return;
            }

            var ownerWallet = (await _walletRepo.FindAsync(w => w.UserId == booking.OwnerId, ct)).FirstOrDefault();
            if (ownerWallet is not null)
            {
                ownerWallet.Balance -= ownerAmount;
                ownerWallet.TotalSpent += ownerAmount;
                ownerWallet.UpdatedAt = DateTime.UtcNow;
                _walletRepo.Update(ownerWallet);

                await _walletRepo.AddTransactionAsync(new WalletTransaction
                {
                    WalletId = ownerWallet.Id,
                    Type = "Withdrawal",
                    Amount = -ownerAmount,
                    BalanceAfter = ownerWallet.Balance,
                    ReferenceId = booking.Id,
                    IdempotencyKey = idempotencyKey,
                    Note = $"Tự động chuyển tiền booking {booking.BookingCode} về tài khoản ngân hàng (PayOS payout {payoutResult.PayoutId})",
                    Status = "Completed",
                    CreatedAt = DateTime.UtcNow,
                }, ct);

                await _auditLog.LogAsync(booking.OwnerId, "Owner", "Wallet.AutoPayout", "Wallet", ownerWallet.Id,
                    null, System.Text.Json.JsonSerializer.Serialize(new
                    {
                        bookingId = booking.Id,
                        bookingCode = booking.BookingCode,
                        amount = ownerAmount,
                        payoutId = payoutResult.PayoutId,
                    }), ct: ct);
            }
        }
        catch (Exception ex)
        {
            // Payout đã rời PayOS nhưng chưa ghi DB: lần chạy sau dùng cùng ReferenceId
            // nên PayOS dedupe, không tạo payout thứ 2. Log Critical để theo dõi.
            _logger.LogCritical(ex, "Auto-payout #{PayoutId} created for booking #{BookingId} but wallet update failed. Retry uses the same ReferenceId so PayOS dedupes; reconcile if this repeats.", payoutResult.PayoutId, booking.Id);
            throw;
        }
    }

    public async Task<decimal> RefundDepositToCustomerAsync(
        Booking booking,
        decimal completedDisputePayouts,
        decimal completedDepositRefunds,
        DateTime completedAt,
        CancellationToken ct = default)
    {
        var idempotencyKey = $"booking_deposit_refund_{booking.Id}";
        if (await _walletRepo.TransactionExistsAsync(idempotencyKey, ct))
        {
            return 0m;
        }

        var escrowAmount = booking.EscrowAmount > 0m ? booking.EscrowAmount : booking.DepositAmount;
        var refundAmount = DisputeDepositCalculator.GetAvailableAmount(
            escrowAmount,
            booking.PlatformFee,
            completedDisputePayouts,
            completedDepositRefunds);
        if (refundAmount <= 0m)
        {
            return 0m;
        }

        var customerWallet = (await _walletRepo.FindAsync(w => w.UserId == booking.CustomerId, ct)).FirstOrDefault();
        if (customerWallet is null)
        {
            customerWallet = new Wallet { UserId = booking.CustomerId };
            await _walletRepo.AddAsync(customerWallet, ct);
            await _bookingRepo.SaveChangesAsync(ct);
        }

        customerWallet.Balance += refundAmount;
        customerWallet.TotalSpent = Math.Max(customerWallet.TotalSpent - refundAmount, 0m);
        customerWallet.UpdatedAt = completedAt;
        _walletRepo.Update(customerWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = customerWallet.Id,
            Type = WalletTransactionType.Refund,
            Amount = refundAmount,
            BalanceAfter = customerWallet.Balance,
            ReferenceId = booking.Id,
            IdempotencyKey = idempotencyKey,
            Note = $"Hoàn tiền đặt cọc booking {booking.BookingCode}",
            Status = "Completed"
        }, ct);

        await _auditLog.LogAsync(booking.CustomerId, "Customer", "Wallet.RefundDeposit", "Wallet", customerWallet.Id,
            null, System.Text.Json.JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                refundAmount,
            }), ct: ct);

        return refundAmount;
    }

    public async Task<decimal> CreditDisputePayoutAsync(Booking booking, Dispute dispute, DateTime completedAt, CancellationToken ct = default)
    {
        if (dispute.PlatformSettledAmount <= 0m)
        {
            return 0m;
        }

        var idempotencyKey = $"dispute_compensation_{dispute.Id}";
        if (await _walletRepo.TransactionExistsAsync(idempotencyKey, ct))
        {
            return 0m;
        }

        var winnerUserId = dispute.CompensationDirection == "OwnerRefundsCustomer"
            ? booking.CustomerId
            : booking.OwnerId;
        var winnerWallet = (await _walletRepo.FindAsync(w => w.UserId == winnerUserId, ct)).FirstOrDefault();
        if (winnerWallet is null)
        {
            winnerWallet = new Wallet { UserId = winnerUserId };
            await _walletRepo.AddAsync(winnerWallet, ct);
            await _bookingRepo.SaveChangesAsync(ct);
        }

        winnerWallet.Balance += dispute.PlatformSettledAmount;
        winnerWallet.TotalEarned += dispute.PlatformSettledAmount;
        winnerWallet.UpdatedAt = completedAt;
        _walletRepo.Update(winnerWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = winnerWallet.Id,
            Type = WalletTransactionType.DisputeCompensation,
            Amount = dispute.PlatformSettledAmount,
            BalanceAfter = winnerWallet.Balance,
            ReferenceId = dispute.Id,
            IdempotencyKey = idempotencyKey,
            Note = $"Bồi thường dispute #{dispute.Id} từ tiền cọc booking {booking.BookingCode}",
            Status = "Completed",
            CreatedAt = completedAt,
        }, ct);

        await _auditLog.LogAsync(null, "System", "Wallet.DisputePayout", "Wallet", winnerWallet.Id,
            null, System.Text.Json.JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                disputeId = dispute.Id,
                direction = dispute.CompensationDirection,
                amount = dispute.PlatformSettledAmount,
                completedAt,
            }), ct: ct);

        return dispute.PlatformSettledAmount;
    }
}
