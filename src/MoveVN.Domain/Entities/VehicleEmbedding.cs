namespace MoveVN.Domain.Entities;

public class VehicleEmbedding
{
    public long Id { get; set; }
    public long VehicleId { get; set; }
    public string EmbeddingModel { get; set; } = string.Empty;
    public int EmbeddingDimension { get; set; }
    public string EmbeddingText { get; set; } = string.Empty;
    public string Embedding { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public Vehicle Vehicle { get; set; } = null!;
}
