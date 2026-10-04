using MoveVN.Application.Common.Helpers;

namespace MoveVN.Infrastructure.Persistence.Repositories;

internal static class VehicleAvailabilityQuery
{
    public static IQueryable<long> UnavailableVehicleIds(AppDbContext db, DateTime start, DateTime end, long? excludeBookingId = null)
    {
        start = RentalAvailabilityRules.InputToUtc(start);
        end = RentalAvailabilityRules.InputToUtc(end);
        var (firstDay, lastDay) = RentalAvailabilityRules.OccupiedDates(start, end);
        var booked = RentalAvailabilityRules.BlockingBookings(db.Bookings)
            .Where(b => (b.StartDate < end || b.Status == "InProgress" && db.BookingStatusHistory.Any(
                    h => h.BookingId == b.Id && h.ToStatus == "InProgress" && h.CreatedAt < end)) && b.EndDate > start
                && (!excludeBookingId.HasValue || b.Id != excludeBookingId.Value))
            .Select(b => b.VehicleId);
        var blocked = db.BlockedDates.Where(b => b.StartDate <= lastDay && b.EndDate >= firstDay)
            .Select(b => b.VehicleId);
        return booked.Union(blocked);
    }
}
