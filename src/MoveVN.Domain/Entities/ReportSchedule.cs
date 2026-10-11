namespace MoveVN.Domain.Entities;

public sealed class ReportSchedule
{
    public Guid Id { get; set; }
    public long CreatedBy { get; set; }
    public Guid TemplateId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Frequency { get; set; } = "weekly";
    public int Day { get; set; } = 1;
    public int Hour { get; set; } = 8;
    public bool Enabled { get; set; } = true;
    public DateTime NextRunAt { get; set; }
    public DateTime? LastRunAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
