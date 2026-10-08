namespace MoveVN.Application.Modules.Vehicles.DTOs;

public class VehicleAvailabilityResponse
{
    public long VehicleId { get; set; }
    public int TurnaroundMinutes { get; set; } = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.TurnaroundMinutes;
    public List<BusyPeriod> BusyPeriods { get; set; } = [];
}

public class BusyPeriod
{
    public DateTime? StartAt { get; set; }
    public DateTime? EndAt { get; set; }
    public DateTime? UnavailableFrom { get; set; }
    public DateTime? UnavailableUntil { get; set; }
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public string Type { get; set; } = ""; // booking, blocked, preparation
}
