using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Admin.DTOs;

public class AdminUserBookingsDto
{
    public long UserId { get; set; }
    public string UserFullName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public AdminUserBookingSummaryDto Summary { get; set; } = new();
    public List<BookingResponse> Items { get; set; } = [];
    public int TotalCount { get; set; }
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages => (int)Math.Ceiling((double)TotalCount / Math.Max(PageSize, 1));
}

public class AdminUserBookingSummaryDto
{
    public int Total { get; set; }
    public int AsCustomer { get; set; }
    public int AsOwner { get; set; }
    public int Completed { get; set; }
    public int Cancelled { get; set; }
    public decimal TotalAmount { get; set; }
}

public class AdminUserActivitySummaryDto
{
    public int TotalBookingCount { get; set; }
    public int BookingCountAsCustomer { get; set; }
    public int BookingCountAsOwner { get; set; }
    public int RatingCountReceived { get; set; }
    public int RatingCountWritten { get; set; }
    public decimal? AverageRatingReceived { get; set; }
}
