using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

internal static class BookingRestrictionQuery
{
    public static async Task<BookingRestriction> GetAsync(AppDbContext db, Booking booking, CancellationToken ct)
    {
        var state = await db.Vehicles.AsNoTracking()
            .Where(v => v.Id == booking.VehicleId && v.OwnerId == booking.OwnerId)
            .Select(v => new
            {
                Vehicle = v,
                OwnerActive = db.Users.Any(u => u.Id == booking.OwnerId && u.Status == "Active"),
                CustomerActive = db.Users.Any(u => u.Id == booking.CustomerId && u.Status == "Active")
            }).SingleOrDefaultAsync(ct);

        if (state == null) return BookingRestriction.Vehicle;
        var verified = false;
        if (state.Vehicle.Status == VehicleStatus.Pending)
        {
            var through = DateOnly.FromDateTime(booking.EndDate.AddHours(7));
            verified = await db.VehicleDocuments.AnyAsync(d =>
                d.VehicleId == booking.VehicleId && d.IsCurrent && d.Verified &&
                d.VerificationStatus == VehicleDocumentVerificationStatus.Verified &&
                (d.ExpiryDate == null || d.ExpiryDate >= through), ct);
        }
        var restriction = BookingModeration.Evaluate(state.Vehicle, state.OwnerActive, state.CustomerActive, verified, booking.Id == 0);
        // After pickup time, an unresolved moderation ticket also protects the booking
        // if the listing or account was restored after the scheduled handover.
        if (restriction == BookingRestriction.None && booking.Id != 0 && booking.BeforeHandover()
            && booking.StartDate <= DateTime.UtcNow && await db.SupportTickets.AnyAsync(t =>
                t.BookingId == booking.Id && (t.Status == "Open" || t.Status == "InProgress") &&
                t.Subject.EndsWith(BookingModeration.PickupReviewTicketSubject), ct))
            return BookingRestriction.ReviewRequired;
        return restriction;
    }
}
