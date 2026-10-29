using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Api.Services;

public class BookingAutoCancelJob
{
    private static readonly TimeSpan DefaultPendingTimeout = TimeSpan.FromHours(24);
    private const int DefaultBatchSize = 50;

    private readonly IConfiguration _configuration;
    private readonly ILogger<BookingAutoCancelJob> _logger;
    private readonly IServiceScopeFactory _scopeFactory;

    public BookingAutoCancelJob(
        IConfiguration configuration,
        ILogger<BookingAutoCancelJob> logger,
        IServiceScopeFactory scopeFactory)
    {
        _configuration = configuration;
        _logger = logger;
        _scopeFactory = scopeFactory;
    }

    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [60, 300, 900], OnAttemptsExceeded = AttemptsExceededAction.Fail)]
    [DisableConcurrentExecution(timeoutInSeconds: 600)]
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (!GetBool("BOOKING_AUTO_CANCEL_ENABLED", "BookingAutoCancel:Enabled", true))
        {
            _logger.LogInformation("Booking auto-cancel job is disabled by environment configuration.");
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var systemConfig = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
            var enabled = await systemConfig.GetBoolAsync(
                SystemConfigKeys.BookingAutoCancelEnabled,
                true,
                cancellationToken);

            if (!enabled)
            {
                return;
            }

            await AutoCancelExpiredPendingBookingsAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await AutoCancelExpiredApprovedBookingsAsync(scope.ServiceProvider, cancellationToken);
            await AutoCancelExpiredExtensionTopUpsAsync(scope.ServiceProvider, cancellationToken);
            await AutoCancelOverdueBookingsAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await AutoReleaseCompletedEscrowAsync(scope.ServiceProvider, cancellationToken);
            await AutoConfirmCustomerCheckoutAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await AutoConfirmOwnerReceiptAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await CollectPendingPlatformFeesAsync(scope.ServiceProvider, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogError(exception, "Booking auto-cancel job failed and will be retried by Hangfire.");
            throw;
        }
    }

    private async Task AutoCancelExpiredApprovedBookingsAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var bookingRepository = serviceProvider.GetRequiredService<IBookingRepository>();
        var notificationService = serviceProvider.GetRequiredService<INotificationService>();
        var auditLogRepository = serviceProvider.GetRequiredService<IAuditLogRepository>();
        var contractService = serviceProvider.GetRequiredService<IContractService>();
        var disputeRepository = serviceProvider.GetRequiredService<IDisputeRepository>();
        var sponsorReversal = serviceProvider.GetService<ISponsorReversalService>();
        var now = DateTime.UtcNow;
        var expiredBookings = (await bookingRepository.GetExpiredApprovedAsync(now, cancellationToken))
            .Take(GetBatchSize())
            .ToList();

        if (expiredBookings.Count == 0) return;

        var cancelledBookings = new List<Booking>();
        foreach (var booking in expiredBookings)
        {
            const string reason = "Khách hàng không thanh toán tiền cọc đúng hạn. Hệ thống tự động hủy booking.";
            var reloaded = await bookingRepository.GetByIdAsync(booking.Id, cancellationToken);
            if (reloaded is null || reloaded.Status != "Approved")
                continue;

            var paymentDeadline = reloaded.PaymentDueAt ?? reloaded.StartDate;
            if (paymentDeadline > now)
                continue;

            await disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                await contractService.CancelLiveForBookingAsync(reloaded.Id, reason, null, ct);
                reloaded.Status = "Cancelled";
                reloaded.CancelReason = reason;
                reloaded.CancelledAt = now;
                reloaded.UpdatedAt = now;
                reloaded.CancellationSource = "PaymentTimeout";
                bookingRepository.Update(reloaded);
                await bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = reloaded.Id,
                    FromStatus = "Approved",
                    ToStatus = "Cancelled",
                    Note = reason,
                    CreatedAt = now
                }, ct);
                await auditLogRepository.AddAsync(new AuditLog
                {
                    ActorId = null,
                    ActorRole = "System",
                    Action = "BookingAutoCancelled",
                    EntityType = nameof(Booking),
                    EntityId = reloaded.Id,
                    OldValue = JsonSerializer.Serialize(new { Status = "Approved" }),
                    NewValue = JsonSerializer.Serialize(new
                    {
                        reloaded.Status,
                        reloaded.CancelReason,
                        reloaded.CancellationSource,
                        reloaded.CancelledAt
                    }),
                    CreatedAt = now
                }, ct);
                await BookingCancellationFinalizer.FinalizeAsync(
                    bookingRepository, sponsorReversal, reloaded.Id, reason, ct);
                await bookingRepository.SaveChangesAsync(ct);
            }, cancellationToken);
            cancelledBookings.Add(reloaded);
        }

        foreach (var booking in cancelledBookings)
        {
            await NotifyBookingAutoRejectedAsync(notificationService, booking, booking.CustomerId, "customer", cancellationToken);
            if (booking.OwnerId != booking.CustomerId)
                await NotifyBookingAutoRejectedAsync(notificationService, booking, booking.OwnerId, "owner", cancellationToken);
        }
        _logger.LogInformation("Auto-cancelled {Count} approved booking(s) after deposit deadline.", cancelledBookings.Count);
    }

    private async Task AutoCancelExpiredPendingBookingsAsync(
        IServiceProvider serviceProvider,
        ISystemConfigService systemConfig,
        CancellationToken cancellationToken)
    {
        var bookingRepository = serviceProvider.GetRequiredService<IBookingRepository>();
        var notificationService = serviceProvider.GetRequiredService<INotificationService>();
        var auditLogRepository = serviceProvider.GetRequiredService<IAuditLogRepository>();
        var disputeRepository = serviceProvider.GetRequiredService<IDisputeRepository>();

        var sponsorReversal = serviceProvider.GetService<ISponsorReversalService>();
        var now = DateTime.UtcNow;
        var pendingTimeout = await GetPendingTimeoutAsync(systemConfig, cancellationToken);
        var threshold = now.Subtract(pendingTimeout);
        var batchSize = GetBatchSize();

        var expiredBookings = (await bookingRepository.GetExpiredPendingAsync(threshold, cancellationToken))
            .Take(batchSize)
            .ToList();

        if (expiredBookings.Count == 0)
        {
            return;
        }

        var rejectedBookings = new List<Booking>();
        foreach (var booking in expiredBookings)
        {
            var reloaded = await bookingRepository.GetByIdAsync(booking.Id, cancellationToken);
            if (reloaded is null || reloaded.Status != "Pending" || reloaded.CreatedAt >= threshold)
                continue;

            var previousStatus = reloaded.Status;
            var reason = $"Chủ xe không phản hồi trong {pendingTimeout.TotalHours:0} giờ. Hệ thống tự động từ chối booking.";

            // One transaction per booking: the status change, audit row, voucher
            // quota return and sponsor reversal must not be applied partially. The
            // finalizer writes with raw SQL/ExecuteUpdate, so a batch-level
            // SaveChanges would leave the financial side effects committed even if
            // the booking row itself failed to save.
            await disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                reloaded.Status = "Rejected";
                reloaded.CancelReason = reason;
                reloaded.CancelledAt = now;
                reloaded.UpdatedAt = now;

                bookingRepository.Update(reloaded);
                await bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = reloaded.Id,
                    FromStatus = previousStatus,
                    ToStatus = "Rejected",
                    ChangedBy = null,
                    Note = reason,
                    CreatedAt = now
                }, ct);
                await auditLogRepository.AddAsync(new AuditLog
                {
                    ActorId = null,
                    ActorRole = "System",
                    Action = "BookingAutoRejected",
                    EntityType = nameof(Booking),
                    EntityId = reloaded.Id,
                    OldValue = JsonSerializer.Serialize(new { Status = previousStatus }),
                    NewValue = JsonSerializer.Serialize(new
                    {
                        reloaded.Status,
                        reloaded.CancelReason,
                        reloaded.CancelledAt
                    }),
                    CreatedAt = now
                }, ct);

                await BookingCancellationFinalizer.FinalizeAsync(
                    bookingRepository, sponsorReversal, reloaded.Id, reason, ct);
                await bookingRepository.SaveChangesAsync(ct);
            }, cancellationToken);

            rejectedBookings.Add(reloaded);
        }

        foreach (var booking in rejectedBookings)
        {
            await NotifyBookingAutoRejectedAsync(notificationService, booking, booking.CustomerId, "customer", cancellationToken);

            if (booking.OwnerId != booking.CustomerId)
            {
                await NotifyBookingAutoRejectedAsync(notificationService, booking, booking.OwnerId, "owner", cancellationToken);
            }
        }

        _logger.LogInformation("Auto-rejected {Count} pending booking(s) without an owner response.", rejectedBookings.Count);
    }

    private async Task AutoCancelExpiredExtensionTopUpsAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var paymentRepository = serviceProvider.GetRequiredService<IPaymentRepository>();
        var bookingRepository = serviceProvider.GetRequiredService<IBookingRepository>();
        var contractService = serviceProvider.GetRequiredService<IContractService>();

        var now = DateTime.UtcNow;
        var pendingTopUps = await paymentRepository.FindAsync(
            p => p.Type == "BookingDepositTopUp" && p.Status == PaymentStatus.Pending,
            cancellationToken);

        var expiredByBooking = pendingTopUps
            .Where(p => p.BookingId.HasValue)
            .GroupBy(p => p.BookingId!.Value)
            .Take(GetBatchSize());

        var cancelled = 0;
        foreach (var group in expiredByBooking)
        {
            var bookingId = group.Key;
            var booking = await bookingRepository.GetByIdAsync(bookingId, cancellationToken);
            if (booking is null || !booking.PaymentDueAt.HasValue || booking.PaymentDueAt > now)
                continue;

            var contracts = await contractService.GetByBookingAsync(bookingId, cancellationToken);
            var pendingExtension = contracts
                .Where(c => c.Status == ContractStatus.PendingSigning)
                .OrderByDescending(c => c.Version)
                .FirstOrDefault();
            if (pendingExtension is null)
                continue;

            var handled = await contractService.CancelPendingExtensionAsync(
                pendingExtension.Id,
                "Quá hạn thanh toán cọc bổ sung khi gia hạn. Hệ thống tự động hủy yêu cầu gia hạn.",
                cancellationToken);
            if (handled)
                cancelled++;
        }

        if (cancelled > 0)
            _logger.LogInformation("Auto-cancelled {Count} pending extension(s) after top-up payment deadline.", cancelled);
    }

    internal async Task AutoCancelOverdueBookingsAsync(
        IServiceProvider serviceProvider,
        ISystemConfigService systemConfig,
        CancellationToken cancellationToken)
    {
        var bookingRepository = serviceProvider.GetRequiredService<IBookingRepository>();
        var notificationService = serviceProvider.GetRequiredService<INotificationService>();
        var auditLogRepository = serviceProvider.GetRequiredService<IAuditLogRepository>();
        var contractService = serviceProvider.GetRequiredService<IContractService>();
        var walletService = serviceProvider.GetRequiredService<IBookingWalletService>();
        var disputeRepository = serviceProvider.GetRequiredService<IDisputeRepository>();
        var lockService = serviceProvider.GetRequiredService<IRedisLockService>();
        var sponsorReversal = serviceProvider.GetService<ISponsorReversalService>();

        var now = DateTime.UtcNow;
        var overdueHours = await systemConfig.GetIntAsync(SystemConfigKeys.OverdueCancelHours, 24, cancellationToken);
        var threshold = now.Subtract(TimeSpan.FromHours(Math.Max(1, overdueHours)));
        var batchSize = GetBatchSize();

        var overdueBookings = (await bookingRepository.GetOverdueDepositPaidAsync(threshold, cancellationToken))
            .Take(batchSize)
            .ToList();

        if (overdueBookings.Count == 0)
        {
            return;
        }

        var cancelledBookings = new List<Booking>();
        foreach (var booking in overdueBookings)
        {
            // Ổ khóa chung cho MỌI đường hủy booking (API + 2 job nền). Luồng tới sau thấy
            // đang có người xử lý thì đi ra, chờ lần quét sau — tránh ghi đè chéo làm hỏng dữ liệu cọc.
            var lockHandle = await lockService.AcquireLockAsync(
                $"booking:cancel:{booking.Id}", TimeSpan.FromSeconds(60), cancellationToken);
            if (lockHandle is null)
            {
                _logger.LogInformation("Booking {BookingId} đang được xử lý ở luồng khác; bỏ qua lần quét này.", booking.Id);
                continue;
            }

            try
            {
                var reloaded = await bookingRepository.GetByIdAsync(booking.Id, cancellationToken);
                if (reloaded is null || reloaded.Status != "DepositPaid")
                    continue;
                if (await disputeRepository.HasOpenDisputeForBookingAsync(reloaded.Id, cancellationToken))
                    continue;

                var pendingCheckIn = await bookingRepository.GetInspectionReportAsync(reloaded.Id, "CheckIn", cancellationToken);
                var hasSupport = await bookingRepository.HasOpenSupportAsync(reloaded.Id, cancellationToken);
                if (pendingCheckIn?.RequiresRevision == true || hasSupport)
                {
                    _logger.LogInformation("Deferred no-show cancellation for booking {BookingId}: check-in revision awaits assistance.", reloaded.Id);
                    continue;
                }

                var paidDeposit = await walletService.GetPaidDepositAmountAsync(reloaded.Id, cancellationToken);
                var pickupDelayed = await BookingReturnRules.WasPickupDelayedAsync(bookingRepository, reloaded, now, cancellationToken);
                // Chính sách hủy dùng chung: no-show là lỗi khách → theo chính sách ngày;
                // xe chuyến trước trả muộn là không phải lỗi khách → hoàn 100%.
                var quote = walletService.BuildAutoCancellationQuote(
                    reloaded, paidDeposit, now, customerFault: true, ownerFault: false, pickupDelayed: pickupDelayed);
                var reason = pickupDelayed
                    ? "Xe không sẵn sàng đúng giờ do chuyến trước trả muộn. Hủy và hoàn toàn bộ cọc, không phạt khách."
                    : $"Khách không thực hiện nhận xe sau hơn {overdueHours:0} giờ. Hệ thống tự động hủy booking quá hạn.";

                await disputeRepository.ExecuteInTransactionAsync(async ct =>
                {
                    await walletService.ApplyCancellationWalletSettlementAsync(reloaded, quote, now, ct,
                        pickupDelayed ? "PreviousBookingLateReturn" : "OverdueNoShow");
                    await contractService.CancelLiveForBookingAsync(reloaded.Id, reason, null, ct);

                    var previousStatus = reloaded.Status;
                    reloaded.Status = "Cancelled";
                    reloaded.CancelReason = reason;
                    reloaded.CancelledAt = now;
                    reloaded.UpdatedAt = now;
                    reloaded.CancellationSource = pickupDelayed ? "PreviousBookingLateReturn" : "OverdueNoShow";
                    if (!quote.HasPaidDeposit)
                        reloaded.CancellationPolicyTier = "UnpaidFree";
                    bookingRepository.Update(reloaded);

                    await bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
                    {
                        BookingId = reloaded.Id,
                        FromStatus = previousStatus,
                        ToStatus = "Cancelled",
                        ChangedBy = null,
                        Note = $"{reason} Hoàn cọc: {quote.RefundAmount:N0}đ; khấu trừ: {quote.ForfeitedAmount:N0}đ.",
                        CreatedAt = now
                    }, ct);

                    await auditLogRepository.AddAsync(new AuditLog
                    {
                        ActorId = null,
                        ActorRole = "System",
                        Action = "BookingAutoCancelled",
                        EntityType = nameof(Booking),
                        EntityId = reloaded.Id,
                        OldValue = JsonSerializer.Serialize(new { Status = previousStatus }),
                        NewValue = JsonSerializer.Serialize(new
                        {
                            reloaded.Status,
                            reloaded.CancelReason,
                            reloaded.CancellationSource,
                            reloaded.CancelledAt
                        }),
                        CreatedAt = now
                    }, ct);

                    await BookingCancellationFinalizer.FinalizeAsync(
                        bookingRepository, sponsorReversal, reloaded.Id, reason, ct);
                    await bookingRepository.SaveChangesAsync(ct);
                }, cancellationToken);
                // Phí nền tảng ghi sau commit, transaction riêng — lỗi ví nền tảng không thể làm mất việc hủy.
                await walletService.TrySettlePlatformFeeAsync(reloaded, now, cancellationToken);
                cancelledBookings.Add(reloaded);
            }
            // Một booking bị luồng khác ghi trước chỉ bỏ qua chính nó, KHÔNG làm sập cả batch 50 booking.
            catch (DbUpdateConcurrencyException)
            {
                _logger.LogInformation("Booking {BookingId} đã bị luồng khác thay đổi; bỏ qua.", booking.Id);
            }
            finally
            {
                await lockService.ReleaseLockAsync(lockHandle, cancellationToken);
            }
        }

        foreach (var booking in cancelledBookings)
        {
            await NotifyBookingAutoRejectedAsync(notificationService, booking, booking.CustomerId, "customer", cancellationToken);
            if (booking.OwnerId != booking.CustomerId)
                await NotifyBookingAutoRejectedAsync(notificationService, booking, booking.OwnerId, "owner", cancellationToken);
        }

        _logger.LogInformation("Auto-cancelled {Count} overdue deposit-paid booking(s) after pickup deadline.", cancelledBookings.Count);
    }

    private async Task AutoReleaseCompletedEscrowAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var bookingService = serviceProvider.GetRequiredService<IBookingService>();
        var releasedCount = await bookingService.AutoReleaseCompletedEscrowAsync(DefaultBatchSize, cancellationToken);
        if (releasedCount > 0)
            _logger.LogInformation("Released escrow for {Count} completed booking(s) after the 48h dispute window.", releasedCount);
    }

    private async Task AutoConfirmCustomerCheckoutAsync(
        IServiceProvider serviceProvider,
        ISystemConfigService systemConfig,
        CancellationToken cancellationToken)
    {
        if (!await systemConfig.GetBoolAsync(SystemConfigKeys.CheckoutCustomerAutoConfirmEnabled, true, cancellationToken))
        {
            return;
        }

        var bookingService = serviceProvider.GetRequiredService<IBookingService>();
        var confirmedCount = await bookingService.AutoConfirmCustomerCheckoutAsync(DefaultBatchSize, cancellationToken);
        if (confirmedCount > 0)
            _logger.LogInformation("Auto-confirmed customer checkout for {Count} returning booking(s).", confirmedCount);
    }

    private async Task AutoConfirmOwnerReceiptAsync(
        IServiceProvider serviceProvider,
        ISystemConfigService systemConfig,
        CancellationToken cancellationToken)
    {
        if (!await systemConfig.GetBoolAsync(SystemConfigKeys.CheckoutAutoConfirmEnabled, true, cancellationToken))
        {
            return;
        }

        var bookingService = serviceProvider.GetRequiredService<IBookingService>();
        var confirmedCount = await bookingService.AutoConfirmOwnerReceiptAsync(DefaultBatchSize, cancellationToken);
        if (confirmedCount > 0)
            _logger.LogInformation("Auto-confirmed owner receipt for {Count} returned booking(s).", confirmedCount);
    }

    /// <summary>
    /// Đối soát phí nền tảng: quét booking đã quyết toán escrow nhưng phí chưa ghi vào ví sàn
    /// (ví nền tảng sai cấu hình lúc quyết toán, job chết giữa chừng...) và thu lại.
    /// Lỗi thu phí chỉ log — không bao giờ làm job chính fail.
    /// </summary>
    private async Task CollectPendingPlatformFeesAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var walletService = serviceProvider.GetRequiredService<IBookingWalletService>();
        try
        {
            var collected = await walletService.CollectPendingPlatformFeesAsync(GetBatchSize(), cancellationToken);
            if (collected > 0)
                _logger.LogInformation("Collected pending platform fee for {Count} booking(s).", collected);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Pending platform fee sweep failed; will retry on next run.");
        }
    }

    private async Task NotifyBookingAutoRejectedAsync(
        INotificationService notificationService,
        Booking booking,
        long userId,
        string roleTarget,
        CancellationToken cancellationToken)
    {
        try
        {
            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = userId,
                Type = "Booking",
                Title = booking.Status == "Rejected"
                    ? "Booking đã tự động bị từ chối"
                    : "Booking đã tự động bị hủy",
                Body = $"{booking.BookingCode}: {booking.CancelReason}",
                DataJson = JsonSerializer.Serialize(new
                {
                    bookingId = booking.Id,
                    bookingCode = booking.BookingCode,
                    vehicleId = booking.VehicleId,
                    status = booking.Status,
                    roleTarget,
                    targetPath = roleTarget == "owner"
                        ? $"/owner/bookings/{booking.Id}"
                        : $"/customer/bookings/{booking.Id}",
                    action = booking.Status == "Rejected" ? "BookingAutoRejected" : "BookingAutoCancelled"
                }),
                Channel = "InApp",
                DeduplicationKey = $"booking:{booking.Id}:{booking.Status}:{roleTarget}"
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Failed to send auto-reject notification for booking {BookingId} to user {UserId}.", booking.Id, userId);
        }
    }

    private async Task<TimeSpan> GetPendingTimeoutAsync(ISystemConfigService systemConfig, CancellationToken cancellationToken)
    {
        var hours = await systemConfig.GetIntAsync(SystemConfigKeys.AutoCancelHours, (int)DefaultPendingTimeout.TotalHours, cancellationToken);
        return TimeSpan.FromHours(Math.Max(1, hours));
    }

    private int GetBatchSize()
        => GetPositiveInt("BOOKING_AUTO_CANCEL_BATCH_SIZE", "BookingAutoCancel:BatchSize") ?? DefaultBatchSize;

    private int? GetPositiveInt(string environmentKey, string configurationKey)
    {
        var value = _configuration[environmentKey] ?? _configuration[configurationKey];
        return int.TryParse(value, out var parsed) && parsed > 0 ? parsed : null;
    }

    private bool GetBool(string environmentKey, string configurationKey, bool fallback)
    {
        var value = _configuration[environmentKey] ?? _configuration[configurationKey];
        return bool.TryParse(value, out var parsed) ? parsed : fallback;
    }
}
