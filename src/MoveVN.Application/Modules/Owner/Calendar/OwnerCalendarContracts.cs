using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Owner.Calendar;

public sealed class OwnerCalendarRequest
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? Keyword { get; set; }
    public string? VehicleType { get; set; }
    public string? State { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public (DateOnly From, DateOnly To) Validate(DateTime now)
    {
        var from = FromDate ?? RentalAvailabilityRules.VietnamDate(now);
        var to = ToDate ?? from.AddDays(6);
        if (from.Year < 2000 || to.Year > 2100 || to < from || to.DayNumber - from.DayNumber >= 62)
            throw new ArgumentException("Chọn khoảng ngày hợp lệ từ năm 2000 đến 2100, tối đa 62 ngày.");
        if (Page is < 1 or > 100000 || PageSize is < 1 or > 50 || Keyword?.Length > 100
            || VehicleType is not (null or "" or "Car" or "Motorbike")
            || State is not (null or "" or "Available" or "Rented" or "Reserved" or "Pending" or "Preparing" or "Blocked" or "Unavailable" or "Overdue"))
            throw new ArgumentException("Bộ lọc hoặc phân trang không hợp lệ.");
        return (from, to);
    }
}

public sealed class OwnerCalendarResponse
{
    public DateOnly FromDate { get; init; }
    public DateOnly ToDate { get; init; }
    public DateTime GeneratedAt { get; init; }
    public string TimeZone { get; init; } = "Asia/Ho_Chi_Minh";
    public int TurnaroundMinutes { get; init; } = RentalAvailabilityRules.TurnaroundMinutes;
    public required OwnerCalendarSummary Summary { get; init; }
    public required PagedResult<OwnerCalendarVehicle> Vehicles { get; init; }
}

public sealed record OwnerCalendarSummary(int Vehicles, int Available, int Rented, int Blocked, int Overdue, int PickupsNext24Hours, int ReturnsNext24Hours);
public sealed record OwnerCalendarEvent(string Id, string Kind, DateTime StartAt, DateTime EndAt, long? BookingId,
    string? BookingCode, string? BookingStatus, string Label, bool EstimatedReturn = false);
public sealed class OwnerCalendarVehicle
{
    public long VehicleId { get; init; }
    public string Name { get; init; } = "";
    public string LicensePlate { get; init; } = "";
    public string VehicleType { get; init; } = "";
    public string ListingStatus { get; init; } = "";
    public string NowState { get; init; } = "";
    public long? ActiveBookingId { get; init; }
    public string? ActiveBookingCode { get; init; }
    public List<OwnerCalendarEvent> Events { get; init; } = [];
}
public interface IOwnerCalendarService
{
    Task<OwnerCalendarResponse> GetAsync(long ownerId, OwnerCalendarRequest request, CancellationToken ct = default);
}
