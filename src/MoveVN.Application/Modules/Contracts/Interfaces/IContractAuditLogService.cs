namespace MoveVN.Application.Modules.Contracts.Interfaces;

public class ContractAuditLogItem
{
    public long ContractId { get; set; }
    public long? ActorId { get; set; }
    public string ActorName { get; set; } = string.Empty;
    public string ActorRole { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string? OldStatus { get; set; }
    public string? NewStatus { get; set; }
    public string? Note { get; set; }
    public DateTime Timestamp { get; set; }
}

public interface IContractAuditLogService
{
    Task LogAsync(
        long contractId,
        long? actorId,
        string actorName,
        string actorRole,
        string action,
        string? oldStatus,
        string? newStatus,
        string? note = null,
        CancellationToken ct = default);

    Task<List<ContractAuditLogItem>> GetByContractIdAsync(long contractId, int limit = 100, CancellationToken ct = default);
}
