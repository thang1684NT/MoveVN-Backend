namespace MoveVN.Domain.Entities;

public class AiPromptTemplate
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Version { get; set; } = 1;
    public string? SystemPrompt { get; set; }
    public string? UserPromptTemplate { get; set; }
    public string? OutputSchema { get; set; }
    public bool IsActive { get; set; } = true;
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public AiTask? Task { get; set; }
}
