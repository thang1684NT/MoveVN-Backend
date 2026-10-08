using FluentAssertions;
using Microsoft.Extensions.Options;
using MongoDB.Driver;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public sealed class AuditMongoFactAttribute : FactAttribute
{
    public AuditMongoFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("AUDIT_TEST_MONGO")))
            Skip = "Set AUDIT_TEST_MONGO to an isolated MongoDB test server (4.4+).";
    }
}

public class AuditMongoIntegrationTests
{
    [AuditMongoFact]
    public async Task LegacyContractPairs_ConsolidateBeforePaging_WithoutHidingAmbiguousOrDistinctEvents()
    {
        var name = "audit_test_" + Guid.NewGuid().ToString("N");
        var context = new MongoDbContext(Options.Create(new MongoDbSettings { ConnectionString = Environment.GetEnvironmentVariable("AUDIT_TEST_MONGO")!, DatabaseName = name }));
        try
        {
            var at = new DateTime(2026, 10, 7, 0, 0, 0, DateTimeKind.Utc);
            async Task History(long id, DateTime time, string status = "PendingSigning", string action = "Contract.SendForSigning") =>
                await context.ContractAuditLogs.InsertOneAsync(new ContractAuditLogDocument { ContractId = id, ActorId = 8, ActorRole = "Owner", ActorName = "Chủ xe", Action = action,
                    NewStatus = status, Note = "{ ContractNumber = HD-88, Version = 1.0 }", Timestamp = time });
            async Task Core(long id, DateTime time, string status = "PendingSigning", string? source = null, string? ip = null, string? old = null) =>
                await context.AuditLogs.InsertOneAsync(new AuditLogDocument { EntityType = "Contract", EntityId = id, ActorId = 8, ActorRole = "Owner", Action = "Contract.SendForSigning",
                    OldValue = old ?? "null", NewValue = System.Text.Json.JsonSerializer.Serialize(new { Status = status }), Timestamp = time, Source = source, IpAddress = ip });

            await History(1, at); await Core(1, at.AddMilliseconds(50)); // One proven dual-writer pair.
            await History(2, at); await Core(2, at.AddMilliseconds(50));
            await History(2, at.AddSeconds(3)); await Core(2, at.AddSeconds(3.05)); // Genuine repeated action: two rows remain.
            await History(3, at); await Core(3, at.AddMilliseconds(50)); await Core(3, at.AddMilliseconds(80)); // Ambiguous 2:1.
            await History(4, at); await History(4, at.AddMilliseconds(10)); await Core(4, at.AddMilliseconds(50)); // Ambiguous 1:2.
            await History(5, at, "Active"); await Core(5, at.AddMilliseconds(50)); // Different after states.
            await History(6, at); await Core(6, at.AddMilliseconds(50), source: "Business"); // Canonical events must remain.
            await History(7, at); await Core(7, at.AddMilliseconds(50), ip: "127.0.0.1"); // Preserve additional metadata.
            await History(8, at); await Core(8, at.AddMilliseconds(50), old: "Draft"); // Different before states.
            await History(9, at, action: "Contract.Create"); await Core(9, at.AddMilliseconds(50)); // Distinct actions.
            await History(10, at); await Core(10, at.AddSeconds(2)); // Outside pairing window.
            var reader = new AuditFeedReader(context);
            var feed = await reader.GetPagedAsync("Contract", null, null, null, 1, 100, default);
            var counts = feed.Items.GroupBy(d => d.EntityId).ToDictionary(g => g.Key!.Value, g => g.Count());
            counts.Should().BeEquivalentTo(new Dictionary<long, int> { [1] = 1, [2] = 2, [3] = 3, [4] = 3, [5] = 2, [6] = 2, [7] = 2, [8] = 2, [9] = 2, [10] = 2 });
            feed.Items.Single(d => d.EntityId == 1).Source.Should().Be("ContractHistory");
            feed.Items.Single(d => d.EntityId == 1).NewValue.Should().Contain("HD-88");
            feed.TotalCount.Should().Be(21);
            var lastPage = await reader.GetPagedAsync("Contract", null, null, null, 3, 10, default);
            lastPage.TotalCount.Should().Be(21); lastPage.Items.Should().ContainSingle();
            // Raw audit evidence is never deleted.
            (await context.AuditLogs.CountDocumentsAsync(FilterDefinition<AuditLogDocument>.Empty)).Should().Be(12);

            var midnight = new DateTime(2026, 10, 7, 17, 0, 0, DateTimeKind.Utc);
            await History(11, midnight.AddMilliseconds(-50)); await Core(11, midnight);
            var nextDay = await reader.GetPagedAsync("Contract", null, new DateTime(2026, 10, 8), new DateTime(2026, 10, 8), 1, 100, default);
            nextDay.TotalCount.Should().Be(1); nextDay.Items.Single().EntityId.Should().Be(11);
            nextDay.Items.Single().Source.Should().Be("Business");
        }
        finally { await context.Database.Client.DropDatabaseAsync(name); }
    }

    [AuditMongoFact]
    public async Task Feed_CountsBeyondFiveThousand_CombinesLegacySources_AndRetryDoesNotDuplicate()
    {
        var name = "audit_test_" + Guid.NewGuid().ToString("N");
        var context = new MongoDbContext(Options.Create(new MongoDbSettings { ConnectionString = Environment.GetEnvironmentVariable("AUDIT_TEST_MONGO")!, DatabaseName = name }));
        try
        {
            var at = DateTime.UtcNow.AddMinutes(-1);
            var docs = Enumerable.Range(0, 5100).Select(i => new AuditLogDocument { Id = MongoDB.Bson.ObjectId.GenerateNewId().ToString(),
                Action = "Booking.Create", EntityType = "Booking", EntityId = i + 1, Timestamp = at.AddMilliseconds(i), Source = "Business" }).ToList();
            await context.AuditLogs.InsertManyAsync(docs);
            await context.ContractAuditLogs.InsertOneAsync(new ContractAuditLogDocument { ContractId = 88, Action = "Contract.Sign", Timestamp = DateTime.UtcNow });
            await context.WithdrawalAuditLogs.InsertOneAsync(new WithdrawalAuditLogDocument { WithdrawalId = 99, Action = "Complete", NewStatus = "Completed", Timestamp = DateTime.UtcNow });
            await context.UserManagementAuditLogs.InsertOneAsync(new UserManagementAuditLogDocument { ActorId = 8, TargetUserId = 40, Action = "SuspendUser", Timestamp = DateTime.UtcNow });
            var reader = new AuditFeedReader(context);
            var all = await reader.GetPagedAsync(null, null, null, null, 256, 20, default);
            all.TotalCount.Should().Be(5103); all.Items.Should().HaveCount(3);
            (await reader.GetPagedAsync("Booking", null, null, null, 255, 20, default)).TotalCount.Should().Be(5100);
            var withdrawal = await reader.GetPagedAsync("WithdrawalRequest", "^Withdrawal\\.Complete$", null, null, 1, 20, default);
            withdrawal.TotalCount.Should().Be(1); withdrawal.Items.Single().Action.Should().Be("Withdrawal.Complete");
            var store = new MongoAuditEventStore(context);
            await store.AppendAsync(docs[0], default); await store.AppendAsync(docs[0], default);
            (await context.AuditLogs.CountDocumentsAsync(FilterDefinition<AuditLogDocument>.Empty)).Should().Be(5100);
        }
        finally { await context.Database.Client.DropDatabaseAsync(name); }
    }
}
