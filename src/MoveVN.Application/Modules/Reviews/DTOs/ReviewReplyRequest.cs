namespace MoveVN.Application.Modules.Reviews.DTOs;

public class ReviewReplyRequest
{
    public string Comment { get; set; } = string.Empty;
    public int? Version { get; set; }
}

public class ReviewReplyResponse
{
    public long Id { get; set; }
    public long ReviewId { get; set; }
    public long ReplierId { get; set; }
    public string ReplierName { get; set; } = string.Empty;
    public string? ReplierAvatar { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int Version { get; set; }
}
