using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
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
        await RunSafelyAsync(stoppingToken);

        try
        {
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
            var now = DateTime.UtcNow;

            var overdueBookingIds = await MarkOverdueContractsAsync(dbContext, now, cancellationToken);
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
                    overdueBookingIds,
                    now,
                    cancellationToken);
            }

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

    private async Task<List<(long BookingId, string OwnerSignStatus, string CustomerSignStatus)>> MarkOverdueContractsAsync(
        AppDbContext dbContext,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var contracts = await dbContext.Contracts
            .Where(contract => contract.Status == ContractStatus.PendingSigning)
            .Join(
                dbContext.Bookings.AsNoTracking(),
                contract => contract.BookingId,
                booking => booking.Id,
                (contract, booking) => new { contract, booking })
            .Where(row => row.booking.StartDate <= now)
            .OrderBy(row => row.booking.StartDate)
            .Take(BatchSize)
            .ToListAsync(cancellationToken);

        foreach (var row in contracts)
        {
            var contract = row.contract;
            contract.Status = ContractStatus.Overdue;
            contract.UpdatedAt = now;
        }

        if (contracts.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Marked {Count} contract(s) as Overdue.", contracts.Count);
        }

        return contracts
            .Select(row => (
                row.contract.BookingId,
                row.contract.OwnerSignStatus,
                row.contract.CustomerSignStatus))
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
            var booking = await bookingRepository.GetByIdAsync(overdue.BookingId, cancellationToken);
            if (booking is null)
                continue;
            if (booking.Status != "DepositPaid" && booking.Status != "Approved")
                continue;
            if (await disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
                continue;

            // Lỗi thuộc về chủ xe: khách đã ký nhưng chủ xe chưa ký → HOÀN 100% tiền cọc + trừ điểm uy tín chủ xe.
            // Lỗi thuộc về khách: khách chưa ký (kể cả khi chủ xe cũng chưa ký) → bỏ tiền cọc theo chính sách hủy.
            var ownerFault = overdue.CustomerSignStatus == ContractSignStatus.Signed
                && overdue.OwnerSignStatus != ContractSignStatus.Signed;

            var paidDeposit = await walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
            var reason = ownerFault ? ownerFaultReason : customerFaultReason;
            var quote = ownerFault
                ? walletService.BuildContractOverdueQuote(booking, paidDeposit, now, "Chủ xe không ký hợp đồng đúng hạn: hoàn 100% tiền cọc cho khách, trừ điểm uy tín chủ xe.")
                // Tại thời điểm quá hạn luôn có now >= StartDate nên chính sách theo ngày trả 0% → bỏ toàn bộ cọc.
                : walletService.BuildCancellationQuote(booking, paidDeposit, now);
            var previousStatus = booking.Status;

            await disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                await walletService.ApplyCancellationWalletSettlementAsync(
                    booking, quote, now, ct, cancellationSource: "ContractOverdue");
                await contractService.CancelLiveForBookingAsync(booking.Id, reason, null, ct);

                booking.Status = "Cancelled";
                booking.CancelReason = reason;
                booking.CancelledAt = now;
                booking.UpdatedAt = now;
                booking.CancellationSource = "ContractOverdue";
                booking.CancellationPolicyTier = ownerFault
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

                await dbContext.SaveChangesAsync(ct);
            }, cancellationToken);

            cancelledBookings.Add(booking);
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
                "Auto-cancelled {Count} booking(s) whose contracts were overdue (unsigned by start).",
                cancelledBookings.Count);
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
                "Hop dong chua duoc ky",
                $"{row.contract.ContractNumber} (phien ban {row.contract.Version}): Hop dong tren booking {row.booking.BookingCode} chua duoc ky day du. Vui long ky truoc luc {FormatLocalTime(row.booking.StartDate)}.",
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