using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

public sealed class MongoAuditLogService(AppDbContext db, AuditFeedReader reader, AuditExecutionContext context) : IAuditLogService
{
    public IDisposable SuppressAutomaticCapture(string entityType, long entityId)
        => context.SuppressAutomaticCapture(entityType, entityId);

    public async Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId,
        object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
    {
        var name = actorId is > 0 ? await db.Users.AsNoTracking().Where(u => u.Id == actorId).Select(u => u.FullName).FirstOrDefaultAsync(ct) : null;
        db.Enqueue(new AuditLogDocument {
            ActorId = actorId, ActorName = name?.Trim(), ActorRole = actorRole == "System" && actorId == context.ActorId && actorId.HasValue ? context.ActorRole : actorRole, Action = action,
            EntityType = entityType, EntityId = entityId, OldValue = Encode(oldValue), NewValue = Encode(newValue),
            IpAddress = ipAddress ?? context.IpAddress, UserAgent = context.UserAgent, CorrelationId = context.CorrelationId,
        });
        await db.SaveChangesAsync(ct);
    }
    private static string? Encode(object? value) => value is null ? null : value is string text ? text : JsonSerializer.Serialize(value);
    public Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(string? entityType, string? action,
        DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
        => reader.GetPagedAsync(entityType, action, from, to, page, pageSize, ct);
}
