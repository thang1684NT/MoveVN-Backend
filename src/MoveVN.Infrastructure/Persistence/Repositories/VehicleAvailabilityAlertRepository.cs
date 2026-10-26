using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AvailabilityAlerts.DTOs;
using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class VehicleAvailabilityAlertRepository(AppDbContext db) : IVehicleAvailabilityAlertRepository
{
    public async Task<PagedResult<AvailabilityAlertResponse>> GetPagedAsync(long userId, long? vehicleId,
        int page, int pageSize, CancellationToken ct)
    {
        var query = db.VehicleAvailabilityAlerts.AsNoTracking().Where(x => x.UserId == userId);
        if (vehicleId.HasValue) query = query.Where(x => x.VehicleId == vehicleId.Value);
        var count = await query.CountAsync(ct);
        var items = await query.OrderByDescending(x => x.Status == AvailabilityAlertStatus.Active)
            .ThenByDescending(x => x.Id).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AvailabilityAlertResponse(x.Id, x.VehicleId,
                x.Vehicle.Brand.Name + " " + x.Vehicle.Model.Name, x.Vehicle.LicensePlate,
                x.StartDate, x.EndDate, x.Status, x.CreatedAt, x.ClosedAt)).ToListAsync(ct);
        return new() { Items = items, TotalCount = count, Page = page, PageSize = pageSize };
    }

    public Task<Vehicle?> GetVehicleAsync(long vehicleId, CancellationToken ct) =>
        db.Vehicles.AsNoTracking().Include(x => x.Brand).Include(x => x.Model)
            .SingleOrDefaultAsync(x => x.Id == vehicleId, ct);

    public Task<bool> IsUserActiveAsync(long userId, CancellationToken ct) =>
        db.Users.AnyAsync(x => x.Id == userId && x.Status == "Active", ct);

    public Task<VehicleAvailabilityAlert?> FindActiveAsync(long userId, long vehicleId,
        DateTime start, DateTime end, CancellationToken ct) =>
        db.VehicleAvailabilityAlerts.FirstOrDefaultAsync(x => x.UserId == userId && x.VehicleId == vehicleId
            && x.StartDate == start && x.EndDate == end && x.Status == AvailabilityAlertStatus.Active, ct);

    public Task<bool> HasBlockingBookingAsync(long userId, long vehicleId,
        DateTime start, DateTime end, CancellationToken ct) =>
        db.Bookings.AnyAsync(b => b.CustomerId == userId && b.VehicleId == vehicleId
            && RentalAvailabilityRules.BlockingStatuses.Contains(b.Status)
            && b.StartDate < end && b.EndDate > start, ct);

    public Task<bool> IsVehicleUnavailableAsync(long vehicleId, DateTime start, DateTime end, CancellationToken ct) =>
        VehicleAvailabilityQuery.UnavailableVehicleIds(db, start, end).ContainsAsync(vehicleId, ct);

    public Task LockUserAsync(long userId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM \"Users\" WHERE id = {userId} FOR UPDATE", ct);

    public Task<int> CountActiveAsync(long userId, DateTime now, CancellationToken ct) =>
        db.VehicleAvailabilityAlerts.CountAsync(x => x.UserId == userId
            && x.Status == AvailabilityAlertStatus.Active && x.StartDate > now, ct);

    public async Task<VehicleAvailabilityAlert> InsertActiveAsync(long userId, long vehicleId,
        DateTime start, DateTime end, DateTime now, CancellationToken ct)
    {
        // Preserve the filtered-index conflict handling for concurrent/repeated registration.
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "VehicleAvailabilityAlerts" (user_id, vehicle_id, start_date, end_date, status, created_at)
            VALUES ({userId}, {vehicleId}, {start}, {end}, 'Active', {now})
            ON CONFLICT (user_id, vehicle_id, start_date, end_date) WHERE status = 'Active' DO NOTHING
            """, ct);
        return await db.VehicleAvailabilityAlerts.Where(x => x.UserId == userId && x.VehicleId == vehicleId
            && x.StartDate == start && x.EndDate == end).OrderByDescending(x => x.Id).FirstAsync(ct);
    }

    public async Task<bool> CancelOwnedAsync(long userId, long id, DateTime now, CancellationToken ct)
    {
        if (!await db.VehicleAvailabilityAlerts.AnyAsync(x => x.Id == id && x.UserId == userId, ct)) return false;
        await db.VehicleAvailabilityAlerts.Where(x => x.Id == id && x.UserId == userId
                && x.Status == AvailabilityAlertStatus.Active)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, AvailabilityAlertStatus.Cancelled)
                .SetProperty(x => x.ClosedAt, now), ct);
        return true;
    }

    public Task<List<VehicleAvailabilityAlert>> GetActiveBatchForUpdateAsync(long afterId, int batchSize, CancellationToken ct) =>
        db.VehicleAvailabilityAlerts.FromSqlInterpolated($"""
            SELECT * FROM "VehicleAvailabilityAlerts"
            WHERE status = 'Active' AND id > {afterId}
            ORDER BY id LIMIT {batchSize} FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);

    public void AddNotification(Notification notification) => db.Notifications.Add(notification);

    public Task<int> CountUnreadNotificationsAsync(long userId, CancellationToken ct) =>
        db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead
            && (n.Channel == "InApp" || n.Channel == "Both"), ct);

    public void ClearTracking() => db.ChangeTracker.Clear();
}
