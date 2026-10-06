using Hangfire;
using Microsoft.EntityFrameworkCore;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Api.Services;

public sealed class AssistantIndexJob(HttpAssistantClient client, AppDbContext db, IBackgroundJobClient jobs)
{
    [DisableConcurrentExecution(600)]
    public async Task RunAsync(CancellationToken ct)
    {
        var cursor = 0;
        while (true)
        {
            var result = await client.IndexPoliciesAsync(cursor, ct);
            if (!result.TryGetProperty("nextId", out var next) || next.ValueKind == System.Text.Json.JsonValueKind.Null) break;
            cursor = next.GetInt32();
        }
    }

    [DisableConcurrentExecution(600)]
    public async Task ReconcileVehiclesAsync(CancellationToken ct)
    {
        long cursor = 0;
        while (true)
        {
            var ids = await db.Vehicles.AsNoTracking().Where(v => v.Id > cursor && v.Status == "Approved")
                .OrderBy(v => v.Id).Select(v => v.Id).Take(100).ToListAsync(ct);
            if (ids.Count == 0) break;
            foreach (var id in ids) jobs.Enqueue<VehicleEmbeddingJob>(job => job.RunAsync(id, CancellationToken.None));
            cursor = ids[^1];
        }
    }
}
