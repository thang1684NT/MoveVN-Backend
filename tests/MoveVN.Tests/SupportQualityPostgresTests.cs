using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using MoveVN.Application.Modules.SupportQuality;
using MoveVN.Infrastructure.Persistence.Migrations;
using MoveVN.Infrastructure.Services.SupportQuality;
using Microsoft.Extensions.Logging.Abstractions;

namespace MoveVN.Tests;

public sealed class SupportQualityPgFactAttribute : FactAttribute
{
    public SupportQualityPgFactAttribute() { if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SUPPORT_QUALITY_TEST_PG"))) Skip = "Set SUPPORT_QUALITY_TEST_PG to an isolated local test database."; }
}
public class SupportQualityPostgresTests
{
    [SupportQualityPgFact]
    public async Task Concurrent_first_responses_are_serialized_and_both_messages_persist()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        await using var a = f.IndependentContext(); await using var b = f.IndependentContext();
        var trackerA = new SupportQualityTracker(a, f.Clock); var trackerB = new SupportQualityTracker(b, f.Clock);
        async Task Reply(SupportQualityTracker tracker, MoveVN.Infrastructure.Persistence.AppDbContext db, long sender)
        {
            await using var lease = await tracker.BeginAsync(t.Id, default);
            var ticket = await db.SupportTickets.SingleAsync(x => x.Id == t.Id);
            await tracker.HumanResponseAsync(ticket, sender, default);
            db.TicketMessages.Add(new() { TicketId = t.Id, SenderId = sender, Message = "Human", CreatedAt = f.Clock.UtcNow });
            await db.SaveChangesAsync(); await lease.CommitAsync(default);
        }
        await Task.WhenAll(Reply(trackerA, a, 2), Reply(trackerB, b, 3));
        Assert.Equal(2, await f.Db.TicketMessages.CountAsync()); Assert.Equal(1, await f.Db.SupportSlaCycles.CountAsync());
        Assert.Contains((await f.Db.SupportSlaCycles.AsNoTracking().SingleAsync()).FirstResponderId, new long?[] { 2, 3 });
    }
    [SupportQualityPgFact]
    public async Task Concurrent_feedback_accepts_exactly_one_rating()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); var t = await f.AddTicketAsync();
        await f.Tickets.UpdateStatusAsync(t.Id, 2, new() { Status = "Resolved" });
        await using var a = f.IndependentContext(); await using var b = f.IndependentContext();
        async Task<bool> Rate(MoveVN.Infrastructure.Persistence.AppDbContext db)
        {
            try { await new SupportQualityService(db, new SupportQualityTracker(db, f.Clock), f.Clock).RateAsync(t.Id, 4, new(5, null), default); return true; }
            catch (SupportQualityException ex) { Assert.Equal(409, ex.StatusCode); return false; }
        }
        var result = await Task.WhenAll(Rate(a), Rate(b)); Assert.Single(result.Where(x => x));
        Assert.Equal(1, await f.Db.SupportTicketFeedback.CountAsync());
    }
    [SupportQualityPgFact]
    public async Task Two_workers_do_not_duplicate_reminders()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync(); await f.AddTicketAsync(); f.Clock.UtcNow = f.Clock.UtcNow.AddMinutes(61);
        await using var a = f.IndependentContext(); await using var b = f.IndependentContext();
        var workerA = new SupportQualityProcessor(a, new SupportQualityTracker(a, f.Clock), f.Notifications, f.Clock, NullLogger<SupportQualityProcessor>.Instance);
        var workerB = new SupportQualityProcessor(b, new SupportQualityTracker(b, f.Clock), f.Notifications, f.Clock, NullLogger<SupportQualityProcessor>.Instance);
        await Task.WhenAll(workerA.TickAsync(default), workerB.TickAsync(default));
        Assert.Equal(2, await f.Db.SupportSlaReminders.CountAsync(x => x.SentAt != null)); Assert.Equal(2, f.Notifications.Requests.Count);
        Assert.Equal(2, f.Notifications.Requests.Select(x => x.DeduplicationKey).Distinct().Count());
    }
    [SupportQualityPgFact]
    public async Task Migration_creates_only_module_tables_and_seeds_activation_when_applied()
    {
        await using var f = new SupportQualityFixture(); await f.InitializeAsync();
        await f.Db.Database.ExecuteSqlRawAsync("DROP TABLE \"SupportSlaReminders\", \"SupportTicketFeedback\", \"SupportSlaCycles\", \"SupportSlaPolicies\"");
        var migration = new AddSupportQuality { ActiveProvider = "Npgsql.EntityFrameworkCore.PostgreSQL" };
        Assert.Equal(4, migration.UpOperations.OfType<Microsoft.EntityFrameworkCore.Migrations.Operations.CreateTableOperation>().Count());
        Assert.DoesNotContain(migration.UpOperations, x => x is Microsoft.EntityFrameworkCore.Migrations.Operations.DropTableOperation or Microsoft.EntityFrameworkCore.Migrations.Operations.AddColumnOperation);
        foreach (var command in f.Db.GetService<IMigrationsSqlGenerator>().Generate(migration.UpOperations, f.Db.Model))
            await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
        var policies = await f.Db.SupportSlaPolicies.AsNoTracking().ToListAsync(); Assert.Equal(4, policies.Count);
        Assert.All(policies, p => Assert.True(Math.Abs((DateTime.UtcNow - p.ActivatedAt).TotalMinutes) < 2));
        var normal = policies.Single(x => x.Priority == "Normal"); Assert.Equal(120, normal.ResponseMinutes); Assert.Equal(1440, normal.ResolutionMinutes);
        var old = await f.AddTicketAsync(created: normal.ActivatedAt.AddMinutes(-1));
        Assert.False((await f.Service.TicketAsync(old.Id, 4, false, default)).Tracked);
    }
}
