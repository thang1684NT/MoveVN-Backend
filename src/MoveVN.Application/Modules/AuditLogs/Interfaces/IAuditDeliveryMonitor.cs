namespace MoveVN.Application.Modules.AuditLogs.Interfaces;

public interface IAuditDeliveryMonitor
{
    Task<int> GetPendingCountAsync(CancellationToken ct);
}
