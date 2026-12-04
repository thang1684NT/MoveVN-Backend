using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

public class ContractLifecycleBackgroundService : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan DefaultScanInterval = TimeSpan.FromMinutes(60);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ContractLifecycleBackgroundService> _logger;

    public ContractLifecycleBackgroundService(IServiceScopeFactory scopeFactory, ILogger<ContractLifecycleBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunSafelyAsync(stoppingToken);

            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(await GetScanIntervalAsync(stoppingToken), stoppingToken);
                await RunSafelyAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown.
        }
    }

    private async Task RunSafelyAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var config = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
            if (!await config.GetBoolAsync(SystemConfigKeys.ContractLifecycleEnabled, true, cancellationToken))
            {
                return;
            }

            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var bookingRepository = scope.ServiceProvider.GetRequiredService<IBookingRepository>();
            var contractService = scope.ServiceProvider.GetRequiredService<IContractService>();
            var walletService = scope.ServiceProvider.GetRequiredService<IBookingWalletService>();
            var disputeRepository = scope.ServiceProvider.GetRequiredService<IDisputeRepository>();
            var auditLogRepository = scope.ServiceProvider.GetRequiredService<IAuditLogRepository>();
            var lockService = scope.ServiceProvider.GetRequiredService<IRedisLockService>();
            var sponsorReversal = scope.ServiceProvider.GetService<MoveVN.Application.Modules.Promotions.Services.ISponsorReversalService>();
            var promoRepository = scope.ServiceProvider.GetService<IPromotionRepository>();
            var now = DateTime.UtcNow;

            // Keep the contract signable through the same short pickup/payment grace period.
            var signingGraceMinutes = await config.GetIntAsync(SystemConfigKeys.BookingPickupGraceMinutes, 60, cancellationToken);
            var overdueBookingIds = await MarkOverdueContractsAsync(dbContext, now, cancellationToken, signingGraceMinutes, bookingRepository);
            if (overdueBookingIds.Count > 0)
            {
                // Tránh trap state: hợp đồng quá hạn không thể ký được nữa, nếu không tự hủy
                // thì booking vẫn giữ trạng thái Approved/DepositPaid và khóa xe vô thời hạn.
                await AutoCancelOverdueContractBookingsAsync(
                    dbContext,
                    bookingRepository,
                    contractService,
                    walletService,
                    disputeRepository,
                    auditLogRepository,
                    notificationService,
                    lockService,
                    sponsorReversal,
                    config,
                    promoRepository,
                    overdueBookingIds,
                    now,
                    cancellationToken);
            }

            await AutoExpireUnsignedExtensionsAsync(dbContext, contractService, config, now, cancellationToken);

            await SendSignRemindersAsync(dbContext, notificationService, config, now, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Contract lifecycle job failed.");
        }
    }

    internal async Task<List<(long BookingId, string OwnerSignStatus, string CustomerSignStatus)>> MarkOverdueContractsAsync(
        AppDbContext dbContext,
        DateTime now,
        CancellationToken cancellationToken,
        int signingGraceMinutes = 0, IBookingRepository? bookingRepository = null)
    {
        var candidateIds = await dbContext.Contracts
            .Where(contract => contract.Status == ContractStatus.PendingSigning)
            .Join(
                dbContext.Bookings,
                contract => contract.BookingId,
                booking => booking.Id,
                (contract, booking) => new { contract.Id, contract.BookingId, contract.ContractNumber, booking.StartDate })
            .Where(row => row.StartDate.AddMinutes(Math.Max(0, signingGraceMinutes)) <= now)
            .Select(row => row.Id)
            .ToListAsync(cancellationToken);

        var overdueContracts = new List<Contract>();
        foreach (var id in candidateIds)
        {
            var contract = await dbContext.Contracts.FirstAsync(c => c.Id == id, cancellationToken);
            if (bookingRepository != null)
            {
                var booking = await bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken);
                if (booking != null && booking.BeforeHandover()
                    && await bookingRepository.GetRestrictionAsync(booking, cancellationToken) != BookingRestriction.None)
                    continue;
            }
            var hasSupersededSibling = await dbContext.Contracts.AnyAsync(c =>
                c.BookingId == contract.BookingId
                && c.ContractNumber == contract.ContractNumber
                && c.Status == ContractStatus.Superseded,
                cancellationToken);
            if (hasSupersededSibling)
            {
                continue;
            }

            if (contract.Status == ContractStatus.PendingSigning)
            {
                contract.Status = ContractStatus.Overdue;
                contract.UpdatedAt = now;
                overdueContracts.Add(contract);
            }
        }

        if (overdueContracts.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Marked {Count} contract(s) as Overdue.", overdueContracts.Count);
        }

        return overdueContracts
            .Select(contract => (
                contract.BookingId,
                contract.OwnerSignStatus,
                contract.CustomerSignStatus))
            .Distinct()
            .ToList();
    }

    private async Task AutoCancelOverdueContractBookingsAsync(
        AppDbContext dbContext,
        IBookingRepository bookingRepository,
        IContractService contractService,
        IBookingWalletService walletService,
        IDisputeRepository disputeRepository,
        IAuditLogRepository auditLogRepository,
        INotificationService notificationService,
        IRedisLockService lockService,
        MoveVN.Application.Modules.Promotions.Services.ISponsorReversalService? sponsorReversal,
        ISystemConfigService systemConfig,
        IPromotionRepository? promoRepository,
        IReadOnlyCollection<(long BookingId, string OwnerSignStatus, string CustomerSignStatus)> overdueContracts,
        DateTime now,
        CancellationToken cancellationToken)
    {
        const string ownerFaultReason = "Chủ xe chưa ký hợp đồng trước thời điểm nhận xe trong khi khách đã ký. " +
                                        "Hệ thống tự động hủy booking, hoàn 100% tiền cọc cho khách và trừ điểm uy tín của chủ xe.";
        const string customerFaultReason = "Khách hàng chưa ký hợp đồng trước thời điểm nhận xe. " +
                                           "Hệ thống tự động hủy booking; tiền cọc bị khấu trừ theo chính sách hủy.";

        var cancelledBookings = new List<Booking>();
        foreach (var overdue in overdueContracts)
        {
            // Ổ khóa chung với mọi đường hủy khác (API + job no-show) để hai job không ghi đè chéo.
            var lockHandle = await lockService.AcquireLockAsync(
                $"booking:cancel:{overdue.BookingId}", TimeSpan.FromSeconds(60), cancellationToken);
            if (lockHandle is null)
            {
                _logger.LogInformation("Booking {BookingId} đang được xử lý ở luồng khác; bỏ qua lần quét này.", overdue.BookingId);
                continue;
            }

            try
            {
                var booking = await bookingRepository.GetByIdAsync(overdue.BookingId, cancellationToken);
                if (booking is null)
                    continue;
                if (await bookingRepository.GetRestrictionAsync(booking, cancellationToken) != BookingRestriction.None)
                    continue;
                if (booking.Status != "DepositPaid" && booking.Status != "Approved")
                    continue;
                if (await disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
                    continue;

                // Gói B: khách đã chấp nhận chờ và xe vẫn bị chuyến trước giữ (chưa có biên bản CheckOut)
                // → giữ booking; khi xe về, bù giờ được áp dụng lúc tạo CheckOut của chuyến trước.
                if (booking.LatePickupAcceptedAt is not null
                    && await BookingReturnRules.IsVehicleStillHeldByPreviousAsync(bookingRepository, booking, cancellationToken))
                {
                    _logger.LogInformation("Booking {BookingId} đang chờ xe chuyến trước (khách đã chấp nhận chờ); bỏ qua lần quét này.", booking.Id);
                    continue;
                }

                // Lỗi thuộc về chủ xe: khách đã ký nhưng chủ xe chưa ký → HOÀN 100% tiền cọc + trừ điểm uy tín chủ xe.
                // Lỗi thuộc về khách: khách chưa ký (kể cả khi chủ xe cũng chưa ký) → bỏ tiền cọc theo chính sách hủy.
                var ownerFault = overdue.CustomerSignStatus == ContractSignStatus.Signed
                    && overdue.OwnerSignStatus != ContractSignStatus.Signed;
                var pickupDelayed = await BookingReturnRules.WasPickupDelayedAsync(bookingRepository, booking, now, cancellationToken);

                // Gia hạn đang chờ ký chưa hiệu lực: hủy trước để hoàn 100% cọc bổ sung,
                // quote hủy tính trên số liệu hợp đồng gốc.
                await contractService.CancelPendingExtensionForBookingAsync(booking.Id,
                    "Booking bị hủy do quá hạn ký hợp đồng khi gia hạn chưa ký; hoàn cọc bổ sung và khôi phục hợp đồng gốc.", cancellationToken);
                var paidDeposit = await walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
                var reason = pickupDelayed ? "Xe chưa sẵn sàng do chuyến trước trả muộn: hoàn toàn bộ cọc, không phạt khách." : ownerFault ? ownerFaultReason : customerFaultReason;
                // Chính sách hủy dùng CHUNG với job no-show (BuildAutoCancellationQuote) để hai job
                // không bao giờ ra hai kết luận trái ngược cho cùng một booking.
                var quote = walletService.BuildAutoCancellationQuote(
                    booking, paidDeposit, now,
                    customerFault: !ownerFault,
                    ownerFault: ownerFault,
                    pickupDelayed: pickupDelayed);
                var previousStatus = booking.Status;

                await disputeRepository.ExecuteInTransactionAsync(async ct =>
                {
                    await walletService.ApplyCancellationWalletSettlementAsync(
                        booking, quote, now, ct, cancellationSource: pickupDelayed ? "PreviousBookingLateReturn" : "ContractOverdue");
                    await contractService.CancelLiveForBookingAsync(booking.Id, reason, null, ct);

                    booking.Status = "Cancelled";
                    booking.CancelReason = reason;
                    booking.CancelledAt = now;
                    booking.UpdatedAt = now;
                    booking.CancellationSource = pickupDelayed ? "PreviousBookingLateReturn" : "ContractOverdue";
                    booking.CancellationPolicyTier = ownerFault || pickupDelayed
                        ? quote.HasPaidDeposit ? "ContractOverdueFullRefund" : "UnpaidFree"
                        : quote.HasPaidDeposit ? "ContractOverdueCustomerForfeit" : "UnpaidFree";
                    bookingRepository.Update(booking);

                    await bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
                    {
                        BookingId = booking.Id,
                        FromStatus = previousStatus,
                        ToStatus = "Cancelled",
                        ChangedBy = null,
                        Note = $"{reason} Hoàn cọc: {quote.RefundAmount:N0}đ; khấu trừ: {quote.ForfeitedAmount:N0}đ.",
                        CreatedAt = now
                    }, ct);

                    if (ownerFault)
                    {
                        await bookingRepository.BumpTrustPenaltyAsync(booking.OwnerId, 1, ct);
                    }

                    await auditLogRepository.AddAsync(new AuditLog
                    {
                        ActorId = null,
                        ActorRole = "System",
                        Action = "BookingAutoCancelled",
                        EntityType = nameof(Booking),
                        EntityId = booking.Id,
                        OldValue = JsonSerializer.Serialize(new { Status = previousStatus }),
                        NewValue = JsonSerializer.Serialize(new
                        {
                            booking.Status,
                            booking.CancelReason,
                            booking.CancellationSource,
                            booking.CancelledAt
                        }),
                        CreatedAt = now
                    }, ct);

                    await BookingCancellationFinalizer.FinalizeAsync(
                        bookingRepository, sponsorReversal, booking.Id, reason, ct);
                    await dbContext.SaveChangesAsync(ct);
                }, cancellationToken);

                // Phí nền tảng ghi sau commit, transaction riêng — lỗi ví nền tảng không thể làm mất việc hủy.
                await walletService.TrySettlePlatformFeeAsync(booking, now, cancellationToken);

                // Gói B: tự phát voucher giảm giá (50/50 sàn & chủ xe) cho khách đặt lại khi hủy do chuyến trước trả muộn.
                if (pickupDelayed && promoRepository is not null)
                {
                    await LateReturnCompensation.TryIssueRebookVoucherAsync(
                        promoRepository, systemConfig, notificationService, _logger, booking, now, cancellationToken);
                }

                cancelledBookings.Add(booking);
            }
            catch (DbUpdateConcurrencyException)
            {
                _logger.LogInformation("Booking {BookingId} đã bị luồng khác thay đổi; bỏ qua.", overdue.BookingId);
            }
            finally
            {
                await lockService.ReleaseLockAsync(lockHandle, cancellationToken);
            }
        }

        foreach (var booking in cancelledBookings)
        {
            await NotifyOverdueContractCancelledAsync(notificationService, booking, booking.CustomerId, "customer", cancellationToken);
            if (booking.OwnerId != booking.CustomerId)
                await NotifyOverdueContractCancelledAsync(notificationService, booking, booking.OwnerId, "owner", cancellationToken);
        }

        if (cancelledBookings.Count > 0)
        {
            _logger.LogInformation(
                "Auto-cancelled {Count} booking(s) whose contracts remained unsigned beyond the signing grace period.",
                cancelledBookings.Count);
        }
    }

    /// <summary>
    /// Hết thời hạn ký hợp đồng gia hạn: hủy bản gia hạn còn PendingSigning (không ký đủ, không còn
    /// hạn thanh toán cọc bổ sung), trả hợp đồng trước (Superseded) về Active và khôi phục booking.
    /// Tránh trạng thái kẹt: bản gia hạn nằm mãi ở PendingSigning và bản cũ nằm mãi ở Superseded.
    /// </summary>
    internal async Task AutoExpireUnsignedExtensionsAsync(
        AppDbContext dbContext,
        IContractService contractService,
        ISystemConfigService config,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var extSignWindowHours = await config.GetIntAsync(SystemConfigKeys.ExtSignWindowHours, 48, cancellationToken);
        var windowDeadline = now.AddHours(-Math.Max(1, extSignWindowHours));

        var pendingExtensions = await dbContext.Contracts
            .AsNoTracking()
            .Where(contract => contract.Status == ContractStatus.PendingSigning)
            .Join(
                dbContext.Bookings.AsNoTracking(),
                contract => contract.BookingId,
                booking => booking.Id,
                (contract, booking) => new { contract, booking })
            // Chỉ xét bản gia hạn: có bản cũ hơn cùng số hợp đồng đang Superseded.
            .Where(row => dbContext.Contracts.Any(c =>
                c.BookingId == row.contract.BookingId
                && c.ContractNumber == row.contract.ContractNumber
                && c.Status == ContractStatus.Superseded))
            .OrderBy(row => row.contract.SentAt ?? row.contract.CreatedAt)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        var expired = new List<Contract>();
        foreach (var row in pendingExtensions)
        {
            var sentAt = row.contract.SentAt ?? row.contract.CreatedAt;
            if (sentAt > windowDeadline)
                continue;
            // Nếu còn hạn thanh toán cọc bổ sung trong tương lai thì chờ hết hạn thanh toán trước
            // (AutoCancelExpiredExtensionTopUpsAsync xử lý), tránh huy nhầm khi khách chưa kịp pay.
            if (row.booking.PaymentDueAt.HasValue && row.booking.PaymentDueAt.Value > now)
                continue;

            if (await contractService.CancelPendingExtensionAsync(
                    row.contract.Id,
                    $"Quá hạn ký hợp đồng gia hạn {row.contract.ContractNumber} (v{row.contract.Version}). Hệ thống tự động hủy gia hạn và khôi phục hợp đồng trước.",
                    cancellationToken))
            {
                expired.Add(row.contract);
            }
        }

        if (expired.Count > 0)
        {
            _logger.LogInformation("Auto-cancelled {Count} unsigned extension contract(s) after the signing window.", expired.Count);
        }
    }

    private async Task SendSignRemindersAsync(
        AppDbContext dbContext,
        INotificationService notificationService,
        ISystemConfigService config,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var reminderHours = await config.GetIntAsync(SystemConfigKeys.ContractSignReminderHours, 24, cancellationToken);
        var windowEnd = now.AddHours(Math.Max(1, reminderHours));

        var contracts = await dbContext.Contracts
            .AsNoTracking()
            .Where(contract => contract.Status == ContractStatus.PendingSigning)
            .Join(
                dbContext.Bookings.AsNoTracking(),
                contract => contract.BookingId,
                booking => booking.Id,
                (contract, booking) => new { contract, booking })
            .Where(row => row.booking.StartDate >= now && row.booking.StartDate <= windowEnd)
            .OrderBy(row => row.booking.StartDate)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var row in contracts)
        {
            if (row.contract.OwnerSignStatus == ContractSignStatus.Signed
                && row.contract.CustomerSignStatus == ContractSignStatus.Signed)
            {
                continue;
            }

            await NotifyParticipantsAsync(
                dbContext,
                notificationService,
                row.contract,
                row.booking,
                "ContractSignReminder",
                row.booking.StartDate,
                "Hợp đồng chưa được ký",
                $"{row.contract.ContractNumber} (phiên bản {row.contract.Version}): Hợp đồng trên booking {row.booking.BookingCode} chưa được ký đầy đủ. Vui lòng ký trước lúc {FormatLocalTime(row.booking.StartDate)}.",
                cancellationToken);
        }
    }

    private async Task NotifyParticipantsAsync(
        AppDbContext dbContext,
        INotificationService notificationService,
        Contract contract,
        Booking booking,
        string reminderType,
        DateTime scheduledTime,
        string title,
        string body,
        CancellationToken cancellationToken)
    {
        var participants = new[]
        {
            new
            {
                UserId = contract.OwnerId,
                RoleTarget = "owner",
                TargetPath = $"/owner/bookings/{booking.Id}"
            },
            new
            {
                UserId = contract.CustomerId,
                RoleTarget = "customer",
                TargetPath = $"/customer/bookings/{booking.Id}"
            }
        }
        .Where(x => x.UserId > 0)
        .GroupBy(x => x.UserId)
        .Select(x => x.First())
        .ToList();

        foreach (var participant in participants)
        {
            var dedupeKey = $"contract:{contract.Id}:{reminderType}:{scheduledTime:yyyyMMddHHmm}:{participant.UserId}";
            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = participant.UserId,
                Type = "ContractReminder",
                Title = title,
                Body = body,
                DataJson = JsonSerializer.Serialize(new
                {
                    contractId = contract.Id,
                    contractNumber = contract.ContractNumber,
                    bookingId = booking.Id,
                    bookingCode = booking.BookingCode,
                    reminderType,
                    scheduledTime,
                    roleTarget = participant.RoleTarget,
                    targetPath = participant.TargetPath,
                    dedupeKey,
                    action = "ContractSignReminder"
                }),
                Channel = "InApp",
                DeduplicationKey = dedupeKey
            }, cancellationToken);
        }
    }

    private async Task NotifyOverdueContractCancelledAsync(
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
                Title = "Booking đã tự động bị hủy do chưa ký hợp đồng",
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
                    action = "BookingAutoCancelled"
                }),
                Channel = "InApp",
                DeduplicationKey = $"booking:{booking.Id}:{booking.Status}:{roleTarget}:contract-overdue"
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(
                exception,
                "Failed to notify user {UserId} about overdue-contract auto-cancel of booking {BookingId}.",
                userId,
                booking.Id);
        }
    }

    private async Task<TimeSpan> GetScanIntervalAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
        var minutes = await config.GetIntAsync(SystemConfigKeys.ContractLifecycleScanMinutes, (int)DefaultScanInterval.TotalMinutes, cancellationToken);
        return TimeSpan.FromMinutes(Math.Max(1, minutes));
    }

    private static string FormatLocalTime(DateTime value)
        => value.ToLocalTime().ToString("HH:mm dd/MM/yyyy");
}
