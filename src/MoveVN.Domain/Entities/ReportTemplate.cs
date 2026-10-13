namespace MoveVN.Domain.Entities;

public sealed class ReportTemplate
{
    public Guid Id { get; set; }
    public long CreatedBy { get; set; }
    public string Name { get; set; } = string.Empty;
    public string DefinitionJson { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
