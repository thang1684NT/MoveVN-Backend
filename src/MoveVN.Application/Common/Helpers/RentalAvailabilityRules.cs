using MoveVN.Domain.Entities;

namespace MoveVN.Application.Common.Helpers;

/// <summary>One time zone and booking occupancy policy for rental search and calendars.</summary>
public static class RentalAvailabilityRules
{
    public const int TurnaroundMinutes = 60;
    public static readonly string[] BlockingStatuses = ["Pending", "Approved", "DepositPaid", "Confirmed", "InProgress", "Returning"];
    public static readonly string[] CommittedStatuses = ["DepositPaid", "Confirmed", "InProgress", "Returning"];
    public static readonly string[] ReturnedStatuses = ["Returned", "Completed"];
    public static DateTime PreparationStart(DateTime startUtc) => startUtc.AddMinutes(-TurnaroundMinutes);
    public static DateTime ReadyAt(DateTime endUtc) => endUtc.AddMinutes(TurnaroundMinutes);
    public static IQueryable<Booking> BlockingBookings(IQueryable<Booking> bookings) =>
        bookings.Where(b => BlockingStatuses.Contains(b.Status));

    // Browser datetime-local inputs represent Vietnam wall time. Stored timestamps
    // and ISO timestamps carrying an offset already represent an absolute instant.
    public static DateTime InputToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => new DateTimeOffset(value, TimeSpan.FromHours(7)).UtcDateTime
    };

    public static DateOnly VietnamDate(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));

    // Rentals occupy [start, end): returning at midnight does not occupy that day.
    public static (DateOnly Start, DateOnly End) OccupiedDates(DateTime startUtc, DateTime endUtc) =>
        (VietnamDate(startUtc), VietnamDate(endUtc.AddTicks(-1)));
}
