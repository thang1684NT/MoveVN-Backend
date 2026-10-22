namespace MoveVN.Domain.Entities;

public class SupportSlaPolicy
{
    public string Priority { get; set; } = "Normal";
    public bool Enabled { get; set; } = true;
    public int ResponseMinutes { get; set; }
    public int ResolutionMinutes { get; set; }
    public int WarningMinutes { get; set; }
    public DateTime ActivatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public long? UpdatedBy { get; set; }
    public Guid Version { get; set; }
}

// Each reopening creates a new cycle; completed measurements are never overwritten.
public class SupportSlaCycle
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long TicketId { get; set; }
    public int Number { get; set; } = 1;
    public string Priority { get; set; } = "Normal";
    public DateTime StartedAt { get; set; }
    public DateTime ResponseDueAt { get; set; }
    public DateTime ResolutionDueAt { get; set; }
    public int WarningMinutes { get; set; }
    public DateTime? FirstResponseAt { get; set; }
    public long? FirstResponderId { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public long? ResolvedBy { get; set; }
    public DateTime? NextReminderScanAt { get; set; }
}

public class SupportTicketFeedback
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public long TicketId { get; set; }
    public int CycleNumber { get; set; }
    public long UserId { get; set; }
    public long? StaffId { get; set; }
    public int Rating { get; set; }
    public string Comment { get; set; } = "";
    public DateTime CreatedAt { get; set; }
}

public class SupportSlaReminder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid CycleId { get; set; }
    public string Kind { get; set; } = "";
    public long RecipientId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime? RetryAt { get; set; }
    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseUntil { get; set; }
    public int Attempts { get; set; }
}
