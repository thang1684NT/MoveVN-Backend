using System.Security.Claims;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MongoDB.Bson;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class AuditDurabilityTests
{
    internal static AuditExecutionContext Context() => new(new HttpContextAccessor { HttpContext = new DefaultHttpContext {
        TraceIdentifier = "request-audit-test", User = new ClaimsPrincipal(new ClaimsIdentity(new[] {
            new Claim(ClaimTypes.NameIdentifier, "8"), new Claim(ClaimTypes.Role, "Owner") }, "test")) } });
    private static AppDbContext Db(bool capture = true) => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options, capture ? Context() : null);
    private static AuditLogDocument Doc(AuditOutboxEvent row) => JsonSerializer.Deserialize<AuditLogDocument>(row.Payload)!;

    private class Store : IAuditEventStore
    {
        public bool Fail { get; set; }
        public Dictionary<string, AuditLogDocument> Docs { get; } = [];
        public Task AppendAsync(AuditLogDocument d, CancellationToken ct) {
            if (Fail) throw new InvalidOperationException("Mongo temporarily unavailable");
            Docs.TryAdd(d.Id!, d); return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task WalletAndLedgerSave_CapturesActualBalancesGeneratedIdsAndImmutableActorName()
    {
        await using var db = Db();
        db.Users.Add(new User { Id = 8, FullName = "Tên lúc thao tác", Email = "audit@test.invalid" });
        var wallet = new Wallet { UserId = 8 }; db.Wallets.Add(wallet); await db.SaveChangesAsync();
        wallet.Balance = 100_000; wallet.TotalEarned = 100_000;
        var tx = new WalletTransaction { WalletId = wallet.Id, Type = "TopUp", Amount = 100_000, BalanceAfter = 100_000, ReferenceId = 17, IdempotencyKey = "audit-topup" };
        db.WalletTransactions.Add(tx); await db.SaveChangesAsync();
        var events = (await db.AuditOutboxEvents.ToListAsync()).Select(Doc).ToList();
        var balance = events.Single(e => e.Action == "Wallet.BalanceChanged");
        JsonDocument.Parse(balance.OldValue!).RootElement.GetProperty("Balance").GetDecimal().Should().Be(0);
        JsonDocument.Parse(balance.NewValue!).RootElement.GetProperty("Balance").GetDecimal().Should().Be(100_000);
        var ledger = events.Single(e => e.Action == "Wallet.TransactionRecorded");
        JsonDocument.Parse(ledger.NewValue!).RootElement.GetProperty("Id").GetInt64().Should().Be(tx.Id);
        ledger.EntityId.Should().Be(wallet.Id); ledger.ActorId.Should().Be(8); ledger.ActorRole.Should().Be("Owner");
        ledger.CorrelationId.Should().Be("request-audit-test"); ledger.ActorName.Should().Be("Tên lúc thao tác");
        (await db.Users.SingleAsync()).FullName = "Tên đã đổi"; await db.SaveChangesAsync();
        (await db.AuditOutboxEvents.ToListAsync()).Select(Doc).Single(e => e.Action == "Wallet.TransactionRecorded").ActorName.Should().Be("Tên lúc thao tác");
        await db.SaveChangesAsync(); (await db.AuditOutboxEvents.CountAsync()).Should().Be(2);
    }

    [Fact]
    public async Task PaymentConfirmation_CapturesPendingToPaidAndGatewayReferences()
    {
        await using var db = Db(); var p = new Payment { PayerId = 40, Amount = 500_000, Type = "BookingDeposit", Status = "Pending", OrderCode = 123 };
        db.Payments.Add(p); await db.SaveChangesAsync();
        p.Status = "Paid"; p.GatewayTransactionId = "verified-link"; p.Gateway = "PayOS"; p.PaidAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        var e = (await db.AuditOutboxEvents.ToListAsync()).Select(Doc).Single(d => d.Action == "Payment.Updated");
        e.EntityId.Should().Be(p.Id); e.OldValue.Should().Contain("Pending"); e.NewValue.Should().Contain("Paid").And.Contain("verified-link").And.Contain("123");
    }

    [Fact]
    public async Task SaveWithoutAcceptingChanges_KeepsOriginalValuesUntilCallerAccepts()
    {
        await using var db = Db(); var wallet = new Wallet { UserId = 8 };
        db.Wallets.Add(wallet); await db.SaveChangesAsync();
        wallet.Balance = 100;
        await db.SaveChangesAsync(false);
        db.Entry(wallet).State.Should().Be(EntityState.Modified);
        db.Entry(wallet).OriginalValues.GetValue<decimal>("Balance").Should().Be(0);
        db.Entry(wallet).CurrentValues.GetValue<decimal>("Balance").Should().Be(100);
        (await db.AuditOutboxEvents.CountAsync()).Should().Be(1);
        db.ChangeTracker.AcceptAllChanges(); await db.SaveChangesAsync();
        (await db.AuditOutboxEvents.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task LegacySqlDisputeLog_IsQueuedOnce_AndAppearsAsDisputeForMongo()
    {
        await using var db = Db(); db.Users.Add(new User { Id = 8, FullName = "Chủ xe", Email = "owner@test.invalid" });
        db.AuditLogs.Add(new AuditLog { ActorId = 8, ActorRole = "Owner", EntityType = "Dispute", EntityId = 77, Action = "TrafficFinePaymentVerified", OldValue = "PaymentProofSubmitted", NewValue = "Resolved" });
        await db.SaveChangesAsync();
        var store = new Store(); var dispatcher = new AuditOutboxDispatcher(db, store, NullLogger<AuditOutboxDispatcher>.Instance);
        await dispatcher.ImportLegacyBatchAsync(default); (await db.AuditOutboxEvents.CountAsync()).Should().Be(1);
        await dispatcher.DeliverBatchAsync(default);
        store.Docs.Values.Single().EntityId.Should().Be(77); store.Docs.Values.Single().ActorName.Should().Be("Chủ xe");
    }

    [Fact]
    public async Task MongoFailure_RetainsPayloadAndRetriesWithoutChangingBalances()
    {
        await using var db = Db(false); var store = new Store { Fail = true };
        db.Enqueue(new AuditLogDocument { EntityType = "Wallet", EntityId = 8, Action = "Wallet.AdminAdjust", NewValue = "100000" });
        await db.SaveChangesAsync(); var eventId = Doc(await db.AuditOutboxEvents.SingleAsync()).Id;
        var dispatcher = new AuditOutboxDispatcher(db, store, NullLogger<AuditOutboxDispatcher>.Instance);
        await dispatcher.DeliverBatchAsync(default);
        var row = await db.AuditOutboxEvents.SingleAsync(); row.DeliveredAt.Should().BeNull(); row.Payload.Should().NotBeEmpty(); row.Attempts.Should().Be(1); row.NextAttemptAt.Should().BeAfter(DateTime.UtcNow);
        store.Fail = false; row.NextAttemptAt = DateTime.UtcNow.AddMinutes(-1); await db.SaveChangesAsync();
        await dispatcher.DeliverBatchAsync(default); row.DeliveredAt.Should().NotBeNull(); row.Payload.Should().BeEmpty();
        store.Docs.Should().ContainSingle(); store.Docs.Keys.Single().Should().Be(eventId);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        await dispatcher.DeliverBatchAsync(default); store.Docs.Should().ContainSingle();
    }

    [Fact]
    public async Task LegacyImport_IsRepeatable_WithStableEventIdentityAndUnknownHistoricalOutcome()
    {
        await using var db = Db(false); db.AuditLogs.Add(new AuditLog { ActorId = 40, Action = "DisputeCreated", EntityType = "Dispute", EntityId = 77 }); await db.SaveChangesAsync();
        var dispatcher = new AuditOutboxDispatcher(db, new Store(), NullLogger<AuditOutboxDispatcher>.Instance);
        await dispatcher.ImportLegacyBatchAsync(default); await dispatcher.ImportLegacyBatchAsync(default);
        (await db.AuditOutboxEvents.CountAsync()).Should().Be(1); var doc = Doc(await db.AuditOutboxEvents.SingleAsync());
        doc.Source.Should().Be("LegacySQL"); doc.Outcome.Should().Be("LegacyUnknown");
        (await new AuditDeliveryMonitor(db).GetPendingCountAsync(default)).Should().Be(1);
    }

    [Fact]
    public void MongoPipeline_CountsAllSourcesBeforePagingAndUsesVietnamCalendarBoundaries()
    {
        var stages = AuditFeedReader.BuildPipeline(null, null, new DateTime(2026, 10, 7), new DateTime(2026, 10, 7), 301, 20);
        stages.Count(s => s.Contains("$unionWith")).Should().Be(3);
        var bounds = stages.First(s => s.Contains("$match"))["$match"]["Timestamp"];
        bounds["$gte"].ToUniversalTime().Should().Be(new DateTime(2026, 10, 6, 17, 0, 0, DateTimeKind.Utc));
        bounds["$lt"].ToUniversalTime().Should().Be(new DateTime(2026, 10, 7, 17, 0, 0, DateTimeKind.Utc));
        stages.Last()["$facet"]["items"][0]["$skip"].ToInt64().Should().Be(6000);
        stages.Last()["$facet"]["total"][0]["$count"].AsString.Should().Be("count");
        stages.First(s => s.Contains("$sort"))["$sort"].AsBsonDocument.Names.Should().Equal("Timestamp", "_sortId");
        stages.Take(stages.Count - 1).Should().NotContain(s => s.Contains("$limit"));
        AuditFeedReader.BuildPipeline("Dispute", null, null, null, 1, 20).Should().NotContain(s => s.Contains("$unionWith"));
    }

    [Fact]
    public void LegacyContractConsolidation_RequiresUniqueMatchesInBothDirectionsBeforeCounting()
    {
        var stages = AuditFeedReader.BuildPipeline("Contract", null, null, null, 1, 20);
        var lookupIndex = stages.FindIndex(s => s.Contains("$lookup"));
        lookupIndex.Should().BeGreaterThan(0);
        lookupIndex.Should().BeLessThan(stages.FindIndex(s => s.Contains("$unionWith")));
        var lookup = stages[lookupIndex]["$lookup"];
        lookup["from"].AsString.Should().Be("contract_audit_logs");
        var reverse = lookup["pipeline"].AsBsonArray.Single(s => s.AsBsonDocument.Contains("$lookup"))["$lookup"];
        reverse["from"].AsString.Should().Be("audit_logs");
        reverse["pipeline"][1]["$limit"].AsInt32.Should().Be(2);
        var pairing = lookup["pipeline"][0]["$match"]["$expr"].ToJson();
        pairing.Should().Contain("Source").And.Contain("CorrelationId").And.Contain("OldValue").And.Contain("NewValue").And.Contain("Timestamp");
        AuditFeedReader.BuildPipeline("Booking", null, null, null, 1, 20).Should().NotContain(s => s.Contains("$lookup"));
        var dated = AuditFeedReader.BuildPipeline("Contract", null, new DateTime(2026, 10, 7), null, 1, 20);
        dated.First(s => s.Contains("$lookup"))["$lookup"]["pipeline"][0]["$match"].AsBsonDocument.Contains("Timestamp").Should().BeTrue();
    }

    [Fact]
    public void HistoricalWithdrawal_MapsStatusReasonActorNameAndNormalizedAction()
    {
        var bson = new BsonDocument { { "_id", ObjectId.GenerateNewId() }, { "WithdrawalId", 99L }, { "ActorId", 8L }, { "ActorName", "Chủ xe" },
            { "Action", "Complete" }, { "OldStatus", "Approved" }, { "NewStatus", "Completed" }, { "Note", "Đã đối chiếu giao dịch ngân hàng" }, { "Timestamp", DateTime.UtcNow } };
        var mapped = AuditFeedReader.Map(bson, "WithdrawalRequest", "WithdrawalHistory");
        mapped.Action.Should().Be("Withdrawal.Complete"); mapped.EntityId.Should().Be(99); mapped.ActorName.Should().Be("Chủ xe");
        mapped.OldValue.Should().Be("Approved"); mapped.NewValue.Should().Contain("Completed");
    }
}
