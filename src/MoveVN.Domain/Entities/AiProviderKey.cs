namespace MoveVN.Domain.Entities;

public class AiProviderKey
{
    public long Id { get; set; }
    public long ProviderId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string ApiKeyEncrypted { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public int Priority { get; set; } = 100;
    public int? DailyLimit { get; set; }
    public int? MonthlyLimit { get; set; }
    public string? LastTestStatus { get; set; }
    public string? LastTestMessage { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public AiProvider? Provider { get; set; }
}
