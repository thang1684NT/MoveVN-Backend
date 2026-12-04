using System.Text.Json;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.SupportTickets.DTOs;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Api.Services;

public partial class BookingAutoCancelJob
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
            await NotifyLateReturnRiskAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await AutoCancelOverdueBookingsAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await AutoReleaseCompletedEscrowAsync(scope.ServiceProvider, cancellationToken);
            await AutoConfirmCustomerCheckoutAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await AutoConfirmOwnerReceiptAsync(scope.ServiceProvider, systemConfig, cancellationToken);
            await CollectPendingPlatformFeesAsync(scope.ServiceProvider, cancellationToken);
            await NotifyRestrictedBookingsAsync(scope.ServiceProvider, cancellationToken);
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
            .ToList();

        if (expiredBookings.Count == 0) return;

        var cancelledBookings = new List<Booking>();
        var batchSize = GetBatchSize();
        foreach (var booking in expiredBookings)
        {
            if (cancelledBookings.Count >= batchSize) break;
            const string reason = "Khách hàng không thanh toán tiền cọc đúng hạn. Hệ thống tự động hủy booking.";
            var reloaded = await bookingRepository.GetByIdAsync(booking.Id, cancellationToken);
            if (reloaded is null || reloaded.Status != "Approved")
                continue;

            if (await bookingRepository.GetRestrictionAsync(reloaded, cancellationToken) != BookingRestriction.None)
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
            .ToList();

        if (expiredBookings.Count == 0)
        {
            return;
        }

        var rejectedBookings = new List<Booking>();
        foreach (var booking in expiredBookings)
        {
            if (rejectedBookings.Count >= batchSize) break;
            var reloaded = await bookingRepository.GetByIdAsync(booking.Id, cancellationToken);
            if (reloaded is null || reloaded.Status != "Pending" || reloaded.CreatedAt >= threshold)
                continue;

            if (await bookingRepository.GetRestrictionAsync(reloaded, cancellationToken) != BookingRestriction.None)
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
        var promoRepository = serviceProvider.GetService<IPromotionRepository>();

        var now = DateTime.UtcNow;
        var overdueHours = await systemConfig.GetIntAsync(SystemConfigKeys.OverdueCancelHours, 24, cancellationToken);
        var threshold = now.Subtract(TimeSpan.FromHours(Math.Max(1, overdueHours)));
        var batchSize = GetBatchSize();

        var overdueBookings = (await bookingRepository.GetOverdueDepositPaidAsync(threshold, cancellationToken))
            .ToList();

        if (overdueBookings.Count == 0)
        {
            return;
        }

        var cancelledBookings = new List<Booking>();
        foreach (var booking in overdueBookings)
        {
            if (cancelledBookings.Count >= batchSize) break;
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
                if (await bookingRepository.GetRestrictionAsync(reloaded, cancellationToken) != BookingRestriction.None)
                    continue;
                if (await disputeRepository.HasOpenDisputeForBookingAsync(reloaded.Id, cancellationToken))
                    continue;

                // Gói B: khách đã chấp nhận chờ và xe vẫn đang bị chuyến trước giữ → giữ booking.
                // Khi chuyến trước trả xe, hệ thống tự bù giờ; nếu sau đó khách vẫn không check-in
                // thì lần quét sau (xe đã về) sẽ hủy theo luật no-show như bình thường.
                if (reloaded.LatePickupAcceptedAt is not null
                    && await BookingReturnRules.IsVehicleStillHeldByPreviousAsync(bookingRepository, reloaded, cancellationToken))
                {
                    _logger.LogInformation("Booking {BookingId} đang chờ xe chuyến trước (khách đã chấp nhận chờ); bỏ qua lần quét này.", reloaded.Id);
                    continue;
                }

                // Sau khi hệ thống bù giờ (xe chuyến trước đã về), cho khách một cửa sổ
                // check-in mới tính từ lúc bù thay vì hủy ngay theo ngưỡng no-show gốc.
                var compensatedWindowHours = await systemConfig.GetIntAsync(
                    SystemConfigKeys.LatePickupCompensatedCheckInWindowHours, 24, cancellationToken);
                if (reloaded.LatePickupCompensatedAt is not null
                    && now < reloaded.LatePickupCompensatedAt.Value.AddHours(Math.Max(1, compensatedWindowHours)))
                {
                    _logger.LogInformation("Booking {BookingId} đã được bù giờ trả muộn; giữ chờ khách check-in trong cửa sổ bù giờ.", reloaded.Id);
                    continue;
                }

                var pendingCheckIn = await bookingRepository.GetInspectionReportAsync(reloaded.Id, "CheckIn", cancellationToken);
                var hasSupport = await bookingRepository.HasOpenSupportAsync(reloaded.Id, cancellationToken);
                if (pendingCheckIn?.RequiresRevision == true || hasSupport)
                {
                    _logger.LogInformation("Deferred no-show cancellation for booking {BookingId}: check-in revision awaits assistance.", reloaded.Id);
                    continue;
                }

                // Gia hạn đang chờ ký chưa hiệu lực: hủy trước để hoàn 100% cọc bổ sung,
                // quote hủy tự động tính trên số liệu hợp đồng gốc.
                await contractService.CancelPendingExtensionForBookingAsync(reloaded.Id,
                    "Booking bị hủy tự động khi gia hạn chưa ký; hoàn cọc bổ sung và khôi phục hợp đồng gốc.", cancellationToken);
                var paidDeposit = await walletService.GetPaidDepositAmountAsync(reloaded.Id, cancellationToken);
                // Booking đã được bù giờ do chuyến trước trả muộn mà khách vẫn không check-in
                // trong cửa sổ đã thông báo: lỗi thuộc về khách → hủy theo chính sách no-show
                // thường (có phạt), không hoàn 100% và không cấp voucher bù trừ.
                var wasCompensated = reloaded.LatePickupCompensatedAt is not null;
                var pickupDelayed = !wasCompensated
                    && await BookingReturnRules.WasPickupDelayedAsync(bookingRepository, reloaded, now, cancellationToken);
                // Chính sách hủy dùng chung: no-show là lỗi khách → theo chính sách ngày;
                // xe chuyến trước trả muộn là không phải lỗi khách → hoàn 100%.
                var quote = walletService.BuildAutoCancellationQuote(
                    reloaded, paidDeposit, now, customerFault: true, ownerFault: false, pickupDelayed: pickupDelayed);
                var reason = pickupDelayed
                    ? "Xe không sẵn sàng đúng giờ do chuyến trước trả muộn. Hủy và hoàn toàn bộ cọc, không phạt khách."
                    : wasCompensated
                        ? "Khách không đến nhận xe trong cửa sổ check-in sau khi hệ thống đã bù giờ do chuyến trước trả muộn. Hệ thống tự động hủy booking theo chính sách no-show."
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
                if (pickupDelayed && promoRepository is not null)
                {
                    // Gói B: voucher đặt lại cho khách, chi phí chia đôi sàn/chủ xe.
                    await LateReturnCompensation.TryIssueRebookVoucherAsync(
                        promoRepository, systemConfig, notificationService, _logger, reloaded, now, cancellationToken);
                }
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

    /// <summary>
    /// Gói A: cảnh báo sớm cho khách B và chủ xe khi chuyến trước của xe đang quá hạn trả
    /// trong cửa sổ trước giờ nhận xe (LateReturnRiskNotifyHours, mặc định 24h). Khách có
    /// thể chấp nhận chờ (tự bù giờ); tới giờ nhận mà xe chưa sẵn sàng thì hủy miễn phí hoàn 100% cọc.
    /// Mỗi người chỉ nhận 1 lần.
    /// </summary>
    internal async Task NotifyLateReturnRiskAsync(
        IServiceProvider serviceProvider,
        ISystemConfigService systemConfig,
        CancellationToken cancellationToken)
    {
        var bookingRepository = serviceProvider.GetRequiredService<IBookingRepository>();
        var notificationService = serviceProvider.GetRequiredService<INotificationService>();
        var now = DateTime.UtcNow;
        var windowHours = await systemConfig.GetIntAsync(SystemConfigKeys.LateReturnRiskNotifyHours, 24, cancellationToken);
        var windowEnd = now.AddHours(Math.Max(1, windowHours));

        var upcoming = (await bookingRepository.FindAsync(
            b => (b.Status == "Approved" || b.Status == "DepositPaid")
                && b.StartDate >= now && b.StartDate <= windowEnd,
            cancellationToken))
            .Take(GetBatchSize())
            .ToList();

        var warned = 0;
        foreach (var next in upcoming)
        {
            var previous = (await bookingRepository.FindAsync(
                b => b.VehicleId == next.VehicleId && b.Id != next.Id && b.StartDate < next.StartDate
                    && (b.Status == "InProgress" || b.Status == "Returning"),
                cancellationToken))
                .OrderByDescending(b => b.StartDate)
                .FirstOrDefault();
            if (previous is null) continue;

            var report = await bookingRepository.GetInspectionReportAsync(previous.Id, "CheckOut", cancellationToken);
            var atRisk = report is null
                ? now > previous.EndDate
                : RentalAvailabilityRules.ReadyAt(report.ActualReturnAt ?? report.CreatedAt) > next.StartDate;
            if (!atRisk) continue;

            if (report is null)
            {
                // Nhắc chính chuyến quá hạn trả để khách/chủ xe biết sắp bị phí trả muộn,
                // và leo thang mở phiếu hỗ trợ khi quá hạn kéo dài.
                await NotifyLateReturnReminderAsync(notificationService, previous, cancellationToken);
                await EscalateOverdueReturnAsync(serviceProvider, systemConfig, bookingRepository, previous, now, cancellationToken);
            }

            await NotifyLateReturnRiskAsync(notificationService, next, next.CustomerId, "customer", previous.Id, cancellationToken);
            if (next.OwnerId != next.CustomerId)
                await NotifyLateReturnRiskAsync(notificationService, next, next.OwnerId, "owner", previous.Id, cancellationToken);
            warned++;
        }

        if (warned > 0)
            _logger.LogInformation("Sent late-return risk warnings for {Count} upcoming booking(s).", warned);
    }

    private async Task NotifyLateReturnRiskAsync(
        INotificationService notificationService,
        Booking next,
        long userId,
        string roleTarget,
        long previousBookingId,
        CancellationToken cancellationToken)
    {
        try
        {
            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = userId,
                Type = "Booking",
                Title = "Cảnh báo: xe có thể được trả muộn",
                Body = $"{next.BookingCode}: Chuyến trước của xe đang quá hạn trả. Bạn có thể chấp nhận chờ (hệ thống tự bù giờ thuê) hoặc chờ tới giờ nhận xe; nếu tới giờ nhận mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.",
                DataJson = JsonSerializer.Serialize(new
                {
                    bookingId = next.Id,
                    bookingCode = next.BookingCode,
                    vehicleId = next.VehicleId,
                    previousBookingId,
                    roleTarget,
                    targetPath = roleTarget == "owner"
                        ? $"/owner/bookings/{next.Id}"
                        : $"/customer/bookings/{next.Id}",
                    action = "LateReturnRisk"
                }),
                Channel = "InApp",
                DeduplicationKey = $"booking:{next.Id}:late-return-risk:{userId}"
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Failed to send late-return risk notification for booking {BookingId} to user {UserId}.", next.Id, userId);
        }
    }

    private async Task NotifyLateReturnReminderAsync(
        INotificationService notificationService,
        Booking previous,
        CancellationToken cancellationToken)
    {
        foreach (var (userId, roleTarget) in new[]
        {
            (previous.CustomerId, "customer"),
            (previous.OwnerId, "owner"),
        })
        {
            try
            {
                await notificationService.CreateAsync(new CreateNotificationRequest
                {
                    UserId = userId,
                    Type = "Booking",
                    Title = "Xe đã quá giờ trả",
                    Body = $"{previous.BookingCode}: Chuyến thuê đã quá giờ trả dự kiến; phí trả muộn có thể được áp dụng. Vui lòng hoàn tất bàn giao xe sớm nhất có thể.",
                    DataJson = JsonSerializer.Serialize(new
                    {
                        bookingId = previous.Id,
                        bookingCode = previous.BookingCode,
                        roleTarget,
                        targetPath = roleTarget == "owner"
                            ? $"/owner/bookings/{previous.Id}"
                            : $"/customer/bookings/{previous.Id}",
                        action = "LateReturnReminder"
                    }),
                    Channel = "InApp",
                    DeduplicationKey = $"booking:{previous.Id}:late-return-reminder:{userId}"
                }, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                _logger.LogWarning(exception, "Failed to send late-return reminder for booking {BookingId} to user {UserId}.", previous.Id, userId);
            }
        }
    }

    private async Task EscalateOverdueReturnAsync(
        IServiceProvider serviceProvider,
        ISystemConfigService systemConfig,
        IBookingRepository bookingRepository,
        Booking previous,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var escalationHours = await systemConfig.GetIntAsync(
            SystemConfigKeys.LateReturnEscalationHours, 48, cancellationToken);
        if ((now - previous.EndDate).TotalHours < Math.Max(1, escalationHours))
            return;
        var supportService = serviceProvider.GetService<ISupportTicketService>();
        if (supportService is null)
            return;
        if (await bookingRepository.HasOpenSupportAsync(previous.Id, cancellationToken))
            return;
        try
        {
            await supportService.CreateAsync(new CreateSupportTicketRequest
            {
                BookingId = previous.Id,
                Category = "LateReturn",
                Subject = $"Xe quá hạn trả trên {(int)(now - previous.EndDate).TotalHours} giờ chưa có biên bản bàn giao",
                Message = $"Booking {previous.BookingCode} đã quá giờ trả dự kiến ({previous.EndDate:dd/MM/yyyy HH:mm} UTC) " +
                          "nhưng chưa có biên bản trả xe. Hệ thống tự động mở phiếu để hỗ trợ xử lý tình huống trả xe trễ kéo dài.",
                Priority = "High"
            }, previous.CustomerId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Failed to auto-open support ticket for overdue return of booking {BookingId}.", previous.Id);
        }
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
