namespace MoveVN.Application.Modules.Bookings.DTOs;

public static class BookingDateBasis
{
    public const string RentalPeriod = "RentalPeriod";
    public const string ScheduledPickup = "ScheduledPickup";
    public const string ScheduledReturn = "ScheduledReturn";
    public const string RecordedRental = "RecordedRental";
    public const string PickupConfirmed = "PickupConfirmed";
    public const string ActualReturn = "ActualReturn";
    public const string Created = "Created";
    public static readonly string[] Values = [RentalPeriod, ScheduledPickup, ScheduledReturn, RecordedRental, PickupConfirmed, ActualReturn, Created];
}

public sealed record BookingOperationsSummary(DateTime AsOfUtc, int Pending, int PickupToday, int ReturnToday, int Overdue);
