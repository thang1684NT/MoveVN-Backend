namespace MoveVN.Application.Modules.Admin.DTOs;

public class AdminUserRatingsDto
{
    public long UserId { get; set; }
    public string UserFullName { get; set; } = string.Empty;
    public string UserEmail { get; set; } = string.Empty;
    public int TotalReceived { get; set; }
    public int TotalWritten { get; set; }
    public decimal? AverageReceivedRating { get; set; }
    public decimal? AverageWrittenRating { get; set; }
    public List<AdminUserRatingItemDto> ReceivedAsOwner { get; set; } = [];
    public List<AdminUserRatingItemDto> ReceivedAsCustomer { get; set; } = [];
    public List<AdminUserRatingItemDto> WrittenAsOwner { get; set; } = [];
    public List<AdminUserRatingItemDto> WrittenAsCustomer { get; set; } = [];
}

public class AdminUserRatingItemDto
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public long ReviewerId { get; set; }
    public string ReviewerName { get; set; } = string.Empty;
    public string? ReviewerAvatar { get; set; }
    public long RevieweeId { get; set; }
    public string? RevieweeName { get; set; }
    public long? VehicleId { get; set; }
    public string? VehicleName { get; set; }
    public byte Rating { get; set; }
    public byte? CleanlinessScore { get; set; }
    public byte? AccuracyScore { get; set; }
    public byte? SupportScore { get; set; }
    public string? Comment { get; set; }
    public bool IsPublic { get; set; }
    // "Customer" = khách hàng, "Owner" = chủ xe (suy ra từ booking, không lưu trong DB).
    public string ReviewerRole { get; set; } = string.Empty;
    public string RevieweeRole { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}
