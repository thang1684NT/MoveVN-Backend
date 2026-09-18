namespace MoveVN.Domain.Entities;

public class AiModel
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public string ModelCode { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ModelType { get; set; } = "chat";
    public int? ContextWindow { get; set; }
    public int? MaxOutputTokens { get; set; }
    public bool SupportsJson { get; set; }
    public bool SupportsStreaming { get; set; }
    public bool SupportsTools { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public AiProvider? Provider { get; set; }
}
