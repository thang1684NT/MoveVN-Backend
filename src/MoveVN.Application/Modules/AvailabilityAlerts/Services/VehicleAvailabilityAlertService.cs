using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AvailabilityAlerts.DTOs;
using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.AvailabilityAlerts.Services;

public class VehicleAvailabilityAlertService(IVehicleAvailabilityAlertRepository repository,
    IUnitOfWork unitOfWork, INotificationRealtimeDispatcher realtime,
    ILogger<VehicleAvailabilityAlertService> logger) : IVehicleAvailabilityAlertService
{
    public async Task<PagedResult<AvailabilityAlertResponse>> ListAsync(long userId, long? vehicleId,
        int page, int pageSize, CancellationToken ct)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 50);
        return await repository.GetPagedAsync(userId, vehicleId, page, pageSize, ct);
    }

    public async Task<AvailabilityAlertRegistrationResponse> RegisterAsync(long userId, long vehicleId, DateTime start, DateTime end, CancellationToken ct)
    {
        try
        {
            start = RentalAvailabilityRules.InputToUtc(start);
            end = RentalAvailabilityRules.InputToUtc(end);
        }
        catch (ArgumentException) { throw Invalid("Vui lòng chọn đầy đủ ngày giờ nhận và trả xe hợp lệ."); }
        ValidatePeriod(start, end, DateTime.UtcNow);
        var vehicle = await repository.GetVehicleAsync(vehicleId, ct);
        if (vehicle is null || vehicle.Status != VehicleStatus.Approved || vehicle.ModerationHoldReportId.HasValue
            || !await repository.IsUserActiveAsync(vehicle.OwnerId, ct))
            throw Invalid("Xe chưa được duyệt hoặc không còn được đăng cho thuê.");
        if (vehicle.OwnerId == userId) throw Invalid("Bạn không thể đăng ký thông báo cho xe của mình.");
        if (!await repository.IsUserActiveAsync(userId, ct))
            throw Invalid("Tài khoản chưa hoạt động.");
        var existing = await repository.FindActiveAsync(userId, vehicleId, start, end, ct);
        if (existing is not null) return Registration(existing);
        if (await repository.HasBlockingBookingAsync(userId, vehicleId, start, end, ct))
            throw Invalid("Bạn đã có yêu cầu thuê xe này trong khoảng thời gian đã chọn.");
        if (!await repository.IsVehicleUnavailableAsync(vehicleId, start, end, ct))
            throw Invalid("Xe hiện còn trống trong khoảng thời gian này. Bạn có thể đặt xe ngay.");

        // The filtered unique index makes repeated taps and concurrent registrations idempotent.
        // Serialize each user's registrations so parallel requests cannot bypass the active limit.
        VehicleAvailabilityAlert? registered = null;
        await unitOfWork.ExecuteInTransactionAsync(async token =>
        {
            await repository.LockUserAsync(userId, token);
            registered = await repository.FindActiveAsync(userId, vehicleId, start, end, token);
            if (registered is not null) return;
            var now = DateTime.UtcNow;
            if (await repository.CountActiveAsync(userId, now, token) >= 50)
                throw Invalid("Bạn đang theo dõi 50 khoảng thuê. Hãy hủy đăng ký không cần thiết trước khi thêm.");
            registered = await repository.InsertActiveAsync(userId, vehicleId, start, end, now, token);
        }, ct);
        return Registration(registered!);
    }

    public Task<bool> CancelAsync(long userId, long id, CancellationToken ct) =>
        repository.CancelOwnedAsync(userId, id, DateTime.UtcNow, ct);

    private static AvailabilityAlertRegistrationResponse Registration(VehicleAvailabilityAlert alert) =>
        new(alert.Id, alert.VehicleId, alert.StartDate, alert.EndDate, alert.Status);

    public static void ValidatePeriod(DateTime start, DateTime end, DateTime now)
    {
        if (start <= now || end <= start || end > DateTime.MaxValue.AddHours(-7))
            throw Invalid("Ngày nhận phải ở tương lai và ngày trả phải sau ngày nhận.");
    }

    // Row locks prevent two API instances from notifying the same subscription. The notification
    // and terminal state commit together; losing the realtime connection cannot lose the inbox item.
    public async Task ScanAsync(CancellationToken ct)
    {
        long afterId = 0;
        while (!ct.IsCancellationRequested)
        {
            var sent = new List<Notification>();
            var hasBatch = false;
            await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                var batch = await repository.GetActiveBatchForUpdateAsync(afterId, 50, token);
                if (batch.Count == 0) return;
                hasBatch = true;
                afterId = batch[^1].Id;
                foreach (var alert in batch)
                {
                    var notification = await ProcessAsync(alert, DateTime.UtcNow, token);
                    if (notification is not null) sent.Add(notification);
                }
                await unitOfWork.SaveChangesAsync(token);
            }, ct);
            if (!hasBatch) break;
            foreach (var item in sent)
            {
                try
                {
                    var count = await repository.CountUnreadNotificationsAsync(item.UserId, ct);
                    await realtime.SendCreatedAsync(item.UserId, new NotificationResponse { Id = item.Id, Type = item.Type, Category = MoveVN.Application.Modules.Notifications.NotificationCategories.Resolve(item),
                        Title = item.Title, Body = item.Body, DataJson = item.DataJson, Channel = item.Channel,
                        CreatedAt = item.CreatedAt, SentAt = item.SentAt }, count, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { logger.LogWarning(ex, "Availability alert {NotificationId} saved; realtime delivery failed", item.Id); }
            }
            repository.ClearTracking();
        }
    }

    internal async Task<Notification?> ProcessAsync(VehicleAvailabilityAlert alert, DateTime now, CancellationToken ct)
    {
        if (alert.Status != AvailabilityAlertStatus.Active) return null;
        Notification? created = null;
        string? closedStatus = null;
        if (alert.StartDate <= now) closedStatus = AvailabilityAlertStatus.Expired;
        else if (await repository.HasBlockingBookingAsync(alert.UserId, alert.VehicleId, alert.StartDate, alert.EndDate, ct))
            closedStatus = AvailabilityAlertStatus.Booked;
        else
        {
            var vehicle = await repository.GetVehicleAsync(alert.VehicleId, ct);
            var eligible = vehicle?.Status == VehicleStatus.Approved && !vehicle.ModerationHoldReportId.HasValue && vehicle.OwnerId != alert.UserId
                && await repository.IsUserActiveAsync(alert.UserId, ct)
                && await repository.IsUserActiveAsync(vehicle.OwnerId, ct);
            if (eligible && !await repository.IsVehicleUnavailableAsync(alert.VehicleId, alert.StartDate, alert.EndDate, ct))
            {
                var startText = alert.StartDate.AddHours(7).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
                var endText = alert.EndDate.AddHours(7).ToString("HH:mm dd/MM/yyyy", CultureInfo.InvariantCulture);
                var startIso = alert.StartDate.ToString("O", CultureInfo.InvariantCulture);
                var endIso = alert.EndDate.ToString("O", CultureInfo.InvariantCulture);
                var notification = new Notification
                {
                    UserId = alert.UserId, Type = "VehicleAvailability", Channel = "InApp",
                    Title = "Xe bạn theo dõi đã có lịch trống",
                    Body = $"{vehicle!.Brand.Name} {vehicle.Model.Name} hiện trống từ {startText} đến {endText} (giờ Việt Nam). Mở xe để kiểm tra và đặt; thông báo không giữ chỗ.",
                    DeduplicationKey = $"vehicle-availability:{alert.Id}", CreatedAt = now, SentAt = now,
                    DataJson = JsonSerializer.Serialize(new { vehicleId = alert.VehicleId, startDate = startIso, endDate = endIso,
                        availabilityAlertId = alert.Id, targetPath = $"/vehicle/{alert.VehicleId}?startDate={Uri.EscapeDataString(startIso)}&endDate={Uri.EscapeDataString(endIso)}" })
                };
                repository.AddNotification(notification);
                created = notification;
                closedStatus = AvailabilityAlertStatus.Notified;
            }
        }
        if (closedStatus is not null) { alert.Status = closedStatus; alert.ClosedAt = now; }
        return created;
    }

    private static AppException Invalid(string message) => new(ErrorCode.VALIDATION_ERROR, [message]);
}
