using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.DTOs;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using System.Text.Json;

namespace MoveVN.Application.Modules.Payments.Services;

public class PaymentService : IPaymentService
{
    public const string BookingDepositTopUpType = "BookingDepositTopUp";
    public const string BookingBalanceType = "BookingBalance";

    private readonly IPaymentRepository _paymentRepo;
    private readonly IWalletRepository _walletRepo;
    private readonly IBookingRepository _bookingRepo;
    private readonly IPayOsService _payOsService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<PaymentService> _logger;
    private readonly IRedisLockService _lockService;
    private readonly INotificationService _notificationService;
    private readonly IDisputeRepository _disputeRepository;
    private readonly MoveVN.Application.Modules.Promotions.Services.ISponsorReversalService? _sponsorReversalService;

    public PaymentService(
        IPaymentRepository paymentRepo,
        IWalletRepository walletRepo,
        IBookingRepository bookingRepo,
        IPayOsService payOsService,
        IUnitOfWork unitOfWork,
        ILogger<PaymentService> logger,
        IRedisLockService lockService,
        INotificationService notificationService,
        IDisputeRepository disputeRepository,
        MoveVN.Application.Modules.Promotions.Services.ISponsorReversalService? sponsorReversalService = null)
    {
        _paymentRepo = paymentRepo;
        _walletRepo = walletRepo;
        _bookingRepo = bookingRepo;
        _payOsService = payOsService;
        _unitOfWork = unitOfWork;
        _logger = logger;
        _lockService = lockService;
        _notificationService = notificationService;
        _disputeRepository = disputeRepository;
        _sponsorReversalService = sponsorReversalService;
    }

    public Task<CreatePaymentLinkResponse> CreatePaymentLinkAsync(long bookingId, long customerId, string? returnUrl = null, CancellationToken cancellationToken = default) =>
        CreatePaymentLinkCoreAsync(bookingId, customerId, returnUrl, null, cancellationToken);

    public Task<CreatePaymentLinkResponse> CreatePaymentLinkForOperationAsync(long bookingId, long userId,
        Guid operationId, string? returnUrl = null, CancellationToken cancellationToken = default) =>
        CreatePaymentLinkCoreAsync(bookingId, userId, returnUrl, operationId, cancellationToken);

    private async Task<CreatePaymentLinkResponse> CreatePaymentLinkCoreAsync(long bookingId, long customerId,
        string? returnUrl, Guid? operationId, CancellationToken cancellationToken)
    {
        var booking = await _bookingRepo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền thanh toán booking này." });

        if (booking.Status != "Approved")
            throw new ValidationException(new[] { "Booking chưa được duyệt, không thể thanh toán cọc." });

        var now = DateTime.UtcNow;
        if ((booking.PaymentDueAt ?? booking.StartDate) <= now)
            throw new ValidationException(new[] { "Đã hết hạn thanh toán tiền cọc." });
        if (await _bookingRepo.HasCommittedOverlapAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, cancellationToken))
            throw new ValidationException(["Lịch xe không còn khả dụng, cần cách booking khác ít nhất 60 phút để kiểm tra và vệ sinh."]);

        var operationKey = operationId.HasValue ? "assistant:" + operationId.Value.ToString("N") : null;
        if (operationKey != null)
        {
            var existingOperation = (await _paymentRepo.FindAsync(p => p.IdempotencyKey == operationKey, cancellationToken)).SingleOrDefault();
            if (existingOperation != null)
            {
                if (existingOperation.BookingId != bookingId || existingOperation.PayerId != customerId
                    || existingOperation.Amount != (booking.DepositAmount > 0 ? booking.DepositAmount : booking.TotalAmount))
                    throw new ValidationException(["ASSISTANT_IDEMPOTENCY_CONFLICT"]);
                // The provider call may have succeeded before its response was lost. Preserve the durable order code;
                // never cancel it or generate another payment merely to repair an HTTP response.
                return new CreatePaymentLinkResponse("", "", existingOperation.OrderCode ?? 0,
                    existingOperation.GatewayTransactionId ?? "") { Status = "PendingReconciliation" };
            }
        }
            
        // Check if there is already a Pending payment
        var existingPayments = await _paymentRepo.FindAsync(p => p.BookingId == bookingId && p.Status == PaymentStatus.Pending, cancellationToken);
        var existingPayment = existingPayments.FirstOrDefault();
        
        long orderCode;
        if (existingPayment != null && existingPayment.OrderCode.HasValue)
        {
            orderCode = existingPayment.OrderCode.Value;
            // If the link was already PAID but not yet confirmed locally (webhook lag),
            // reconcile immediately and reuse it instead of letting the customer pay twice.
            try
            {
                var payOsInfo = await _payOsService.GetPaymentLinkInfoAsync(orderCode);
                if (string.Equals(payOsInfo.Status, "PAID", StringComparison.OrdinalIgnoreCase))
                {
                    await HandlePaymentConfirmedAsync(new WebhookPaymentData(
                        orderCode,
                        payOsInfo.AmountPaid,
                        "",
                        existingPayment.GatewayTransactionId ?? ""
                    ), cancellationToken);
                    return new CreatePaymentLinkResponse(
                        CheckoutUrl: string.Empty,
                        QrCode: string.Empty,
                        OrderCode: orderCode,
                        PaymentLinkId: existingPayment.GatewayTransactionId ?? string.Empty
                    );
                }

                if (string.Equals(payOsInfo.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
                {
                    // It's still valid, we cancel the old one and generate a fresh link.
                    await _payOsService.CancelPaymentLinkAsync(orderCode, "User requested new link");
                    existingPayment.Status = PaymentStatus.Cancelled;
                    _paymentRepo.Update(existingPayment);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to get or cancel existing payment link");
            }
        }

        // Generate unique OrderCode (PayOS yêu cầu Int64 ≤ 2^53-1 = 9007199254740991).
        // KHÔNG nhồi bookingId vào mã nữa (mã cũ {bookingId}{timestamp}{rand} tràn giới hạn
        // khi bookingId lên 2-3 chữ số); booking đã lưu trên dòng Payment nên tra cứu đủ dùng.
        orderCode = await GenerateUniqueOrderCodeAsync(cancellationToken);

        var amount = booking.DepositAmount; // Usually customer pays deposit first

        if (amount <= 0)
        {
            amount = booking.TotalAmount; // If no deposit, pay full amount? Assuming deposit for now.
        }

        var payment = new Payment
        {
            BookingId = booking.Id,
            PayerId = customerId,
            Type = "BookingDeposit",
            Amount = amount,
            Gateway = "PayOS",
            Status = PaymentStatus.Pending,
            OrderCode = orderCode,
            IdempotencyKey = operationKey ?? Guid.NewGuid().ToString()
        };

        await _paymentRepo.AddAsync(payment, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        // Ensure return and cancel URLs point to the booking page instead of the wallet page
        if (string.IsNullOrWhiteSpace(returnUrl) || returnUrl.Contains("/account/wallet"))
        {
            if (!string.IsNullOrWhiteSpace(returnUrl))
            {
                returnUrl = returnUrl.Replace("/account/wallet", $"/booking/{bookingId}");
            }
            else
            {
                returnUrl = $"http://localhost:5173/booking/{bookingId}";
            }
        }

        var result = await _payOsService.CreatePaymentLinkAsync(new CreatePaymentLinkInput
        {
            OrderCode = orderCode,
            Amount = (int)amount,
            Description = $"Coc don xe {booking.BookingCode}",
            Items = new List<PaymentItemInput>
            {
                new PaymentItemInput("Tiền cọc thuê xe", 1, (int)amount)
            },
            ExpireAfterMinutes = 30,
            ReturnUrl = returnUrl,
            CancelUrl = returnUrl
        });

        payment.GatewayTransactionId = result.PaymentLinkId;
        _paymentRepo.Update(payment);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CreatePaymentLinkResponse(
            CheckoutUrl: result.CheckoutUrl,
            QrCode: result.QrCode,
            OrderCode: result.OrderCode,
            PaymentLinkId: result.PaymentLinkId
        );
    }

    public async Task<CreatePaymentLinkResponse> CreateBookingTopUpLinkAsync(long bookingId, long customerId, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var pendingPayments = (await _paymentRepo.FindAsync(
            p => p.BookingId == bookingId
                 && p.Type == BookingDepositTopUpType
                 && p.Status == PaymentStatus.Pending,
            cancellationToken))
            .OrderByDescending(p => p.CreatedAt)
            .ToList();

        var pendingPayment = pendingPayments.FirstOrDefault();
        if (pendingPayment is null)
            throw new ValidationException(new[] { "Booking không có khoản cọc bổ sung nào đang chờ thanh toán." });

        if (pendingPayment.PayerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền thanh toán cọc bổ sung cho booking này." });

        var booking = await _bookingRepo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        var now = DateTime.UtcNow;
        if (pendingPayment.ContractVersion is null || booking.EscrowStatus != "Held"
            || booking.EscrowSettledAt.HasValue || !booking.PaymentDueAt.HasValue
            || booking.Status is not ("DepositPaid" or "InProgress"))
            throw new ValidationException(["Khoản cọc gia hạn không còn hợp lệ hoặc cần đối soát phiên bản."]);
        if (booking.PaymentDueAt.HasValue && booking.PaymentDueAt <= now)
            throw new ValidationException(new[] { "Đã hết hạn thanh toán cọc bổ sung. Yêu cầu gia hạn đã bị hủy, vui lòng thực hiện lại." });
        if (await _bookingRepo.HasCommittedOverlapAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, cancellationToken))
            throw new ValidationException(["Không thể thanh toán gia hạn: lịch xe bị trùng hoặc không đủ khoảng đệm 60 phút."]);

        var amount = pendingPayment.Amount;
        long orderCode = 0;

        if (pendingPayment.OrderCode.HasValue)
        {
            orderCode = pendingPayment.OrderCode.Value;
            try
            {
                var payOsInfo = await _payOsService.GetPaymentLinkInfoAsync(orderCode);
                if (string.Equals(payOsInfo.Status, "PAID", StringComparison.OrdinalIgnoreCase))
                {
                    await HandlePaymentConfirmedAsync(new WebhookPaymentData(
                        orderCode,
                        payOsInfo.AmountPaid,
                        "",
                        pendingPayment.GatewayTransactionId ?? ""
                    ), cancellationToken);
                    return new CreatePaymentLinkResponse(
                        CheckoutUrl: string.Empty,
                        QrCode: string.Empty,
                        OrderCode: orderCode,
                        PaymentLinkId: pendingPayment.GatewayTransactionId ?? string.Empty
                    );
                }

                if (string.Equals(payOsInfo.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
                {
                    await _payOsService.CancelPaymentLinkAsync(orderCode, "User requested new link");
                    pendingPayment.Status = PaymentStatus.Cancelled;
                    _paymentRepo.Update(pendingPayment);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);
                    orderCode = 0;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to get or cancel existing top-up payment link");
            }
        }

        var payment = pendingPayment.Status == PaymentStatus.Pending
            ? pendingPayment
            : new Payment
            {
                BookingId = booking.Id,
                PayerId = customerId,
                Type = BookingDepositTopUpType,
                ContractVersion = pendingPayment.ContractVersion,
                Amount = amount,
                Gateway = "PayOS",
                Status = PaymentStatus.Pending,
                IdempotencyKey = $"payos_topup_ext_{booking.Id}_{Guid.NewGuid():N}",
                Note = $"Chờ thanh toán cọc bổ sung khi gia hạn hợp đồng booking {booking.BookingCode}"
            };

        if (orderCode <= 0)
        {
            orderCode = await GenerateUniqueOrderCodeAsync(cancellationToken);
            payment.OrderCode = orderCode;
        }

        if (payment.Id == 0)
        {
            await _paymentRepo.AddAsync(payment, cancellationToken);
        }
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(returnUrl) || returnUrl.Contains("/account/wallet"))
        {
            returnUrl = string.IsNullOrWhiteSpace(returnUrl)
                ? $"http://localhost:5173/booking/{bookingId}"
                : returnUrl.Replace("/account/wallet", $"/booking/{bookingId}");
        }

        var result = await _payOsService.CreatePaymentLinkAsync(new CreatePaymentLinkInput
        {
            OrderCode = orderCode,
            Amount = (int)amount,
            Description = $"Coc bo sung Gia han {booking.BookingCode}",
            Items = new List<PaymentItemInput>
            {
                new PaymentItemInput("Cọc bổ sung khi gia hạn hợp đồng", 1, (int)amount)
            },
            ExpireAfterMinutes = 30,
            ReturnUrl = returnUrl,
            CancelUrl = returnUrl
        });

        payment.GatewayTransactionId = result.PaymentLinkId;
        _paymentRepo.Update(payment);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CreatePaymentLinkResponse(
            CheckoutUrl: result.CheckoutUrl,
            QrCode: result.QrCode,
            OrderCode: result.OrderCode,
            PaymentLinkId: result.PaymentLinkId
        );
    }

    public async Task<BookingTopUpPendingResponse?> GetPendingTopUpAsync(long bookingId, long userId, CancellationToken cancellationToken = default)
    {
        var pendingPayments = (await _paymentRepo.FindAsync(
            p => p.BookingId == bookingId
                 && p.Type == BookingDepositTopUpType
                 && p.Status == PaymentStatus.Pending,
            cancellationToken))
            .OrderByDescending(p => p.CreatedAt)
            .ToList();

        var pending = pendingPayments.FirstOrDefault();
        var booking = await _bookingRepo.GetByIdAsync(bookingId, cancellationToken);
        if (booking is null)
            throw new NotFoundException("Booking không tồn tại.");

        if (pending is null)
            return null;

        if (booking.CustomerId != userId && booking.OwnerId != userId)
            throw new ValidationException(new[] { "Bạn không có quyền xem thông tin thanh toán của booking này." });

        return new BookingTopUpPendingResponse
        {
            BookingId = booking.Id,
            Amount = pending.Amount,
            DueAt = booking.PaymentDueAt,
            PayerId = pending.PayerId,
            BookingStatus = booking.Status,
        };
    }

    /// <summary>
    /// Booking states where the customer still owes the remainder but the escrow
    /// is open. Cancelled/Rejected bookings are excluded, and settlement closes
    /// collection once the money has been allocated to the owner.
    /// </summary>
    private static bool CanCollectOutstanding(Booking booking) =>
        booking.EscrowStatus == "Held"
        && !booking.EscrowSettledAt.HasValue
        && booking.Status is "DepositPaid" or "Confirmed" or "InProgress" or "Returning" or "Returned" or "Completed";

    private async Task<(decimal Collected, decimal Outstanding, List<Payment> Payments)> LoadBookingPaymentsAsync(
        Booking booking, CancellationToken cancellationToken)
    {
        var payments = (await _paymentRepo.FindAsync(
            p => p.BookingId == booking.Id, cancellationToken)).ToList();
        var collected = VerifiedBookingCollections.NetVerified(payments, booking.Id);
        var outstanding = RemainingBalanceCalculator.ComputeOutstanding(
            booking.TotalAmount, collected, 0m);
        return (collected, outstanding, payments);
    }

    public async Task<BookingPaymentSummaryResponse> GetBookingPaymentSummaryAsync(
        long bookingId, long userId, CancellationToken cancellationToken = default)
    {
        var booking = await _bookingRepo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.CustomerId != userId && booking.OwnerId != userId)
            throw new ValidationException(["Bạn không có quyền xem thông tin thanh toán của booking này."]);

        var (collected, outstanding, payments) = await LoadBookingPaymentsAsync(booking, cancellationToken);
        var pending = payments
            .Where(p => p.Type == BookingBalanceType && p.Status == PaymentStatus.Pending)
            .Sum(p => p.Amount);

        return new BookingPaymentSummaryResponse
        {
            BookingId = booking.Id,
            TotalAmount = booking.TotalAmount,
            DepositAmount = booking.DepositAmount,
            VerifiedCollected = collected,
            OutstandingAmount = outstanding,
            PendingPaymentAmount = pending,
            CanPayOutstanding = booking.CustomerId == userId
                && outstanding > 0m
                && CanCollectOutstanding(booking),
            BookingStatus = booking.Status,
            EscrowStatus = booking.EscrowStatus,
        };
    }

    public async Task<CreatePaymentLinkResponse> CreateRemainingPaymentLinkAsync(
        long bookingId, long customerId, string? returnUrl = null, CancellationToken cancellationToken = default)
    {
        var booking = await _bookingRepo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.CustomerId != customerId)
            throw new ValidationException(["Bạn không có quyền thanh toán booking này."]);

        // Serialize link creation with the wallet payment and the PayOS balance
        // webhook on one key, then reload. Without this, two channels can both read
        // the full outstanding, collect it twice and credit escrow twice.
        var balanceLock = await _lockService.AcquireLockAsync($"booking:balance:{bookingId}", TimeSpan.FromSeconds(30), cancellationToken);
        if (balanceLock is null)
            throw new ValidationException(["Khoản còn lại đang được thanh toán ở nơi khác, vui lòng thử lại."]);

        try
        {
            booking = await _bookingRepo.GetByIdAsync(bookingId, cancellationToken)
                ?? throw new NotFoundException("Booking không tồn tại.");
            if (!CanCollectOutstanding(booking))
                throw new ValidationException(["Booking không còn ở trạng thái có thể thu phần tiền còn lại."]);

            var (_, outstanding, payments) = await LoadBookingPaymentsAsync(booking, cancellationToken);
            if (outstanding <= 0m)
                throw new ValidationException(["Booking đã được thanh toán đủ, không còn khoản nào cần thu."]);

            // Reconcile an existing pending balance link before creating another one.
            // PayOS is the source of truth: a link that is already PAID must be
            // confirmed locally (otherwise the customer is asked to pay twice).
            var existing = payments
                .Where(p => p.Type == BookingBalanceType && p.Status == PaymentStatus.Pending)
                .OrderByDescending(p => p.CreatedAt)
                .FirstOrDefault();
            if (existing?.OrderCode is { } existingCode)
            {
                try
                {
                    var payOsInfo = await _payOsService.GetPaymentLinkInfoAsync(existingCode);
                    if (string.Equals(payOsInfo.Status, "PAID", StringComparison.OrdinalIgnoreCase))
                    {
                        // The webhook path needs the same key: release it first or this
                        // call deadlocks against our own lock.
                        await _lockService.ReleaseLockAsync(balanceLock, cancellationToken);
                        balanceLock = null;
                        await HandlePaymentConfirmedAsync(new WebhookPaymentData(
                            existingCode, payOsInfo.AmountPaid, "", existing.GatewayTransactionId ?? ""),
                            cancellationToken);
                        return new CreatePaymentLinkResponse(
                            CheckoutUrl: string.Empty,
                            QrCode: string.Empty,
                            OrderCode: existingCode,
                            PaymentLinkId: existing.GatewayTransactionId ?? string.Empty);
                    }

                    if (string.Equals(payOsInfo.Status, "PENDING", StringComparison.OrdinalIgnoreCase))
                    {
                        await _payOsService.CancelPaymentLinkAsync(existingCode, "User requested new remaining-payment link");
                        existing.Status = PaymentStatus.Cancelled;
                        existing.Note = "Thay thế bằng link thu phần còn lại mới.";
                        _paymentRepo.Update(existing);
                        await _unitOfWork.SaveChangesAsync(cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to reconcile existing remaining-payment link {OrderCode}", existingCode);
                }
            }

            var orderCode = await GenerateUniqueOrderCodeAsync(cancellationToken);
            var payment = new Payment
            {
                BookingId = booking.Id,
                PayerId = customerId,
                Type = BookingBalanceType,
                Amount = outstanding,
                Gateway = "PayOS",
                Status = PaymentStatus.Pending,
                OrderCode = orderCode,
                IdempotencyKey = $"payos_balance_{booking.Id}_{Guid.NewGuid():N}",
                Note = $"Chờ thanh toán phần còn lại booking {booking.BookingCode}"
            };
            await _paymentRepo.AddAsync(payment, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(returnUrl) || returnUrl.Contains("/account/wallet"))
            {
                returnUrl = string.IsNullOrWhiteSpace(returnUrl)
                    ? $"http://localhost:5173/booking/{bookingId}"
                    : returnUrl.Replace("/account/wallet", $"/booking/{bookingId}");
            }

            var result = await _payOsService.CreatePaymentLinkAsync(new CreatePaymentLinkInput
            {
                OrderCode = orderCode,
                Amount = (int)outstanding,
                Description = $"Thanh toan con lai {booking.BookingCode}",
                Items = new List<PaymentItemInput>
                {
                    new PaymentItemInput("Phần tiền thuê còn lại", 1, (int)outstanding)
                },
                ExpireAfterMinutes = 30,
                ReturnUrl = returnUrl,
                CancelUrl = returnUrl
            });

            payment.GatewayTransactionId = result.PaymentLinkId;
            _paymentRepo.Update(payment);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return new CreatePaymentLinkResponse(
                CheckoutUrl: result.CheckoutUrl,
                QrCode: result.QrCode,
                OrderCode: result.OrderCode,
                PaymentLinkId: result.PaymentLinkId);
        }
        finally
        {
            if (balanceLock is not null)
                await _lockService.ReleaseLockAsync(balanceLock, cancellationToken);
        }
    }

    public async Task<WalletDepositPaymentResponse> PayRemainingWithWalletAsync(
        long bookingId, long customerId, CancellationToken ct = default)
    {
        // Same key as the PayOS balance webhook and remaining-link creation: the three
        // channels must not each observe the full outstanding and collect it twice.
        var lockHandle = await _lockService.AcquireLockAsync($"booking:balance:{bookingId}", TimeSpan.FromSeconds(30), ct);
        if (lockHandle == null)
            throw new ValidationException(["Giao dịch thanh toán đang được xử lý, vui lòng thử lại."]);

        try
        {
            Payment? createdPayment = null;
            Booking? paidBooking = null;
            decimal paidAmount = 0m;

            await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                var liveBooking = await _bookingRepo.GetByIdAsync(bookingId, innerCt)
                    ?? throw new NotFoundException("Booking không tồn tại.");
                if (liveBooking.CustomerId != customerId)
                    throw new ValidationException(["Bạn không có quyền thanh toán booking này."]);
                if (!CanCollectOutstanding(liveBooking))
                    throw new ValidationException(["Booking không còn ở trạng thái có thể thu phần tiền còn lại."]);

                var (collected, outstanding, payments) = await LoadBookingPaymentsAsync(liveBooking, innerCt);
                if (outstanding <= 0m)
                    throw new ValidationException(["Booking đã được thanh toán đủ, không còn khoản nào cần thu."]);
                RemainingBalanceCalculator.ValidatePaymentAmount(outstanding, outstanding);

                var wallets = await _walletRepo.FindAsync(w => w.UserId == customerId, innerCt);
                var wallet = wallets.FirstOrDefault()
                    ?? throw new ValidationException(["Ví của bạn chưa được khởi tạo."]);
                if (wallet.Balance < outstanding)
                    throw new ValidationException([
                        $"Số dư ví không đủ. Cần {outstanding:N0}đ, hiện có {wallet.Balance:N0}đ."]);

                paidAmount = outstanding;
                var payment = new Payment
                {
                    BookingId = liveBooking.Id,
                    PayerId = customerId,
                    Type = BookingBalanceType,
                    Amount = outstanding,
                    Gateway = "Wallet",
                    Status = PaymentStatus.Paid,
                    PaidAt = DateTime.UtcNow,
                    GatewayTransactionId = $"WALLET-BALANCE-{liveBooking.BookingCode}",
                    // Deterministic for this collected state: a double-tap cannot
                    // create two balance payments for the same outstanding amount.
                    IdempotencyKey = $"wallet_booking_balance_{liveBooking.Id}_{collected:0}",
                    Note = "Thanh toán phần tiền thuê còn lại bằng ví MoveVN"
                };
                await _paymentRepo.AddAsync(payment, innerCt);

                var walletTx = new WalletTransaction
                {
                    WalletId = wallet.Id,
                    Type = WalletTransactionType.BookingPayment,
                    Amount = -outstanding,
                    BalanceAfter = wallet.Balance - outstanding,
                    ReferenceId = liveBooking.Id,
                    IdempotencyKey = $"bookingpayment_wallet_balance_{liveBooking.Id}_{collected:0}",
                    Note = $"Thanh toán phần còn lại bằng ví cho booking {liveBooking.BookingCode}"
                };
                await _walletRepo.AddTransactionAsync(walletTx, innerCt);
                wallet.Balance -= outstanding;
                wallet.TotalSpent += outstanding;
                _walletRepo.Update(wallet);

                // A pending PayOS balance link must not remain payable after the
                // customer already paid with the wallet.
                foreach (var pending in payments.Where(p =>
                             p.Type == BookingBalanceType && p.Status == PaymentStatus.Pending))
                {
                    pending.Status = PaymentStatus.Cancelled;
                    pending.Note = "Thay thế bằng thanh toán phần còn lại qua ví MoveVN";
                    _paymentRepo.Update(pending);
                    if (pending.OrderCode.HasValue)
                    {
                        try
                        {
                            await _payOsService.CancelPaymentLinkAsync(pending.OrderCode.Value, "Paid via wallet");
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Không hủy được PayOS balance link {OrderCode}", pending.OrderCode);
                        }
                    }
                }

                liveBooking.EscrowAmount += outstanding;
                liveBooking.UpdatedAt = DateTime.UtcNow;
                _bookingRepo.Update(liveBooking);
                await _bookingRepo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = liveBooking.Id,
                    FromStatus = liveBooking.Status,
                    ToStatus = liveBooking.Status,
                    ChangedBy = customerId,
                    Note = $"Thanh toán phần còn lại {outstanding:N0}đ bằng ví MoveVN.",
                    CreatedAt = DateTime.UtcNow
                }, innerCt);

                await _unitOfWork.SaveChangesAsync(innerCt);
                createdPayment = payment;
                paidBooking = liveBooking;
            }, ct);

            if (paidBooking is not null)
            {
                await NotifyUserAsync(
                    paidBooking.OwnerId,
                    paidBooking,
                    "Khách đã thanh toán phần còn lại",
                    $"{paidBooking.BookingCode}: khách đã thanh toán {paidAmount:N0}đ còn lại bằng ví MoveVN.",
                    "owner",
                    $"/booking/{paidBooking.Id}",
                    "BookingBalancePaid",
                    ct);

                await NotifyUserAsync(
                    paidBooking.CustomerId,
                    paidBooking,
                    "Thanh toán phần còn lại thành công",
                    $"{paidBooking.BookingCode}: bạn đã thanh toán {paidAmount:N0}đ còn lại bằng ví MoveVN.",
                    "customer",
                    $"/booking/{paidBooking.Id}",
                    "BookingBalancePaid",
                    ct);
            }

            return new WalletDepositPaymentResponse(bookingId, createdPayment?.Id ?? 0, paidAmount, "Paid");
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(["Giao dịch ví đang bận, vui lòng thử lại."]);
        }
        finally
        {
            await _lockService.ReleaseLockAsync(lockHandle, ct);
        }
    }

    public async Task HandlePaymentConfirmedAsync(WebhookPaymentData data, CancellationToken cancellationToken = default)
        => await _unitOfWork.ExecuteInTransactionAsync(ct => HandlePaymentConfirmedCoreAsync(data, ct), cancellationToken);

    private async Task HandlePaymentConfirmedCoreAsync(WebhookPaymentData data, CancellationToken cancellationToken)
    {
        var lockHandle = await _lockService.AcquireLockAsync($"payment_webhook:{data.OrderCode}", TimeSpan.FromSeconds(30), cancellationToken);
        if (lockHandle == null)
        {
            // Đang có worker khác xử lý đúng orderCode này: ném lỗi để PayOS retry.
            // Handler là idempotent (bỏ qua khi payment đã != Pending + key duy nhất),
            // nên retry an toàn; return lặng lẽ sẽ làm PayOS tưởng xong và mất retry
            // nếu worker kia crash giữa chừng (tiền đã trừ, escrow kẹt Pending).
            _logger.LogWarning("Webhook for OrderCode {OrderCode} is already being processed; requesting retry.", data.OrderCode);
            throw new InvalidOperationException($"Payment {data.OrderCode} is being processed concurrently; retry webhook.");
        }

        RedisLock? vehicleLock = null;
        RedisLock? balanceLock = null;

        try
        {
            var payments = await _paymentRepo.FindAsync(p => p.OrderCode == data.OrderCode, cancellationToken);
            var payment = payments.FirstOrDefault();

            if (payment == null)
            {
                _logger.LogError("Payment with OrderCode {OrderCode} not found.", data.OrderCode);
                return;
            }

            if (payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded or PaymentStatus.PartiallyRefunded
                || await _walletRepo.TransactionExistsAsync($"topup_{payment.Id}", cancellationToken))
            {
                _logger.LogInformation(
                    "Payment {OrderCode} is in state {Status}; ignoring late or duplicate webhook.",
                    data.OrderCode,
                    payment.Status);
                return;
            }

            if (data.Amount <= 0)
                throw new ValidationException(["Số tiền PayOS xác nhận phải lớn hơn 0."]);
            var canAllocate = payment.Status == PaymentStatus.Pending && payment.Amount == data.Amount;
            var expectedAmount = payment.Amount;

            Booking? booking = null;
            if (payment.Type is "BookingDeposit" or BookingDepositTopUpType or BookingBalanceType)
            {
                if (!payment.BookingId.HasValue)
                {
                    _logger.LogError("Payment {PaymentId} has no BookingId.", payment.Id);
                    throw new InvalidOperationException("Booking payment has no booking reference; reconciliation required.");
                }

                booking = await _bookingRepo.GetByIdAsync(payment.BookingId.Value, cancellationToken);
                if (booking is not null && payment.Type is ("BookingDeposit" or BookingDepositTopUpType))
                {
                    // Serialize deposits/extensions for one vehicle. The first successful
                    // deposit cancels competing Approved bookings before another webhook
                    // can settle them. A remaining-balance payment does not change the
                    // vehicle schedule, so it does not take this lock.
                    vehicleLock = await _lockService.AcquireLockAsync($"booking:vehicle:{booking.VehicleId}", TimeSpan.FromSeconds(30), cancellationToken);
                    if (vehicleLock is null)
                    {
                        // Xe đang được quyết toán bởi webhook khác: ném để PayOS retry
                        // thay vì bỏ lặng (payment kẹt Pending, khách phải tự polling).
                        _logger.LogWarning("Deposit for booking {BookingId} is waiting for another payment on vehicle {VehicleId}; requesting retry.", booking.Id, booking.VehicleId);
                        throw new InvalidOperationException($"Vehicle {booking.VehicleId} deposit in progress; retry webhook for booking {booking.Id}.");
                    }
                }

                if (booking is not null && payment.Type == BookingBalanceType)
                {
                    // One key shared with wallet payment and remaining-link creation, so
                    // only one channel can move the outstanding amount at a time.
                    balanceLock = await _lockService.AcquireLockAsync($"booking:balance:{booking.Id}", TimeSpan.FromSeconds(30), cancellationToken);
                    if (balanceLock is null)
                    {
                        _logger.LogWarning("Balance payment for booking {BookingId} is being processed concurrently; requesting retry.", booking.Id);
                        throw new InvalidOperationException($"Balance payment for booking {booking.Id} in progress; retry webhook.");
                    }

                    // Reload after the lock: a wallet balance payment may have completed
                    // between the initial read and acquiring the lock.
                    booking = await _bookingRepo.GetByIdAsync(payment.BookingId.Value, cancellationToken);
                }
            }

            // 1. Ensure the customer wallet exists before changing payment state.
            var customerWallets = await _walletRepo.FindAsync(w => w.UserId == payment.PayerId, cancellationToken);
            var customerWallet = customerWallets.FirstOrDefault();
            if (customerWallet == null)
            {
                customerWallet = new Wallet { UserId = payment.PayerId, Balance = 0, TotalEarned = 0, TotalSpent = 0 };
                await _walletRepo.AddAsync(customerWallet, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken); 
            }

            // 2. Only the verified webhook path can update a payment to Paid.
            payment.Status = PaymentStatus.Paid;
            payment.Amount = data.Amount;
            payment.PaidAt = DateTime.UtcNow;
            payment.GatewayTransactionId = data.PaymentLinkId;
            _paymentRepo.Update(payment);

            var topUpTx = new WalletTransaction
            {
                WalletId = customerWallet.Id,
                Type = WalletTransactionType.TopUp,
                Amount = data.Amount,
                BalanceAfter = customerWallet.Balance + data.Amount,
                ReferenceId = payment.Id,
                IdempotencyKey = $"topup_{payment.Id}",
                Note = "Nạp tiền qua PayOS"
            };
            await _walletRepo.AddTransactionAsync(topUpTx, cancellationToken);
            customerWallet.Balance += data.Amount;
            customerWallet.TotalEarned += data.Amount;

            if (payment.Type == "TopUp")
            {
                _walletRepo.Update(customerWallet);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                
                await _notificationService.CreateAsync(new CreateNotificationRequest
                {
                    UserId = payment.PayerId,
                    Type = "System",
                    Title = "Nạp tiền thành công",
                    Body = $"Bạn đã nạp thành công {data.Amount:N0}đ vào ví.",
                    DataJson = "{}",
                    Channel = "InApp",
                    DeduplicationKey = $"payment:topup:{payment.Id}:{payment.PayerId}"
                }, cancellationToken);
                
                return;
            }

            // The rest is for Booking payments
            if (booking is null || !canAllocate)
            {
                payment.Status = PaymentStatus.Refunded;
                payment.RefundedAmount = data.Amount;
                payment.RefundedAt = DateTime.UtcNow;
                payment.Note = $"Đã nhận {data.Amount:N0}đ (dự kiến {expectedAmount:N0}đ) nhưng không phân bổ vào escrow; tiền được trả vào ví.";
                _walletRepo.Update(customerWallet);
                await _unitOfWork.SaveChangesAsync(cancellationToken);
                return;
            }

            // Khách thanh toán phần cọc bổ sung khi gia hạn hợp đồng qua PayOS.
            // Tiền đã được PayOS thu (topUpTx trên đây đã nạp vào ví khách trước); nhánh này
            // trừ lại ví và giữ thêm vào escrow — tổng tiền trong ví không đổi (net zero).
            if (payment.Type == BookingDepositTopUpType)
            {
                if (booking.EscrowStatus != "Held" || booking.EscrowSettledAt.HasValue
                    || payment.ContractVersion is null
                    || booking.Status is not ("DepositPaid" or "InProgress")
                    || !booking.PaymentDueAt.HasValue || booking.PaymentDueAt <= DateTime.UtcNow
                    || data.Amount != booking.DepositAmount - booking.EscrowAmount
                    || await _bookingRepo.HasCommittedOverlapAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, cancellationToken))
                {
                    payment.Status = PaymentStatus.Refunded;
                    payment.RefundedAmount = data.Amount;
                    payment.RefundedAt = DateTime.UtcNow;
                    payment.Note = "Tiền đã nhận qua PayOS nhưng escrow của booking đã đóng; số tiền đã hoàn vào ví khách.";
                    _paymentRepo.Update(payment);
                    _walletRepo.Update(customerWallet);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);

                    await _notificationService.CreateAsync(new CreateNotificationRequest
                    {
                        UserId = payment.PayerId,
                        Type = "Payment",
                        Title = "Hoàn tiền cọc bổ sung vào ví",
                        Body = $"Booking {booking.BookingCode} không còn giữ cọc; {data.Amount:N0}đ đã được hoàn vào ví của bạn.",
                        DataJson = "{}",
                        Channel = "InApp",
                        DeduplicationKey = $"payment:topuprefund:{payment.Id}:{payment.PayerId}"
                    }, cancellationToken);
                    return;
                }

                var depositTx = new WalletTransaction
                {
                    WalletId = customerWallet.Id,
                    Type = WalletTransactionType.BookingPayment,
                    Amount = -data.Amount,
                    BalanceAfter = customerWallet.Balance - data.Amount,
                    ReferenceId = booking.Id,
                    IdempotencyKey = $"bookingpayment_{payment.Id}",
                    Note = $"Thanh toán cọc bổ sung khi gia hạn booking {booking.BookingCode}"
                };
                await _walletRepo.AddTransactionAsync(depositTx, cancellationToken);
                customerWallet.Balance -= data.Amount;
                customerWallet.TotalSpent += data.Amount;
                _walletRepo.Update(customerWallet);

                booking.EscrowAmount += data.Amount;
                booking.PaymentDueAt = null;
                booking.UpdatedAt = DateTime.UtcNow;
                _bookingRepo.Update(booking);
                await _bookingRepo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = booking.Status,
                    ToStatus = booking.Status,
                    ChangedBy = payment.PayerId,
                    Note = $"Thanh toán cọc bổ sung {data.Amount:N0}đ khi gia hạn hợp đồng (PayOS).",
                    CreatedAt = DateTime.UtcNow
                }, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);

                await NotifyUserAsync(
                    booking.OwnerId,
                    booking,
                    "Khách đã thanh toán cọc bổ sung",
                    $"{booking.BookingCode}: Khách đã thanh toán {data.Amount:N0}đ cọc bổ sung khi gia hạn hợp đồng.",
                    "owner",
                    $"/booking/{booking.Id}",
                    "ContractExtensionTopUp",
                    cancellationToken);

                await NotifyUserAsync(
                    booking.CustomerId,
                    booking,
                    "Thanh toán cọc bổ sung thành công",
                    $"{booking.BookingCode}: Bạn đã thanh toán {data.Amount:N0}đ cọc bổ sung thành công.",
                    "customer",
                    $"/booking/{booking.Id}",
                    "ContractExtensionTopUp",
                    cancellationToken);
                return;
            }

            // Khách thanh toán nốt phần tiền thuê còn lại qua PayOS. Tiền đã được
            // PayOS thu (topUpTx ở trên đã nạp vào ví khách); nhánh này trừ lại ví
            // và cộng vào escrow để chủ xe được giải ngân trên ĐÚNG số tiền đã thu.
            if (payment.Type == BookingBalanceType)
            {
                // Load EVERY payment of this booking: a stale PayOS link may have been
                // created before a wallet/earlier balance payment, so judging the
                // outstanding amount from this order code alone would over-credit
                // escrow (and pay the owner money that was never collected).
                var bookingPayments = await _paymentRepo.FindAsync(
                    p => p.BookingId == booking.Id, cancellationToken);
                var netAfterPayment = VerifiedBookingCollections.NetVerified(bookingPayments, booking.Id);
                var collectedBefore = Math.Max(netAfterPayment - data.Amount, 0m);
                var outstandingBefore = RemainingBalanceCalculator.ComputeOutstanding(
                    booking.TotalAmount, collectedBefore, 0m);
                var valid = CanCollectOutstanding(booking)
                    && data.Amount > 0m
                    && data.Amount <= outstandingBefore;

                if (!valid)
                {
                    payment.Status = PaymentStatus.Refunded;
                    payment.RefundedAmount = data.Amount;
                    payment.RefundedAt = DateTime.UtcNow;
                    payment.Note = outstandingBefore <= 0m
                        ? "Booking đã được thanh toán đủ; khoản thu thêm đã hoàn vào ví khách."
                        : "Booking không còn mở escrow để thu phần còn lại; tiền đã hoàn vào ví khách.";
                    _paymentRepo.Update(payment);
                    _walletRepo.Update(customerWallet);
                    await _unitOfWork.SaveChangesAsync(cancellationToken);

                    await _notificationService.CreateAsync(new CreateNotificationRequest
                    {
                        UserId = payment.PayerId,
                        Type = "Payment",
                        Title = "Hoàn tiền vào ví",
                        Body = $"Booking {booking.BookingCode}: {data.Amount:N0}đ không thể phân bổ vào escrow nên đã được hoàn vào ví của bạn.",
                        DataJson = "{}",
                        Channel = "InApp",
                        DeduplicationKey = $"payment:balancerefund:{payment.Id}:{payment.PayerId}"
                    }, cancellationToken);
                    return;
                }

                var balanceTx = new WalletTransaction
                {
                    WalletId = customerWallet.Id,
                    Type = WalletTransactionType.BookingPayment,
                    Amount = -data.Amount,
                    BalanceAfter = customerWallet.Balance - data.Amount,
                    ReferenceId = booking.Id,
                    IdempotencyKey = $"bookingpayment_{payment.Id}",
                    Note = $"Thanh toán phần còn lại booking {booking.BookingCode}"
                };
                await _walletRepo.AddTransactionAsync(balanceTx, cancellationToken);
                customerWallet.Balance -= data.Amount;
                customerWallet.TotalSpent += data.Amount;
                _walletRepo.Update(customerWallet);

                booking.EscrowAmount += data.Amount;
                booking.UpdatedAt = DateTime.UtcNow;
                _bookingRepo.Update(booking);
                await _bookingRepo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = booking.Status,
                    ToStatus = booking.Status,
                    ChangedBy = payment.PayerId,
                    Note = $"Thanh toán phần còn lại {data.Amount:N0}đ qua PayOS.",
                    CreatedAt = DateTime.UtcNow
                }, cancellationToken);
                await _unitOfWork.SaveChangesAsync(cancellationToken);

                await NotifyUserAsync(
                    booking.OwnerId,
                    booking,
                    "Khách đã thanh toán phần còn lại",
                    $"{booking.BookingCode}: khách đã thanh toán {data.Amount:N0}đ còn lại qua PayOS.",
                    "owner",
                    $"/booking/{booking.Id}",
                    "BookingBalancePaid",
                    cancellationToken);

                await NotifyUserAsync(
                    booking.CustomerId,
                    booking,
                    "Thanh toán phần còn lại thành công",
                    $"{booking.BookingCode}: bạn đã thanh toán {data.Amount:N0}đ còn lại thành công.",
                    "customer",
                    $"/booking/{booking.Id}",
                    "BookingBalancePaid",
                    cancellationToken);
                return;
            }

            var now = DateTime.UtcNow;
            if (booking.Status != "Approved"
                || (booking.PaymentDueAt ?? booking.StartDate) <= now
                || await _bookingRepo.HasCommittedOverlapAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, cancellationToken))
            {
                payment.Status = PaymentStatus.Refunded;
                payment.RefundedAmount = data.Amount;
                payment.RefundedAt = DateTime.UtcNow;
                payment.Note = "Booking hết hiệu lực hoặc lịch xe không đáp ứng khoảng đệm 60 phút; tiền đã hoàn vào ví khách.";
                _paymentRepo.Update(payment);
                _walletRepo.Update(customerWallet);
                await _unitOfWork.SaveChangesAsync(cancellationToken);

                await _notificationService.CreateAsync(new CreateNotificationRequest
                {
                    UserId = payment.PayerId,
                    Type = "Payment",
                    Title = "Hoàn tiền cọc vào ví",
                    Body = $"Booking {booking.BookingCode} không còn hiệu lực, {data.Amount:N0}đ đã được hoàn vào ví của bạn.",
                    DataJson = "{}",
                    Channel = "InApp",
                    DeduplicationKey = $"payment:refund:{payment.Id}:{payment.PayerId}"
                }, cancellationToken);
                return;
            }

            var paymentTx = new WalletTransaction
            {
                WalletId = customerWallet.Id,
                Type = WalletTransactionType.BookingPayment,
                Amount = -data.Amount, 
                BalanceAfter = customerWallet.Balance - data.Amount,
                ReferenceId = booking.Id,
                IdempotencyKey = $"bookingpayment_{payment.Id}",
                Note = $"Thanh toán cọc cho booking {booking.BookingCode}"
            };
            await _walletRepo.AddTransactionAsync(paymentTx, cancellationToken);
            customerWallet.Balance -= data.Amount;
            customerWallet.TotalSpent += data.Amount;
            _walletRepo.Update(customerWallet);

            // 3.+4. Chuyển booking sang DepositPaid + giữ cọc (escrow thật, chưa quyết toán
            //    cho Owner/Admin — việc phân phối chỉ xảy ra khi booking hoàn tất) + hủy các
            //    booking trùng lịch. Tất cả trong một lần lưu (atomic).
            await AdvanceBookingToDepositPaidAsync(
                payment, booking, data.Amount,
                "Hệ thống xác nhận đã nhận cọc qua PayOS", cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            // Send notifications outside transaction
            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Khách hàng đã thanh toán cọc",
                $"{booking.BookingCode}: Khách hàng đã thanh toán cọc thành công qua PayOS.",
                "owner",
                $"/booking/{booking.Id}",
                "BookingDepositPaid",
                cancellationToken);

            await NotifyUserAsync(
                booking.CustomerId,
                booking,
                "Thanh toán cọc thành công",
                $"{booking.BookingCode}: Bạn đã thanh toán cọc thành công.",
                "customer",
                $"/booking/{booking.Id}",
                "BookingDepositPaid",
                cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process payment webhook for OrderCode {OrderCode}", data.OrderCode);
            throw;
        }
        finally
        {
            if (balanceLock is not null)
                await _lockService.ReleaseLockAsync(balanceLock, cancellationToken);
            if (vehicleLock is not null)
                await _lockService.ReleaseLockAsync(vehicleLock, cancellationToken);
            await _lockService.ReleaseLockAsync(lockHandle, cancellationToken);
        }
    }

    /// <summary>
    /// Chuyển booking từ Approved sang DepositPaid, giữ tiền cọc (escrow chưa quyết toán),
    /// ghi lịch sử trạng thái và hủy các booking trùng lịch. Dùng chung cho mọi nguồn thanh
    /// toán cọc (PayOS webhook / polling lẫn thanh toán bằng ví). Caller chịu trách nhiệm SaveChanges.
    /// </summary>
    private async Task AdvanceBookingToDepositPaidAsync(Payment payment, Booking booking, decimal amount, string note, CancellationToken ct)
    {
        // Hard-guard nằm NGAY trong helper: chỉ advance khi booking còn hiệu lực nhận cọc.
        // Đây là nguồn sự thật duy nhất cho mọi cổng thanh toán cọc (webhook PayOS, ví…).
        // Caller nào bỏ quên guard cũng không thể "advance" một booking không hợp lệ.
        var now = DateTime.UtcNow;
        if (booking.Status != "Approved"
            || (booking.PaymentDueAt ?? booking.StartDate) <= now)
            throw new ValidationException(new[] { "Booking không còn hiệu lực để nhận cọc vì đã hết hạn thanh toán." });
        if (await _bookingRepo.HasCommittedOverlapAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, ct))
            throw new ValidationException(["Xe đã có chuyến khác hoặc không đủ khoảng đệm 60 phút."]);

        var settledAt = DateTime.UtcNow;
        var oldStatus = booking.Status;
        booking.Status = "DepositPaid";
        booking.EscrowAmount = amount;
        booking.EscrowStatus = "Held";
        booking.EscrowHeldAt = settledAt;
        booking.PaymentDueAt = null;
        booking.UpdatedAt = settledAt;
        _bookingRepo.Update(booking);

        await _bookingRepo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = oldStatus,
            ToStatus = "DepositPaid",
            ChangedBy = payment.PayerId,
            Note = note,
        }, ct);

        var overlapping = await _bookingRepo.GetOverlappingBookingsAsync(booking.VehicleId, booking.StartDate, booking.EndDate, booking.Id, ct);
        foreach (var overlap in overlapping)
        {
            if (overlap.Status == "Cancelled") continue;

            var oldOverlapStatus = overlap.Status;
            overlap.Status = "Cancelled";
            overlap.CancelReason = "Xe đã có khách khác thanh toán cọc thành công.";
            overlap.CancelledAt = DateTime.UtcNow;
            overlap.UpdatedAt = DateTime.UtcNow;
            _bookingRepo.Update(overlap);

            await _bookingRepo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = overlap.Id,
                FromStatus = oldOverlapStatus,
                ToStatus = "Cancelled",
                ChangedBy = payment.PayerId,
                Note = "Hệ thống tự động hủy do trùng lịch",
            }, ct);

            await NotifyUserAsync(
                overlap.CustomerId,
                overlap,
                "Booking bị hủy do trùng lịch",
                $"{overlap.BookingCode}: Xe đã có người khác đặt cọc trước. Bạn có thể tìm xe khác nhé.",
                "customer",
                $"/booking/{overlap.Id}",
                "BookingCancelled",
                ct);

            await MoveVN.Application.Modules.Bookings.Services.BookingCancellationFinalizer.FinalizeAsync(
                _bookingRepo, _sponsorReversalService, overlap.Id, "Booking cancelled because another booking paid the deposit first", ct);
        }
    }

    /// <summary>
    /// Thanh toán tiền cọc bằng số dư ví của khách. Tiền cọc được trừ vào ví (BookingPayment) và
    /// chuyển thành escrow giữ tại platform — không tạo luồng tiền qua PayOS. Toàn bộ thay đổi
    /// (trừ ví, ghi Payment, chuyển booking, hủy booking trùng lịch) nằm trong một transaction.
    /// </summary>
    public async Task<WalletDepositPaymentResponse> PayDepositWithWalletAsync(long bookingId, long customerId, CancellationToken ct = default)
    {
        var lockHandle = await _lockService.AcquireLockAsync($"wallet_deposit:{bookingId}", TimeSpan.FromSeconds(30), ct);
        if (lockHandle == null)
            throw new ValidationException(new[] { "Giao dịch cọc đang được xử lý, vui lòng thử lại." });

        RedisLock? vehicleLock = null;
        try
        {
            var booking = await _bookingRepo.GetByIdAsync(bookingId, ct)
                ?? throw new NotFoundException("Booking không tồn tại.");

            if (booking.CustomerId != customerId)
                throw new ValidationException(new[] { "Bạn không có quyền thanh toán booking này." });

            var now = DateTime.UtcNow;
            if (booking.StartDate <= now)
                throw new ValidationException(new[] { "Đã đến giờ nhận xe, không thể thanh toán cọc." });
            if ((booking.PaymentDueAt ?? booking.StartDate) <= now)
                throw new ValidationException(new[] { "Đã hết hạn thanh toán tiền cọc." });

            vehicleLock = await _lockService.AcquireLockAsync($"booking:vehicle:{booking.VehicleId}", TimeSpan.FromSeconds(30), ct);
            if (vehicleLock is null)
                throw new ValidationException(new[] { "Xe đang được xử lý thanh toán cọc cho một booking khác, vui lòng thử lại." });

            Payment? createdPayment = null;
            decimal depositAmount = booking.DepositAmount;

            await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                var liveBooking = await _bookingRepo.GetByIdAsync(bookingId, innerCt)
                    ?? throw new NotFoundException("Booking không tồn tại.");

                if (liveBooking.Status != "Approved")
                    throw new ValidationException(new[] { "Booking không còn ở trạng thái chờ thanh toán cọc." });
                if (liveBooking.StartDate <= DateTime.UtcNow)
                    throw new ValidationException(new[] { "Đã đến giờ nhận xe, không thể thanh toán cọc." });
                if ((liveBooking.PaymentDueAt ?? liveBooking.StartDate) <= DateTime.UtcNow)
                    throw new ValidationException(new[] { "Đã hết hạn thanh toán tiền cọc." });
                if (liveBooking.DepositAmount <= 0)
                    throw new ValidationException(new[] { "Booking không có tiền cọc." });
                if (await _bookingRepo.HasCommittedOverlapAsync(liveBooking.VehicleId, liveBooking.StartDate, liveBooking.EndDate, liveBooking.Id, innerCt))
                    throw new ValidationException(["Lịch xe bị trùng hoặc không đủ khoảng đệm 60 phút. Chưa trừ tiền ví."]);

                var wallets = await _walletRepo.FindAsync(w => w.UserId == customerId, innerCt);
                var wallet = wallets.FirstOrDefault()
                    ?? throw new ValidationException(new[] { "Ví của bạn chưa được khởi tạo." });

                if (wallet.Balance < liveBooking.DepositAmount)
                    throw new ValidationException(new[] { $"Số dư ví không đủ. Cần {liveBooking.DepositAmount:N0}đ, hiện có {wallet.Balance:N0}đ." });

                var payment = new Payment
                {
                    BookingId = liveBooking.Id,
                    PayerId = customerId,
                    Type = "BookingDeposit",
                    Amount = liveBooking.DepositAmount,
                    Gateway = "Wallet",
                    Status = PaymentStatus.Paid,
                    PaidAt = DateTime.UtcNow,
                    GatewayTransactionId = $"WALLET-{liveBooking.BookingCode}",
                    IdempotencyKey = $"wallet_deposit_{liveBooking.Id}",
                    Note = "Thanh toán cọc bằng ví MoveVN"
                };
                await _paymentRepo.AddAsync(payment, innerCt);

                var paymentTx = new WalletTransaction
                {
                    WalletId = wallet.Id,
                    Type = WalletTransactionType.BookingPayment,
                    Amount = -liveBooking.DepositAmount,
                    BalanceAfter = wallet.Balance - liveBooking.DepositAmount,
                    ReferenceId = liveBooking.Id,
                    IdempotencyKey = $"bookingpayment_wallet_{liveBooking.Id}",
                    Note = $"Thanh toán cọc bằng ví cho booking {liveBooking.BookingCode}"
                };
                await _walletRepo.AddTransactionAsync(paymentTx, innerCt);
                wallet.Balance -= liveBooking.DepositAmount;
                wallet.TotalSpent += liveBooking.DepositAmount;
                _walletRepo.Update(wallet);

                // Hủy các link PayOS còn Pending của booking để không phải "đúp" thanh toán.
                var pendingLinks = await _paymentRepo.FindAsync(
                    p => p.BookingId == liveBooking.Id
                         && p.Type == "BookingDeposit"
                         && p.Status == PaymentStatus.Pending, innerCt);
                foreach (var pending in pendingLinks)
                {
                    pending.Status = PaymentStatus.Cancelled;
                    pending.Note = "Thay thế bằng thanh toán cọc qua ví MoveVN";
                    _paymentRepo.Update(pending);

                    if (pending.OrderCode.HasValue)
                    {
                        try
                        {
                            await _payOsService.CancelPaymentLinkAsync(pending.OrderCode.Value, "Paid via wallet");
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Không hủy được PayOS link {OrderCode} khi thanh toán bằng ví", pending.OrderCode);
                        }
                    }
                }

                await AdvanceBookingToDepositPaidAsync(
                    payment, liveBooking, liveBooking.DepositAmount,
                    "Hệ thống xác nhận đã nhận cọc qua ví MoveVN", innerCt);

                await _unitOfWork.SaveChangesAsync(innerCt);
                createdPayment = payment;
                depositAmount = liveBooking.DepositAmount;
            }, ct);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Khách hàng đã thanh toán cọc",
                $"{booking.BookingCode}: Khách hàng đã thanh toán cọc thành công bằng ví MoveVN.",
                "owner",
                $"/booking/{booking.Id}",
                "BookingDepositPaid",
                ct);

            await NotifyUserAsync(
                booking.CustomerId,
                booking,
                "Thanh toán cọc thành công",
                $"{booking.BookingCode}: Bạn đã thanh toán cọc thành công bằng ví MoveVN.",
                "customer",
                $"/booking/{booking.Id}",
                "BookingDepositPaid",
                ct);

            _logger.LogInformation("Customer #{CustomerId} paid booking #{BookingId} deposit {Amount:N0} with wallet, PaymentId={PaymentId}", customerId, bookingId, depositAmount, createdPayment?.Id);

            return new WalletDepositPaymentResponse(bookingId, createdPayment?.Id ?? 0, depositAmount, "DepositPaid");
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(new[] { "Giao dịch ví đang bận, vui lòng thử lại." });
        }
        finally
        {
            if (vehicleLock is not null)
                await _lockService.ReleaseLockAsync(vehicleLock, ct);
            await _lockService.ReleaseLockAsync(lockHandle, ct);
        }
    }

    private async Task NotifyUserAsync(
        long userId,
        Booking booking,
        string title,
        string body,
        string roleTarget,
        string targetPath,
        string action,
        CancellationToken cancellationToken)
    {
        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            Type = "Payment",
            Title = title,
            Body = body,
            DataJson = JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                vehicleId = booking.VehicleId,
                status = booking.Status,
                roleTarget,
                targetPath,
                action
            }),
            Channel = "InApp",
            DeduplicationKey = $"payment:booking:{booking.Id}:{action}:{userId}"
        }, cancellationToken);
    }

    public async Task<CreatePaymentLinkResponse> CreateTopUpPaymentLinkAsync(long userId, decimal amount, string? returnUrl, CancellationToken cancellationToken = default)
    {
        if (amount < 5000m || amount > 100_000_000m || amount != decimal.Truncate(amount))
            throw new ValidationException(["Số tiền nạp phải là số nguyên VND từ 5.000đ đến 100.000.000đ."]);
        var walletId = (await _walletRepo.FindAsync(w => w.UserId == userId, cancellationToken)).FirstOrDefault()?.Id;
        if (walletId == null)
        {
            var wallet = new Wallet { UserId = userId, Balance = 0, TotalEarned = 0, TotalSpent = 0 };
            await _walletRepo.AddAsync(wallet, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            walletId = wallet.Id;
        }

        var orderCode = await GenerateUniqueOrderCodeAsync(cancellationToken);

        var payment = new Payment
        {
            OrderCode = orderCode,
            Amount = amount,
            Status = PaymentStatus.Pending,
            Type = "TopUp", 
            BookingId = null, // Since there is no booking
            PayerId = userId,
            Gateway = "PayOS",
            IdempotencyKey = Guid.NewGuid().ToString()
        };

        await _paymentRepo.AddAsync(payment, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(returnUrl))
        {
            returnUrl = "http://localhost:5173/account/wallet";
        }

        var paymentLinkRequest = new CreatePaymentLinkInput
        {
            OrderCode = orderCode,
            Amount = (int)amount,
            Description = $"Nap tien vi",
            Items = new List<PaymentItemInput>
            {
                new PaymentItemInput("Nap tien vao vi MoveVN", 1, (int)amount)
            },
            ExpireAfterMinutes = 30,
            ReturnUrl = returnUrl,
            CancelUrl = returnUrl
        };

        var payOsResponse = await _payOsService.CreatePaymentLinkAsync(paymentLinkRequest);

        payment.GatewayTransactionId = payOsResponse.PaymentLinkId;
        _paymentRepo.Update(payment);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new CreatePaymentLinkResponse(
            payOsResponse.CheckoutUrl,
            payOsResponse.QrCode,
            orderCode,
            payOsResponse.PaymentLinkId
        );
    }

    // ──────────────────────────────────────────────
    //  Sinh OrderCode an toàn cho PayOS (≤ 9007199254740991) + duy nhất trong DB.
    // ──────────────────────────────────────────────
    private async Task<long> GenerateUniqueOrderCodeAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var candidate = long.Parse($"{DateTime.UtcNow:yyMMddHHmmss}{Random.Shared.Next(100, 999)}");
            if (!(await _paymentRepo.FindAsync(p => p.OrderCode == candidate, cancellationToken)).Any())
            {
                return candidate;
            }
        }

        // Gần như không xảy ra (trùng cả giây lẫn random 5 lần): vẫn trả mã hợp lệ,
        // PayOS sẽ báo trùng rõ ràng thay vì tràn số.
        return long.Parse($"{DateTime.UtcNow:yyMMddHHmmss}{Random.Shared.Next(100, 999)}");
    }

    // ──────────────────────────────────────────────
    //  POLLING: Kiểm tra trạng thái thanh toán từ PayOS
    //  (Thay thế webhook khi dev local không có ngrok)
    // ──────────────────────────────────────────────
    public async Task<PaymentStatusResponse> CheckPaymentStatusAsync(long orderCode, long requesterUserId, bool isStaffOrAdmin, CancellationToken cancellationToken = default)
    {
        _logger.LogInformation("CheckPaymentStatus called for OrderCode={OrderCode}", orderCode);

        // 1. Tìm payment trong DB
        var payments = await _paymentRepo.FindAsync(p => p.OrderCode == orderCode, cancellationToken);
        var payment = payments.FirstOrDefault();

        if (payment == null)
        {
            _logger.LogWarning("CheckPaymentStatus: Payment not found for OrderCode={OrderCode}", orderCode);
            return new PaymentStatusResponse(orderCode, "NotFound", 0, 0, false, "Không tìm thấy giao dịch.");
        }

        // 1b. Chỉ chủ giao dịch (PayerId) hoặc Staff/Admin được xem/kích đối soát.
        // Trả NotFound thay vì Forbidden để không lộ sự tồn tại của mã đơn người khác.
        // Webhook PayOS đi đường HandlePaymentConfirmedAsync riêng (xác thực chữ ký), không qua đây.
        if (!isStaffOrAdmin && payment.PayerId != requesterUserId)
        {
            _logger.LogWarning("CheckPaymentStatus: user {UserId} probed OrderCode={OrderCode} owned by {PayerId}", requesterUserId, orderCode, payment.PayerId);
            return new PaymentStatusResponse(orderCode, "NotFound", 0, 0, false, "Không tìm thấy giao dịch.");
        }

        _logger.LogInformation("CheckPaymentStatus: Payment #{PaymentId} Status={Status} for OrderCode={OrderCode}", payment.Id, payment.Status, orderCode);

        // 2. Nếu đã xử lý rồi (Paid, Failed, Cancelled...) → trả về luôn
        if (payment.Status is PaymentStatus.Paid or PaymentStatus.Refunded or PaymentStatus.PartiallyRefunded)
        {
            return new PaymentStatusResponse(
                orderCode,
                payment.Status,
                payment.Amount,
                payment.Status == PaymentStatus.Paid ? payment.Amount : 0,
                payment.Status == PaymentStatus.Paid,
                payment.Status == PaymentStatus.Paid
                    ? "Thanh toán đã được xác nhận."
                    : $"Trạng thái giao dịch: {payment.Status}."
            );
        }

        // 3. Gọi PayOS kiểm tra trạng thái thực tế
        PaymentLinkInfo payOsInfo;
        try
        {
            payOsInfo = await _payOsService.GetPaymentLinkInfoAsync(orderCode);
            _logger.LogInformation("CheckPaymentStatus: PayOS returned Status={PayOsStatus}, AmountPaid={AmountPaid} for OrderCode={OrderCode}",
                payOsInfo.Status, payOsInfo.AmountPaid, orderCode);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "CheckPaymentStatus: Failed to poll PayOS for OrderCode {OrderCode}", orderCode);
            return new PaymentStatusResponse(orderCode, "Pending", payment.Amount, 0, false, "Đang chờ thanh toán.");
        }

        // 4. PayOS trả về PAID → xử lý xác nhận (reuse logic webhook)
        if (string.Equals(payOsInfo.Status, "PAID", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogInformation("CheckPaymentStatus: Polling detected PAID for OrderCode {OrderCode}. Processing confirmation...", orderCode);

            var webhookData = new WebhookPaymentData(
                orderCode,
                payOsInfo.AmountPaid,
                "",
                payment.GatewayTransactionId ?? ""
            );

            try
            {
                await HandlePaymentConfirmedAsync(webhookData, cancellationToken);
                _logger.LogInformation("CheckPaymentStatus: HandlePaymentConfirmedAsync completed for OrderCode {OrderCode}", orderCode);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "CheckPaymentStatus: HandlePaymentConfirmedAsync FAILED for OrderCode {OrderCode}", orderCode);
            }

            // Re-read the payment state: if the confirmation actually failed, never report success.
            var reloadedPayments = await _paymentRepo.FindAsync(p => p.OrderCode == orderCode, cancellationToken);
            var reloaded = reloadedPayments.FirstOrDefault();
            if (reloaded?.Status == PaymentStatus.Refunded)
                return new PaymentStatusResponse(orderCode, PaymentStatus.Refunded, reloaded.Amount,
                    payOsInfo.AmountPaid, false, "Đã nhận tiền và trả vào ví vì booking không còn đủ điều kiện nhận cọc.");
            if (reloaded is null || reloaded.Status != PaymentStatus.Paid)
            {
                return new PaymentStatusResponse(
                    orderCode,
                    "Pending",
                    payment.Amount,
                    payOsInfo.AmountPaid,
                    false,
                    "Đã nhận tiền nhưng xác nhận chưa hoàn tất. Vui lòng thử lại."
                );
            }

            return new PaymentStatusResponse(
                orderCode,
                PaymentStatus.Paid,
                reloaded.Amount,
                payOsInfo.AmountPaid,
                true,
                "Thanh toán thành công! Giao dịch đã được xác nhận."
            );
        }

        // 5. PayOS trả về CANCELLED hoặc EXPIRED
        if (string.Equals(payOsInfo.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase) || string.Equals(payOsInfo.Status, "EXPIRED", StringComparison.OrdinalIgnoreCase))
        {
            var isCancelled = string.Equals(payOsInfo.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase);
            payment.Status = isCancelled ? PaymentStatus.Cancelled : PaymentStatus.Expired;
            payment.Note = $"PayOS status: {payOsInfo.Status} (detected via polling)";
            _paymentRepo.Update(payment);
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return new PaymentStatusResponse(
                orderCode,
                payment.Status,
                payment.Amount,
                0,
                false,
                isCancelled
                    ? "Giao dịch đã bị hủy."
                    : "Giao dịch đã hết hạn."
            );
        }

        // 6. Vẫn đang PENDING trên PayOS
        return new PaymentStatusResponse(
            orderCode,
            "Pending",
            payment.Amount,
            payOsInfo.AmountPaid,
            false,
            "Đang chờ thanh toán."
        );
    }
}
