namespace MoveVN.Application.Modules.Withdrawals.Interfaces;

public class WithdrawalAuditLogItem
{
    public long WithdrawalId { get; set; }
    public long ActorId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? OldStatus { get; set; }
    public string? NewStatus { get; set; }
    public string? Note { get; set; }
    public DateTime Timestamp { get; set; }
}

public interface IWithdrawalAuditLogService
{
    Task LogAsync(
        long withdrawalId,
        long actorId,
        string actorName,
        string actorRole,
        string action,
        string? oldStatus,
        string? newStatus,
        string? note = null,
        CancellationToken ct = default);

    Task<List<WithdrawalAuditLogItem>> GetByWithdrawalIdAsync(long withdrawalId, int limit = 50, CancellationToken ct = default);
}
