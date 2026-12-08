namespace MoveVN.Application.Modules.Reviews.DTOs;

public class AccountReviewResponse : ReviewResponse
{
    public string RevieweeName { get; set; } = string.Empty;
    public string? RevieweeAvatar { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public string BookingRole { get; set; } = string.Empty;
    public string? VehicleName { get; set; }
}
