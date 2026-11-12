namespace MoveVN.Application.Modules.EmailAccounts.DTOs;

public class EmailAccountResponse
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public string? ReplyToEmail { get; set; }
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; }
    public bool EnableSsl { get; set; }
    public string? SmtpUsername { get; set; }
    public bool HasPassword { get; set; }
    public int DailyQuota { get; set; }
    public int SentToday { get; set; }
    public int RemainingQuota { get; set; }
    public DateTime QuotaResetAt { get; set; }
    public bool IsActive { get; set; }
    public DateTime? LastTestedAt { get; set; }
    public string? LastTestResult { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<string> Purposes { get; set; } = [];
}

public class EmailAccountOptionResponse
{
    public long Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public int DailyQuota { get; set; }
    public int RemainingQuota { get; set; }
}

public class CreateEmailAccountRequest
{
    public string Code { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = string.Empty;
    public string? ReplyToEmail { get; set; }
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? SmtpUsername { get; set; }
    public string? SmtpPassword { get; set; }
    public int DailyQuota { get; set; } = 500;
    public bool IsActive { get; set; } = true;
}

public class UpdateEmailAccountRequest : CreateEmailAccountRequest
{
}

public class SetEmailAccountStatusRequest
{
    public bool IsActive { get; set; }
}

public class TestEmailAccountRequest
{
    public string ToEmail { get; set; } = string.Empty;
}

public class EmailRoutingRuleResponse
{
    public string EmailType { get; set; } = string.Empty;
    public long? PrimaryEmailAccountId { get; set; }
    public string? PrimaryEmailAccountName { get; set; }
    public string? PrimaryFromEmail { get; set; }
    public long? FallbackEmailAccountId { get; set; }
    public string? FallbackEmailAccountName { get; set; }
    public string? FallbackFromEmail { get; set; }
}

public class UpdateEmailRoutingRuleRequest
{
    public long? PrimaryEmailAccountId { get; set; }
    public long? FallbackEmailAccountId { get; set; }
}
