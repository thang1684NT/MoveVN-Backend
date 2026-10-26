using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Infrastructure.Services;

public record AvailabilityAlertResponse(long Id, long VehicleId, string VehicleName, string LicensePlate,
    DateTime StartDate, DateTime EndDate, string Status, DateTime CreatedAt, DateTime? ClosedAt);

public class VehicleAvailabilityAlertService(AppDbContext db, INotificationRealtimeDispatcher realtime,
    ILogger<VehicleAvailabilityAlertService> logger)
{
    public async Task<PagedResult<AvailabilityAlertResponse>> ListAsync(long userId, long? vehicleId,
        int page, int pageSize, CancellationToken ct)
    {
        page = Math.Clamp(page, 1, 1_000_000);
        pageSize = Math.Clamp(pageSize, 1, 50);
        var query = db.VehicleAvailabilityAlerts.AsNoTracking().Where(x => x.UserId == userId);
        if (vehicleId.HasValue) query = query.Where(x => x.VehicleId == vehicleId.Value);
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.Status == AvailabilityAlertStatus.Active).ThenByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AvailabilityAlertResponse(x.Id, x.VehicleId, x.Vehicle.Brand.Name + " " + x.Vehicle.Model.Name,
                x.Vehicle.LicensePlate, x.StartDate, x.EndDate, x.Status, x.CreatedAt, x.ClosedAt)).ToListAsync(ct);
        return new() { Items = items, TotalCount = count, Page = page, PageSize = pageSize };
    }

    public async Task<VehicleAvailabilityAlert> RegisterAsync(long userId, long vehicleId, DateTime start, DateTime end, CancellationToken ct)
    {
        try
        {
            start = RentalAvailabilityRules.InputToUtc(start);
            end = RentalAvailabilityRules.InputToUtc(end);
        }
        catch (ArgumentException) { throw Invalid("Vui lòng chọn đầy đủ ngày giờ nhận và trả xe hợp lệ."); }
        ValidatePeriod(start, end, DateTime.UtcNow);
        var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == vehicleId, ct);
        if (vehicle is null || vehicle.Status != VehicleStatus.Approved)
            throw Invalid("Xe chưa được duyệt hoặc không còn được đăng cho thuê.");
        if (vehicle.OwnerId == userId) throw Invalid("Bạn không thể đăng ký thông báo cho xe của mình.");
        if (!await db.Users.AnyAsync(x => x.Id == userId && x.Status == "Active", ct))
            throw Invalid("Tài khoản chưa hoạt động.");
        var existing = await db.VehicleAvailabilityAlerts.FirstOrDefaultAsync(x => x.UserId == userId
            && x.VehicleId == vehicleId && x.StartDate == start && x.EndDate == end && x.Status == AvailabilityAlertStatus.Active, ct);
        if (existing is not null) return existing;
        if (await HasBookingAsync(userId, vehicleId, start, end, ct))
            throw Invalid("Bạn đã có yêu cầu thuê xe này trong khoảng thời gian đã chọn.");
        if (!await VehicleAvailabilityQuery.UnavailableVehicleIds(db, start, end).ContainsAsync(vehicleId, ct))
            throw Invalid("Xe hiện còn trống trong khoảng thời gian này. Bạn có thể đặt xe ngay.");

        // The filtered unique index makes repeated taps and concurrent registrations idempotent.
        // Serialize each user's registrations so parallel requests cannot bypass the active limit.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM \"Users\" WHERE id = {userId} FOR UPDATE", ct);
        existing = await db.VehicleAvailabilityAlerts.FirstOrDefaultAsync(x => x.UserId == userId
            && x.VehicleId == vehicleId && x.StartDate == start && x.EndDate == end && x.Status == AvailabilityAlertStatus.Active, ct);
        if (existing is not null) { await transaction.CommitAsync(ct); return existing; }
        var now = DateTime.UtcNow;
        if (await db.VehicleAvailabilityAlerts.CountAsync(x => x.UserId == userId && x.Status == AvailabilityAlertStatus.Active && x.StartDate > now, ct) >= 50)
            throw Invalid("Bạn đang theo dõi 50 khoảng thuê. Hãy hủy đăng ký không cần thiết trước khi thêm.");
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "VehicleAvailabilityAlerts" (user_id, vehicle_id, start_date, end_date, status, created_at)
            VALUES ({userId}, {vehicleId}, {start}, {end}, 'Active', {now})
            ON CONFLICT (user_id, vehicle_id, start_date, end_date) WHERE status = 'Active' DO NOTHING
            """, ct);
        var registered = await db.VehicleAvailabilityAlerts.Where(x => x.UserId == userId && x.VehicleId == vehicleId
            && x.StartDate == start && x.EndDate == end).OrderByDescending(x => x.Id).FirstAsync(ct);
        await transaction.CommitAsync(ct);
        return registered;
    }

    public async Task<bool> CancelAsync(long userId, long id, CancellationToken ct)
    {
        if (!await db.VehicleAvailabilityAlerts.AnyAsync(x => x.Id == id && x.UserId == userId, ct)) return false;
        await db.VehicleAvailabilityAlerts.Where(x => x.Id == id && x.UserId == userId && x.Status == AvailabilityAlertStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, AvailabilityAlertStatus.Cancelled)
                .SetProperty(x => x.ClosedAt, DateTime.UtcNow), ct);
        return true;
    }

    public static void ValidatePeriod(DateTime start, DateTime end, DateTime now)
    {
        if (start <= now || end <= start || end > DateTime.MaxValue.AddHours(-7))
            throw Invalid("Ngày nhận phải ở tương lai và ngày trả phải sau ngày nhận.");
    }

    private Task<bool> HasBookingAsync(long userId, long vehicleId, DateTime start, DateTime end, CancellationToken ct) =>
        db.Bookings.AnyAsync(b => b.CustomerId == userId && b.VehicleId == vehicleId
            && RentalAvailabilityRules.BlockingStatuses.Contains(b.Status) && b.StartDate < end && b.EndDate > start, ct);

    // Row locks prevent two API instances from notifying the same subscription. The notification
    // and terminal state commit together; losing the realtime connection cannot lose the inbox item.
    public async Task ScanAsync(CancellationToken ct)
    {
        long afterId = 0;
        while (!ct.IsCancellationRequested)
        {
            var sent = new List<Notification>();
            await using (var transaction = await db.Database.BeginTransactionAsync(ct))
            {
                var batch = await db.VehicleAvailabilityAlerts.FromSqlInterpolated($"""
                    SELECT * FROM "VehicleAvailabilityAlerts"
                    WHERE status = 'Active' AND id > {afterId}
                    ORDER BY id LIMIT 50 FOR UPDATE SKIP LOCKED
                    """).ToListAsync(ct);
                if (batch.Count == 0) { await transaction.CommitAsync(ct); break; }
                afterId = batch[^1].Id;
                foreach (var alert in batch)
                {
                    var notification = await ProcessAsync(alert, DateTime.UtcNow, ct);
                    if (notification is not null) sent.Add(notification);
                }
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);
            }
            foreach (var item in sent)
            {
                try
                {
                    var count = await db.Notifications.CountAsync(n => n.UserId == item.UserId && !n.IsRead
                        && (n.Channel == "InApp" || n.Channel == "Both"), ct);
                    await realtime.SendCreatedAsync(item.UserId, new NotificationResponse { Id = item.Id, Type = item.Type,
                        Title = item.Title, Body = item.Body, DataJson = item.DataJson, Channel = item.Channel,
                        CreatedAt = item.CreatedAt, SentAt = item.SentAt }, count, ct);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                { logger.LogWarning(ex, "Availability alert {NotificationId} saved; realtime delivery failed", item.Id); }
            }
            db.ChangeTracker.Clear();
        }
    }

    internal async Task<Notification?> ProcessAsync(VehicleAvailabilityAlert alert, DateTime now, CancellationToken ct)
    {
        if (alert.Status != AvailabilityAlertStatus.Active) return null;
        Notification? created = null;
        string? closedStatus = null;
        if (alert.StartDate <= now) closedStatus = AvailabilityAlertStatus.Expired;
        else if (await HasBookingAsync(alert.UserId, alert.VehicleId, alert.StartDate, alert.EndDate, ct))
            closedStatus = AvailabilityAlertStatus.Booked;
        else
        {
            var vehicle = await db.Vehicles.AsNoTracking().Include(x => x.Brand).Include(x => x.Model)
                .SingleOrDefaultAsync(x => x.Id == alert.VehicleId, ct);
            var eligible = vehicle?.Status == VehicleStatus.Approved && vehicle.OwnerId != alert.UserId
                && await db.Users.AnyAsync(x => x.Id == alert.UserId && x.Status == "Active", ct)
                && await db.Users.AnyAsync(x => x.Id == vehicle.OwnerId && x.Status == "Active", ct);
            if (eligible && !await VehicleAvailabilityQuery.UnavailableVehicleIds(db, alert.StartDate, alert.EndDate)
                .ContainsAsync(alert.VehicleId, ct))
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
                db.Notifications.Add(notification);
                created = notification;
                closedStatus = AvailabilityAlertStatus.Notified;
            }
        }
        if (closedStatus is not null) { alert.Status = closedStatus; alert.ClosedAt = now; }
        return created;
    }

    private static AppException Invalid(string message) => new(ErrorCode.VALIDATION_ERROR, [message]);
}
