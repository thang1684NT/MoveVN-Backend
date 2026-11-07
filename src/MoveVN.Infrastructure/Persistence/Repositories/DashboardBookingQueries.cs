using Microsoft.EntityFrameworkCore;

namespace MoveVN.Infrastructure.Persistence.Repositories;

internal static class DashboardBookingQueries
{
    internal static readonly string[] ActiveStatuses = ["Approved", "Confirmed", "DepositPaid", "InProgress", "Returning", "Returned"];

    // Never fall back to UpdatedAt: creating a dispute must not move a completed trip to another period.
    internal static IQueryable<CompletedDashboardBooking> CompletedForDashboard(this AppDbContext db, long? ownerId = null)
        => db.Bookings.AsNoTracking()
            .Where(b => b.Status == "Completed" && (!ownerId.HasValue || b.OwnerId == ownerId.Value))
            .Select(b => new CompletedDashboardBooking
            {
                CompletedAt = b.CompletedAt ?? db.BookingStatusHistory
                    .Where(h => h.BookingId == b.Id && h.ToStatus == "Completed")
                    .Select(h => (DateTime?)h.CreatedAt).Min(),
                TotalAmount = b.TotalAmount,
                PlatformFee = b.PlatformFee,
                DepositAmount = b.DepositAmount
            });
}

internal sealed class CompletedDashboardBooking
{
    public DateTime? CompletedAt { get; init; }
    public decimal TotalAmount { get; init; }
    public decimal PlatformFee { get; init; }
    public decimal DepositAmount { get; init; }
}
