namespace MoveVN.Application.Modules.AuditLogs.DTOs;

public record AuditLogItem(
    string? Id,
    long? ActorId,
    string? ActorRole,
    string Action,
    string EntityType,
    long? EntityId,
    string? OldValue,
    string? NewValue,
    string? IpAddress,
    DateTime CreatedAt);
