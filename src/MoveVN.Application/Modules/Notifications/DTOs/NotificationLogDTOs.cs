namespace MoveVN.Application.Modules.Notifications.DTOs;

public class EmailLogListItemResponse
{
    public long Id { get; set; }
    public string EmailType { get; set; } = string.Empty;
    public string RecipientEmail { get; set; } = string.Empty;
    public string? RecipientName { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; }
    public bool HasContent { get; set; }
    public string? LastError { get; set; }
    public long? EmailAccountId { get; set; }
    public string? EmailAccountCode { get; set; }
    public string? FromEmail { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
}

public class EmailLogDetailResponse : EmailLogListItemResponse
{
    public string? ContentPreview { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? ProcessingStartedAt { get; set; }
}

public class RevealEmailContentRequest
{
    public string PinCode { get; set; } = string.Empty;
}

public class InAppNotificationLogListItemResponse
{
    public long Id { get; set; }
    public long UserId { get; set; }
    public string RecipientName { get; set; } = string.Empty;
    public string RecipientEmail { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Channel { get; set; } = string.Empty;
    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime? SentAt { get; set; }
    public DateTime CreatedAt { get; set; }
}
