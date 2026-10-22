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
    DateTime CreatedAt,
    string? TargetUrl = null,
    string? ActorName = null,
    string? CorrelationId = null,
    string? Source = null,
    string? Outcome = null,
    string? UserAgent = null);

public record AuthActivityItem(
    string? Id,
    long? UserId,
    string? UserName,
    string Event,
    string? SessionId,
    string? IpAddress,
    string? DeviceType,
    DateTime Timestamp);
