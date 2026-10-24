namespace MoveVN.Domain.Entities;

public class ReviewReply
{
    public long Id { get; set; }
    public long ReviewId { get; set; }
    public long ReplierId { get; set; }
    public string Comment { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public int Version { get; set; } = 1;

    public Review? Review { get; set; }
}
