namespace MoveVN.Domain.Entities;

public class AiTaskConfig
{
    public long Id { get; set; }
    public long TaskId { get; set; }
    public long ProviderId { get; set; }
    public long ModelId { get; set; }
    public string? StepModel { get; set; }
    public long? ProviderKeyId { get; set; }
    public long? PromptTemplateId { get; set; }
    public decimal Temperature { get; set; }
    public decimal TopP { get; set; } = 1;
    public int? TopK { get; set; }
    public int? MaxTokens { get; set; }
    public string? StopSequences { get; set; }
    public string ResponseFormat { get; set; } = "json_object";
    public bool IsActive { get; set; } = true;
    public int Priority { get; set; } = 100;
    public int FallbackOrder { get; set; } = 1;
    public int TimeoutSeconds { get; set; } = 30;
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public AiTask? Task { get; set; }
    public AiProvider? Provider { get; set; }
    public AiModel? Model { get; set; }
    public AiProviderKey? ProviderKey { get; set; }
    public AiPromptTemplate? PromptTemplate { get; set; }
}
