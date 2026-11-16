using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class RemotePushTests
{
    [Fact]
    public async Task DiscoveryIncludesAllInAppTypesButExcludesEmailReadAndExpiredRecords()
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var now = DateTime.UtcNow;
        var types = new[] { "Booking", "SupportTicket", "Dispute", "Payment", "VehicleAvailability", "Broadcast" };
        db.Notifications.AddRange(types.Select((type, index) => new Notification
        { Id = index + 1, UserId = 12, Type = type, Channel = index % 2 == 0 ? "InApp" : "Both", CreatedAt = now }));
        db.Notifications.AddRange(
            new Notification { Id = 20, UserId = 12, Type = "Booking", Channel = "Email", CreatedAt = now },
            new Notification { Id = 21, UserId = 12, Type = "Booking", Channel = "InApp", CreatedAt = now, IsRead = true },
            new Notification { Id = 22, UserId = 12, Type = "Booking", Channel = "InApp", CreatedAt = now.AddDays(-2) });
        await db.SaveChangesAsync();
        var repo = new RemotePushRepository(db, new MongoDbContext(Options.Create(new MongoDbSettings())));
        var result = await repo.GetCandidatesAsync(0, now.AddDays(-1), default);
        Assert.Equal(types, result.Select(x => x.Type));
        Assert.Equal(2, (await repo.GetCandidatesAsync(4, now.AddDays(-1), default)).Count);
        Assert.Null(await repo.GetSessionAsync(12, null, default));
    }

    [Fact]
    public async Task DiscoveryDeduplicatesDevicesAndSkipsNonExpoTokens()
    {
        var repo = new Repository { Candidate = new Notification { Id = 42, UserId = 12, Type = "SupportTicket" } };
        var sender = new Sender();
        await Service(repo, sender).ProcessAsync(default);
        Assert.Single(repo.Enqueued);
        Assert.Equal(RemotePushService.DeliveryId(42, "ExpoPushToken[device]"), repo.Enqueued[0].Id);
        Assert.Equal("12", repo.Enqueued[0].UserId);
    }

    [Fact]
    public async Task AcceptedTicketIsOnlyCheckedForReceiptEvenAfterSessionOrNotificationChanges()
    {
        var repo = new Repository { Deliverable = false };
        repo.Jobs.Enqueue(new PushDeliveryDocument { Id = "job", NotificationId = 42, ReceiptId = "receipt-1", Status = "receipt" });
        var sender = new Sender();
        await Service(repo, sender).ProcessAsync(default);
        Assert.Equal(0, sender.SendCalls);
        Assert.Equal(1, sender.ReceiptCalls);
        Assert.Equal("sent", Assert.Single(repo.Saved).Status);
    }

    [Fact]
    public async Task AcceptedMessageWaitsForReceiptInsteadOfBeingMarkedDeliveredImmediately()
    {
        var repo = new Repository(); repo.Jobs.Enqueue(new PushDeliveryDocument { Id = "job", Token = "ExpoPushToken[device]" });
        await Service(repo, new Sender()).ProcessAsync(default);
        var saved = Assert.Single(repo.Saved);
        Assert.Equal("receipt", saved.Status);
        Assert.Equal("receipt-1", saved.ReceiptId);
        Assert.True(saved.NextAttemptAt > DateTime.UtcNow.AddMinutes(14));
    }

    [Fact]
    public async Task UnregisteredDeviceIsDeactivatedAndNotRetried()
    {
        var repo = new Repository(); repo.Jobs.Enqueue(new PushDeliveryDocument { Id = "job", Token = "ExpoPushToken[device]" });
        await Service(repo, new Sender { Result = new(false, Error: "DeviceNotRegistered") }).ProcessAsync(default);
        Assert.Equal("ExpoPushToken[device]", repo.Deactivated);
        Assert.Equal("failed", Assert.Single(repo.Saved).Status);
    }

    [Fact]
    public async Task ReadExpiredOrSignedOutNotificationsAreSkipped()
    {
        var repo = new Repository { Deliverable = false }; repo.Jobs.Enqueue(new PushDeliveryDocument { Id = "job" });
        var sender = new Sender();
        await Service(repo, sender).ProcessAsync(default);
        Assert.Equal(0, sender.SendCalls);
        Assert.Equal("skipped", Assert.Single(repo.Saved).Status);
    }

    [Fact]
    public async Task TemporaryReceiptFailureRetriesTheReceiptWithoutDiscardingItsId()
    {
        var repo = new Repository(); repo.Jobs.Enqueue(new PushDeliveryDocument { Id = "job", ReceiptId = "receipt-1", Status = "receipt", Attempts = 1 });
        var sender = new Sender { Result = new(false, Error: "ReceiptNotReady") };
        await Service(repo, sender).ProcessAsync(default);
        var saved = Assert.Single(repo.Saved);
        Assert.Equal("receipt", saved.Status);
        Assert.Equal("receipt-1", saved.ReceiptId);
        Assert.Equal(2, saved.Attempts);
        Assert.Null(saved.LeaseUntil);
        Assert.Equal(0, sender.SendCalls);
    }

    [Fact]
    public async Task RegistrationRequiresAnActiveSession()
    {
        var repo = new Repository(); var service = Service(repo, new Sender());
        Assert.False(await service.RegisterAsync(12, "jti", "device", "ExpoPushToken[device]", "ios", default));
        Assert.False(repo.Registered);
        repo.Session = "session";
        Assert.True(await service.RegisterAsync(12, "jti", "device", "ExpoPushToken[device]", "ios", default));
        Assert.True(repo.Registered);
    }

    [Fact]
    public async Task ProviderPayloadStaysBelowLimitAndRetainsInboxIdentityForOversizedContent()
    {
        var handler = new CaptureHandler();
        var sender = new ExpoPushSender(handler, new ConfigurationBuilder().Build());
        var result = await sender.SendAsync("ExpoPushToken[device]", new Notification
        {
            Id = 42, UserId = 12, Type = "SupportTicket", Title = new string('ệ', 500),
            Body = string.Concat(Enumerable.Repeat("🚘", 2000)), DataJson = new string('x', 3000)
        }, default);
        Assert.True(result.Success);
        Assert.True(Encoding.UTF8.GetByteCount(handler.Body!) <= 4000);
        using var payload = JsonDocument.Parse(handler.Body!);
        Assert.Equal("bookings", payload.RootElement.GetProperty("channelId").GetString());
        Assert.Equal(42, payload.RootElement.GetProperty("data").GetProperty("notificationId").GetInt64());
        Assert.Equal("12", payload.RootElement.GetProperty("data").GetProperty("userId").GetString());
    }

    private static RemotePushService Service(Repository repo, Sender sender) => new(repo, sender, NullLogger<RemotePushService>.Instance);

    private sealed class Sender : IRemotePushSender
    {
        public int SendCalls, ReceiptCalls;
        public RemotePushResult Result = new(true, "receipt-1");
        public Task<RemotePushResult> SendAsync(string token, Notification notification, CancellationToken ct) { SendCalls++; return Task.FromResult(Result); }
        public Task<RemotePushResult> GetReceiptAsync(string id, CancellationToken ct) { ReceiptCalls++; return Task.FromResult(Result); }
    }

    private sealed class Repository : IRemotePushRepository
    {
        public Notification? Candidate;
        public bool Deliverable = true, Registered;
        public string? Session, Deactivated;
        public Queue<PushDeliveryDocument> Jobs = new();
        public List<PushDeliveryDocument> Enqueued = [], Saved = [];
        public Task<string?> GetSessionAsync(long userId, string? jti, CancellationToken ct) => Task.FromResult(Session);
        public Task RegisterAsync(long userId, string session, string deviceId, string token, string platform, CancellationToken ct) { Registered = true; return Task.CompletedTask; }
        public Task UnregisterAsync(long userId, string deviceId, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<Notification>> GetCandidatesAsync(long after, DateTime since, CancellationToken ct) => Task.FromResult<IReadOnlyList<Notification>>(Candidate is not null && after < Candidate.Id ? [Candidate] : []);
        public Task<IReadOnlyList<string>> GetTokensAsync(Notification item, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>(["ExpoPushToken[device]", "ExpoPushToken[device]", "firebase-token"]);
        public Task EnqueueAsync(PushDeliveryDocument job, CancellationToken ct) { Enqueued.Add(job); return Task.CompletedTask; }
        public Task<PushDeliveryDocument?> LeaseAsync(DateTime now, CancellationToken ct) => Task.FromResult(Jobs.TryDequeue(out var job) ? job : null);
        public Task<Notification?> GetDeliverableAsync(PushDeliveryDocument job, CancellationToken ct) => Task.FromResult<Notification?>(Deliverable ? new Notification { Id = job.NotificationId } : null);
        public Task DeactivateTokenAsync(string token, CancellationToken ct) { Deactivated = token; return Task.CompletedTask; }
        public Task SaveDeliveryAsync(PushDeliveryDocument job, CancellationToken ct) { Saved.Add(job); return Task.CompletedTask; }
    }

    private sealed class CaptureHandler : HttpMessageHandler, IHttpClientFactory
    {
        public string? Body;
        public HttpClient CreateClient(string name) => new(this, false);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Body = await request.Content!.ReadAsStringAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":{\"status\":\"ok\",\"id\":\"receipt-1\"}}") };
        }
    }
}
