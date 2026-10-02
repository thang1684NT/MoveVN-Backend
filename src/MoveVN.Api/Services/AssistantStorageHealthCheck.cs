using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Api.Services;

public sealed class AssistantStorageHealthCheck(IServiceScopeFactory scopes, IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (configuration.GetValue<bool>("Assistant:StorageMaintenance")) return HealthCheckResult.Degraded("Assistant maintenance enabled.");
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<MongoAssistantDocuments>().EnsureReadyAsync(cancellationToken);
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var oldest = await db.AssistantSyncEvents.AsNoTracking().OrderBy(x => x.CreatedAt)
                .Select(x => (DateTime?)x.CreatedAt).FirstOrDefaultAsync(cancellationToken);
            return oldest < DateTime.UtcNow.AddMinutes(-5) ? HealthCheckResult.Degraded("Assistant sync is delayed.") : HealthCheckResult.Healthy();
        }
        catch (Exception) { return HealthCheckResult.Unhealthy("Assistant storage is unavailable."); }
    }
}
