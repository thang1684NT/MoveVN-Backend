using MoveVN.Application.Common.Helpers;

namespace MoveVN.Infrastructure.Persistence.Repositories;

internal static class VehicleAvailabilityQuery
{
    public static IQueryable<long> UnavailableVehicleIds(AppDbContext db, DateTime start, DateTime end, long? excludeBookingId = null, bool includeUnpaid = true)
    {
        start = RentalAvailabilityRules.InputToUtc(start);
        end = RentalAvailabilityRules.InputToUtc(end);
        var (firstDay, lastDay) = RentalAvailabilityRules.OccupiedDates(start, end);
        var bufferedStart = RentalAvailabilityRules.PreparationStart(start);
        var bufferedEnd = RentalAvailabilityRules.ReadyAt(end);
        var statuses = includeUnpaid ? RentalAvailabilityRules.BlockingStatuses : RentalAvailabilityRules.CommittedStatuses;
        var booked = db.Bookings.Where(b => statuses.Contains(b.Status))
            .Select(b => new {
                b.Id, b.VehicleId, b.StartDate, b.EndDate,
                ActualStart = db.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "InProgress")
                    .Select(h => (DateTime?)h.CreatedAt).Min()
            })
            .Where(b => (b.ActualStart.HasValue && b.ActualStart.Value < b.StartDate ? b.ActualStart.Value : b.StartDate) < bufferedEnd
                && b.EndDate > bufferedStart && (!excludeBookingId.HasValue || b.Id != excludeBookingId.Value))
            .Select(b => b.VehicleId);
        // A returned booking releases the rental interval but retains its preparation hour.
        var preparing = db.Bookings.Where(b => RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status)
                && (!excludeBookingId.HasValue || b.Id != excludeBookingId.Value))
            .Select(b => new
            {
                b.VehicleId,
                ReturnAt = db.InspectionReports.Where(r => r.BookingId == b.Id && r.Type == "CheckOut")
                    .Select(r => r.ActualReturnAt).FirstOrDefault() ?? b.EndDate
            })
            .Where(b => b.ReturnAt < end && b.ReturnAt > bufferedStart)
            .Select(b => b.VehicleId);
        var blocked = db.BlockedDates.Where(b => b.StartDate <= lastDay && b.EndDate >= firstDay)
            .Select(b => b.VehicleId);
        return booked.Union(preparing).Union(blocked);
    }
}
