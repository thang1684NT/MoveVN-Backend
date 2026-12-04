using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Application.Modules.Bookings.Services;

namespace MoveVN.Infrastructure.Persistence;

// Redis limits contention; this lock lasts through the actual, possibly enclosing, SQL commit.
internal static class BookingWriteGuard
{
    public static Task LockVehicleAsync(AppDbContext db, long vehicleId, CancellationToken ct) =>
        db.Database.IsNpgsql() ? db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(20731, hashint8({vehicleId}))", ct) : Task.CompletedTask;

    public static async Task ApplyAsync(AppDbContext db, CancellationToken ct)
    {
        var bookings = db.ChangeTracker.Entries<Booking>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        var blocks = db.ChangeTracker.Entries<BlockedDate>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted).ToList();
        var reportBookings = db.ChangeTracker.Entries<InspectionReport>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.BookingId).ToArray();
        var historyBookings = db.ChangeTracker.Entries<BookingStatusHistory>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.BookingId).ToArray();
        var related = reportBookings.Concat(historyBookings).Distinct().ToArray();
        var relatedVehicleIds = related.Length == 0 ? [] : await db.Bookings.AsNoTracking()
            .Where(b => related.Contains(b.Id)).Select(b => b.VehicleId).ToListAsync(ct);
        var pricingVehicles = db.ChangeTracker.Entries<VehiclePricing>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.VehicleId);
        var feeVehicles = db.ChangeTracker.Entries<VehicleSurchargePolicy>().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.VehicleId);
        var changedVehicles = db.ChangeTracker.Entries<Vehicle>().Where(e => e.State is EntityState.Modified or EntityState.Deleted)
            .Select(e => e.Entity.Id);
        var ids = bookings.Select(e => e.Entity.VehicleId).Concat(blocks.Select(e => e.Entity.VehicleId))
            .Concat(relatedVehicleIds).Concat(pricingVehicles).Concat(feeVehicles).Concat(changedVehicles)
            .Where(id => id > 0).Distinct().OrderBy(id => id).ToList();
        foreach (var id in ids)
            await LockVehicleAsync(db, id, ct);

        foreach (var entry in bookings.Where(e => e.State != EntityState.Deleted))
        {
            var b = entry.Entity;
            // Repository.Update marks every property modified. Compare durable values under the lock;
            // a physical return or fee update is not a new reservation merely because EF flags dates.
            var previous = entry.State == EntityState.Added ? null : await db.Bookings.AsNoTracking()
                .Where(row => row.Id == b.Id).Select(row => new { row.Status, row.StartDate, row.EndDate, row.VehicleId, row.LatePickupCompensatedAt }).SingleOrDefaultAsync(ct);
            var oldStatus = previous?.Status;
            var scheduleChanged = entry.State == EntityState.Added || previous == null || previous.StartDate != b.StartDate
                || previous.EndDate != b.EndDate || previous.VehicleId != b.VehicleId;
            var commits = RentalAvailabilityRules.CommittedStatuses.Contains(b.Status)
                && (oldStatus == null || !RentalAvailabilityRules.CommittedStatuses.Contains(oldStatus));
            var admits = scheduleChanged || (b.Status == "Approved" && oldStatus != "Approved") || commits;
            var handover = b.Status == "InProgress" && oldStatus is "DepositPaid" or "Confirmed";
            if (oldStatus != "Cancelled" && b.Status == "Cancelled" &&
                (b.CancellationSource is "ContractOverdue" or "OverdueNoShow" or "PaymentTimeout"
                    || b.CancellationSource == "Customer" && b.CancellationForfeitedAmount > 0m) &&
                await BookingRestrictionQuery.GetAsync(db, b, ct) != BookingRestriction.None)
                throw new ValidationException(["Đơn đang bị hạn chế, cần nhân viên kiểm tra trước khi hủy."]);
            var rescheduling = previous != null && (previous.VehicleId != b.VehicleId
                || previous.StartDate != b.StartDate || (b.EndDate > previous.EndDate &&
                    b.LatePickupCompensatedAt == previous.LatePickupCompensatedAt));
            if ((admits || handover) && RentalAvailabilityRules.BlockingStatuses.Contains(b.Status)
                && (entry.State == EntityState.Added || commits || handover || rescheduling || b.Status == "Approved" && oldStatus != "Approved"))
            {
                var restriction = await BookingRestrictionQuery.GetAsync(db, b, ct);
                if (restriction.Message() is string reason) throw new ValidationException([reason]);
            }
            if (!admits || !RentalAvailabilityRules.BlockingStatuses.Contains(b.Status)) continue;
            if (b.EndDate <= b.StartDate) throw new ValidationException(["Khoảng thời gian thuê không hợp lệ."]);
            if (entry.State == EntityState.Added && !await db.Vehicles.AsNoTracking()
                    .AnyAsync(v => v.Id == b.VehicleId && v.Status == VehicleStatus.Approved, ct))
                throw new ValidationException(["Xe hiện không đủ điều kiện cho thuê."]);
            // Deposit winners may cancel unpaid requests in their existing business transaction.
            var includeUnpaid = !commits;
            if (await VehicleAvailabilityQuery.UnavailableVehicleIds(db, b.StartDate, b.EndDate,
                    entry.State == EntityState.Added ? null : b.Id, includeUnpaid).AnyAsync(id => id == b.VehicleId, ct))
                throw new AppException(ErrorCode.BOOKING_OVERLAP);
        }
        foreach (var entry in blocks.Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            var block = entry.Entity;
            var start = RentalAvailabilityRules.InputToUtc(block.StartDate.ToDateTime(TimeOnly.MinValue));
            var end = RentalAvailabilityRules.InputToUtc(block.EndDate.AddDays(1).ToDateTime(TimeOnly.MinValue));
            if (await RentalAvailabilityRules.BlockingBookings(db.Bookings.AsNoTracking())
                .AnyAsync(b => b.VehicleId == block.VehicleId && b.StartDate < end && b.EndDate > start, ct))
                throw new AppException(ErrorCode.BLOCKED_DATE_OVERLAP_BOOKING);
        }
    }
}
