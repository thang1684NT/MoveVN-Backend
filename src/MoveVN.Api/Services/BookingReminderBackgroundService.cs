using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

public class BookingReminderBackgroundService : BackgroundService
{
    private const int BatchSize = 50;
    private static readonly TimeSpan DefaultScanInterval = TimeSpan.FromMinutes(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<BookingReminderBackgroundService> _logger;

    public BookingReminderBackgroundService(IServiceScopeFactory scopeFactory, ILogger<BookingReminderBackgroundService> logger)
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
            if (!await config.GetBoolAsync(SystemConfigKeys.BookingReminderEnabled, true, cancellationToken))
            {
                return;
            }

            var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var notificationService = scope.ServiceProvider.GetRequiredService<INotificationService>();
            var now = DateTime.UtcNow;

            await SendCheckInRemindersAsync(dbContext, notificationService, config, now, cancellationToken);
            await SendCheckOutRemindersAsync(dbContext, notificationService, config, now, cancellationToken);
            await SendReturnExceptionsAsync(dbContext, notificationService, now, cancellationToken);
            await SendPickupExceptionsAsync(dbContext, notificationService, now, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Booking reminder job failed.");
        }
    }

    internal async Task SendCheckInRemindersAsync(
        AppDbContext dbContext,
        INotificationService notificationService,
        ISystemConfigService config,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var reminderHours = await config.GetIntAsync(SystemConfigKeys.CheckInReminderHours, 2, cancellationToken);
        var windowEnd = now.AddHours(Math.Max(1, reminderHours));

        long afterId = 0;
        while (true)
        {
            var bookings = await dbContext.Bookings
                .AsNoTracking()
                .Where(booking => booking.Id > afterId && booking.Status == "DepositPaid"
                    && booking.StartDate >= now
                    && booking.StartDate <= windowEnd)
                .OrderBy(booking => booking.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (bookings.Count == 0) break;

            foreach (var booking in bookings)
            {
                var hasReport = await dbContext.InspectionReports.AnyAsync(
                    report => report.BookingId == booking.Id && report.Type == "CheckIn",
                    cancellationToken);

                if (hasReport)
                {
                    continue;
                }

                await NotifyParticipantsAsync(
                    dbContext,
                    notificationService,
                    booking,
                    "CheckIn",
                    booking.StartDate,
                    "Sắp đến giờ nhận xe",
                    $"{booking.BookingCode}: Lịch nhận xe lúc {FormatLocalTime(booking.StartDate)} (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao xe đúng lịch.",
                    cancellationToken, emailParticipants: true);
            }
            afterId = bookings[^1].Id;
        }
    }

    internal async Task SendCheckOutRemindersAsync(
        AppDbContext dbContext,
        INotificationService notificationService,
        ISystemConfigService config,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var reminderHours = await config.GetIntAsync(SystemConfigKeys.CheckOutReminderHours, 2, cancellationToken);
        var windowEnd = now.AddHours(Math.Max(1, reminderHours));

        long afterId = 0;
        while (true)
        {
            var bookings = await dbContext.Bookings
                .AsNoTracking()
                .Where(booking => booking.Id > afterId && booking.Status == "InProgress"
                    && booking.EndDate >= now
                    && booking.EndDate <= windowEnd)
                .OrderBy(booking => booking.Id)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (bookings.Count == 0) break;

            foreach (var booking in bookings)
            {
                var hasReport = await dbContext.InspectionReports.AnyAsync(
                    report => report.BookingId == booking.Id && report.Type == "CheckOut",
                    cancellationToken);

                if (hasReport)
                {
                    continue;
                }

                await NotifyParticipantsAsync(
                    dbContext,
                    notificationService,
                    booking,
                    "CheckOut",
                    booking.EndDate,
                    "Sắp đến giờ trả xe",
                    $"{booking.BookingCode}: Lịch trả xe lúc {FormatLocalTime(booking.EndDate)} (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao lại xe đúng lịch.",
                    cancellationToken, emailParticipants: true);
            }
            afterId = bookings[^1].Id;
        }
    }

    internal async Task SendReturnExceptionsAsync(
        AppDbContext dbContext, INotificationService notifications, DateTime now, CancellationToken ct)
    {
        // Keyset paging: an old unresolved case must not starve later bookings.
        long afterId = 0;
        while (true)
        {
            var bookings = await dbContext.Bookings.AsNoTracking()
                .Where(b => b.Id > afterId && (b.Status == "Returning"
                    || (b.Status == "InProgress" && b.EndDate < now)))
                .OrderBy(b => b.Id).Take(BatchSize).ToListAsync(ct);
            if (bookings.Count == 0) break;
            foreach (var booking in bookings)
            {
                var report = await dbContext.InspectionReports.AsNoTracking()
                    .FirstOrDefaultAsync(r => r.BookingId == booking.Id && r.Type == "CheckOut", ct);
                if (booking.Status == "Returning" && booking.UpdatedAt <= now.AddHours(-24))
                    await NotifyParticipantsAsync(dbContext, notifications, booking, "CheckoutStalled",
                        booking.UpdatedAt, "Cần xử lý việc trả xe",
                        $"{booking.BookingCode}: Chưa hoàn tất xác nhận trả xe sau 24 giờ. Nhân viên cần liên hệ hai bên; không tự chấp nhận phụ phí thay khách.", ct);
                if (report is not null || booking.EndDate >= now) continue;
                await NotifyParticipantsAsync(dbContext, notifications, booking, "ReturnOverdue",
                    booking.EndDate, "Xe đã quá hạn trả",
                    $"{booking.BookingCode}: Xe chưa có biên bản bàn giao lại. Vui lòng liên hệ ngay để xác nhận giờ trả và tránh ảnh hưởng khách tiếp theo.", ct);
                var following = await dbContext.Bookings.AsNoTracking()
                    .Where(b => b.VehicleId == booking.VehicleId && b.Id != booking.Id
                        && b.StartDate > booking.StartDate && b.StartDate <= now.AddHours(2)
                        && (b.Status == "Approved" || b.Status == "DepositPaid"))
                    .ToListAsync(ct);
                foreach (var next in following)
                    await NotifyParticipantsAsync(dbContext, notifications, next, "PreviousReturnDelayed",
                        next.StartDate, "Lịch nhận xe có nguy cơ bị chậm",
                        $"{next.BookingCode}: Xe chưa được bàn giao lại từ chuyến trước. Chủ xe và nhân viên cần liên hệ khách để thống nhất phương án. Nếu không giao xe đúng lịch, khách có thể yêu cầu hủy và hoàn toàn bộ cọc vào ví; không tính lỗi khách không đến nhận.", ct);
            }
            afterId = bookings[^1].Id;
        }
    }

    internal async Task SendPickupExceptionsAsync(AppDbContext db, INotificationService notifications, DateTime now, CancellationToken ct)
    {
        long after = 0;
        while (true)
        {
            var bookings = await db.Bookings.AsNoTracking().Where(b => b.Id > after && b.Status == "DepositPaid" && b.StartDate <= now)
                .OrderBy(b => b.Id).Take(BatchSize).ToListAsync(ct);
            if (bookings.Count == 0) break;
            foreach (var booking in bookings)
            {
                var report = await db.InspectionReports.AsNoTracking().SingleOrDefaultAsync(r => r.BookingId == booking.Id && r.Type == "CheckIn", ct);
                if (report is null) continue;
                if (report.RequiresRevision && report.Version >= 6)
                    await NotifyParticipantsAsync(db, notifications, booking, "CheckInRepeatedRevision", report.CreatedAt,
                        "Biên bản nhận xe cần nhân viên hỗ trợ",
                        $"{booking.BookingCode}: Biên bản chưa được thống nhất sau nhiều lần điều chỉnh. Vui lòng gửi bằng chứng trong Yêu cầu hỗ trợ; chưa xác nhận nhận xe thay khách.", ct);
                else if (report.CreatedAt <= now.AddHours(-24))
                    await NotifyParticipantsAsync(db, notifications, booking, "CheckInAwaitingResponse", report.CreatedAt,
                        "Cần xác minh việc nhận xe",
                        $"{booking.BookingCode}: Biên bản nhận xe chờ xử lý quá 24 giờ. Nhân viên cần liên hệ hai bên; chưa tự kết luận khách không đến nhận xe.", ct);
            }
            after = bookings[^1].Id;
        }
    }

    private async Task NotifyParticipantsAsync(
        AppDbContext dbContext,
        INotificationService notificationService,
        Booking booking,
        string reminderType,
        DateTime scheduledTime,
        string title,
        string body,
        CancellationToken cancellationToken,
        bool emailParticipants = false)
    {
        var staffRole = UserRoleType.Staff.ToString();
        var staffIds = await dbContext.UserRoles
            .AsNoTracking()
            .Join(
                dbContext.Roles.AsNoTracking(),
                userRole => userRole.RoleId,
                role => role.Id,
                (userRole, role) => new { userRole.UserId, role.Name })
            .Join(
                dbContext.Users.AsNoTracking(),
                row => row.UserId,
                user => user.Id,
                (row, user) => new { row.UserId, row.Name, user.Status })
            .Where(row => (row.Name == staffRole || row.Name == "Admin") && row.Status == "Active")
            .Select(row => row.UserId)
            .Distinct()
            .ToListAsync(cancellationToken);

        var recipients = new[]
            {
                new
                {
                    UserId = booking.CustomerId,
                    RoleTarget = "customer",
                    TargetPath = $"/customer/bookings/{booking.Id}"
                },
                new
                {
                    UserId = booking.OwnerId,
                    RoleTarget = "owner",
                    TargetPath = $"/owner/bookings/{booking.Id}"
                }
            }
            .Concat(staffIds.Select(staffId => new
            {
                UserId = staffId,
                RoleTarget = "staff",
                TargetPath = $"/staff/bookings/{booking.Id}"
            }))
            .Where(x => x.UserId > 0)
            .GroupBy(x => x.UserId)
            .Select(x => x.First())
            .ToList();

        foreach (var recipient in recipients)
        {
            var dedupeKey = $"booking:{booking.Id}:{reminderType}:{scheduledTime:yyyyMMddHHmm}:{recipient.UserId}";
            await notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = recipient.UserId,
                Type = "BookingReminder",
                Title = title,
                Body = body,
                DataJson = JsonSerializer.Serialize(new
                {
                    bookingId = booking.Id,
                    bookingCode = booking.BookingCode,
                    reminderType,
                    scheduledTime,
                    roleTarget = recipient.RoleTarget,
                    targetPath = recipient.TargetPath,
                    dedupeKey,
                    action = "BookingReminder"
                }),
                Channel = emailParticipants && recipient.RoleTarget != "staff" ? "Both" : "InApp",
                DeduplicationKey = dedupeKey
            }, cancellationToken);
        }
    }

    private async Task<TimeSpan> GetScanIntervalAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var config = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
        var minutes = await config.GetIntAsync(SystemConfigKeys.BookingReminderScanMinutes, (int)DefaultScanInterval.TotalMinutes, cancellationToken);
        // Return delays affect the next pickup; do not leave exceptions unchecked for an hour.
        return TimeSpan.FromMinutes(Math.Clamp(minutes, 1, 5));
    }

    private static string FormatLocalTime(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);
        return utc.AddHours(7).ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }
}
