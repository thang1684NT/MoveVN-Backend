namespace MoveVN.Application.Modules.Reviews.DTOs;

public class AccountReviewQuery
{
    public string Direction { get; set; } = "received";

    public string? Role { get; set; }

    public byte? Rating { get; set; }

    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = 5;
}
