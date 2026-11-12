namespace MoveVN.Domain.Entities;

public class EmailRoutingRule
{
    public long Id { get; set; }
    public string EmailType { get; set; } = string.Empty;
    public long? PrimaryEmailAccountId { get; set; }
    public EmailAccount? PrimaryEmailAccount { get; set; }
    public long? FallbackEmailAccountId { get; set; }
    public EmailAccount? FallbackEmailAccount { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
