using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

internal sealed class BookingOperationsRow
{
    public Booking Booking { get; init; } = null!;
    public DateTime? PickupConfirmedAt { get; init; }
    public DateTime? ActualReturnAt { get; init; }
    public decimal VerifiedPaid { get; init; }
}

// Shared SQL read model: no handover writes, no scheduled-time fallback, no per-row requests.
internal static class BookingOperationsQuery
{
    public static IQueryable<BookingOperationsRow> Rows(AppDbContext db, IQueryable<Booking> source) => source.Select(b => new BookingOperationsRow
    {
        Booking = b,
        PickupConfirmedAt = db.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "InProgress")
            .Select(h => (DateTime?)h.CreatedAt).Min(),
        ActualReturnAt = db.InspectionReports.Where(r => r.BookingId == b.Id && r.Type == "CheckOut")
            .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Select(r => r.ActualReturnAt).FirstOrDefault(),
        VerifiedPaid = db.Payments.Where(p => p.BookingId == b.Id
            && (p.Type == "BookingDeposit" || p.Type == "BookingDepositTopUp" || p.Type == "BookingBalance")
            && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.PartiallyRefunded))
            .Sum(p => (decimal?)(p.Amount > p.RefundedAmount ? p.Amount - p.RefundedAmount : 0m)) ?? 0m,
    });

    public static IQueryable<BookingOperationsRow> InQueue(IQueryable<BookingOperationsRow> rows, string? queue, DateTime now)
    {
        var today = DateOnly.FromDateTime(now.AddHours(7)).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);
        var tomorrow = today.AddDays(1);
        return queue switch
        {
            "Pending" => rows.Where(r => r.Booking.Status == "Pending"),
            "PickupToday" => rows.Where(r => r.Booking.StartDate >= today && r.Booking.StartDate < tomorrow
                && (r.Booking.Status == "Approved" || r.Booking.Status == "DepositPaid" || r.Booking.Status == "Confirmed") && r.PickupConfirmedAt == null),
            "ReturnToday" => rows.Where(r => r.Booking.EndDate >= today && r.Booking.EndDate < tomorrow
                && r.Booking.Status != "Cancelled" && r.Booking.Status != "Rejected"),
            "Overdue" => rows.Where(r => (r.Booking.Status == "InProgress" || r.Booking.Status == "Returning")
                && r.PickupConfirmedAt != null && r.ActualReturnAt == null && r.Booking.EndDate < now),
            _ => rows,
        };
    }

    public static IQueryable<BookingOperationsRow> InTimeRange(IQueryable<BookingOperationsRow> rows, BookingListRequest request, DateTime now)
    {
        var from = request.FromAt?.UtcDateTime;
        var to = request.ToAt?.UtcDateTime;
        var basis = request.DateBasis ?? BookingDateBasis.RentalPeriod;
        if (basis == BookingDateBasis.RecordedRental)
        {
            rows = rows.Where(r => r.PickupConfirmedAt != null && r.PickupConfirmedAt <= now
                // Checkout input is captured to the minute while the InProgress history
                // keeps the event timestamp to the second. Treat values in the same
                // displayed minute as equal (for example 20:06:48 -> 20:06:00).
                && (r.ActualReturnAt != null && (r.ActualReturnAt >= r.PickupConfirmedAt
                    || r.ActualReturnAt.Value.Year == r.PickupConfirmedAt!.Value.Year
                        && r.ActualReturnAt.Value.Month == r.PickupConfirmedAt.Value.Month
                        && r.ActualReturnAt.Value.Day == r.PickupConfirmedAt.Value.Day
                        && r.ActualReturnAt.Value.Hour == r.PickupConfirmedAt.Value.Hour
                        && r.ActualReturnAt.Value.Minute == r.PickupConfirmedAt.Value.Minute)
                    || r.ActualReturnAt == null && (r.Booking.Status == "InProgress" || r.Booking.Status == "Returning")));
            if (from.HasValue) rows = rows.Where(r => r.ActualReturnAt != null ? r.ActualReturnAt > from.Value : now >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.PickupConfirmedAt <= to.Value);
            return rows;
        }
        if (!from.HasValue && !to.HasValue) return rows;
        if (basis == BookingDateBasis.RentalPeriod)
        {
            if (from.HasValue) rows = rows.Where(r => r.Booking.EndDate >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.Booking.StartDate <= to.Value);
            return rows;
        }
        if (basis == BookingDateBasis.PickupConfirmed)
        {
            rows = rows.Where(r => r.PickupConfirmedAt != null);
            if (from.HasValue) rows = rows.Where(r => r.PickupConfirmedAt >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.PickupConfirmedAt <= to.Value);
        }
        else if (basis == BookingDateBasis.ActualReturn)
        {
            rows = rows.Where(r => r.ActualReturnAt != null);
            if (from.HasValue) rows = rows.Where(r => r.ActualReturnAt >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.ActualReturnAt <= to.Value);
        }
        else if (basis == BookingDateBasis.ScheduledPickup)
        {
            if (from.HasValue) rows = rows.Where(r => r.Booking.StartDate >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.Booking.StartDate <= to.Value);
        }
        else if (basis == BookingDateBasis.ScheduledReturn)
        {
            if (from.HasValue) rows = rows.Where(r => r.Booking.EndDate >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.Booking.EndDate <= to.Value);
        }
        else if (basis == BookingDateBasis.Created)
        {
            if (from.HasValue) rows = rows.Where(r => r.Booking.CreatedAt >= from.Value);
            if (to.HasValue) rows = rows.Where(r => r.Booking.CreatedAt <= to.Value);
        }
        return rows;
    }

    public static IQueryable<Booking> Order(AppDbContext db, IQueryable<Booking> source, BookingListRequest request, DateTime now)
    {
        if (request.SortBy == "Pickup") return source.OrderBy(b => b.StartDate).ThenByDescending(b => b.Id);
        if (request.SortBy == "Return") return source.OrderBy(b => b.EndDate).ThenByDescending(b => b.Id);
        if (request.SortBy == "Amount") return source.OrderByDescending(b => b.TotalAmount).ThenByDescending(b => b.Id);
        if (request.SortBy != "Priority") return source.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id);
        return Rows(db, source).OrderBy(r =>
            (r.Booking.Status == "InProgress" || r.Booking.Status == "Returning") && r.PickupConfirmedAt != null && r.ActualReturnAt == null && r.Booking.EndDate < now ? 0 :
            r.Booking.Status == "Returned" ? 1 : r.Booking.Status == "Returning" ? 2 :
            r.Booking.Status == "Approved" || r.Booking.Status == "DepositPaid" || r.Booking.Status == "Confirmed" ? 3 : r.Booking.Status == "Pending" ? 4 : 5)
            .ThenBy(r => r.Booking.StartDate).ThenByDescending(r => r.Booking.Id).Select(r => r.Booking);
    }
}
