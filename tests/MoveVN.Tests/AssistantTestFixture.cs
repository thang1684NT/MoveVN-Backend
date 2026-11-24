using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SupportTickets.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Migrations;
using MoveVN.Infrastructure.Persistence.Repositories.SupportTickets;
using MoveVN.Infrastructure.Services.Assistant;
using Npgsql;
using MoveVN.Infrastructure.Persistence.Mongo;
using Microsoft.Extensions.Options;

namespace MoveVN.Tests;

public sealed class AssistantPostgresFactAttribute : FactAttribute
{
    public AssistantPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB")) || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASSISTANT_TEST_MONGO")))
            Skip = "Set ASSISTANT_TEST_DB and ASSISTANT_TEST_MONGO to isolated PostgreSQL and replica-set MongoDB instances.";
    }
}

internal sealed class AssistantTestFixture : IAsyncDisposable
{
    private readonly string? schema;
    private readonly string? mongoDatabase;
    private readonly string? connection;
    private readonly string memory = Guid.NewGuid().ToString();
    public AssistantTestContext Db { get; }
    public IAssistantDocuments Documents { get; set; } = new MemoryAssistantDocuments();
    private MongoDbContext? mongo;
    public AssistantDocumentSession Session(AppDbContext? db = null) => new(db ?? Db, Documents, NullLogger<AssistantDocumentSession>.Instance);
    public FakeAssistantProvider Provider { get; } = new();
    public FakeAssistantNotifications Notifications { get; } = new();
    public TestAssistantScheduler Scheduler { get; } = new();
    public AssistantService Service(AppDbContext? db = null) => new(db ?? Db, Session(db), Scheduler, new SupportTicketRepository(db ?? Db));
    public AssistantProcessor Processor(AppDbContext? db = null) => new(db ?? Db, Session(db), Provider, Provider,
        Provider, Notifications, NullLogger<AssistantProcessor>.Instance);
    public SupportTicketService Tickets(AppDbContext? db = null) => new(new SupportTicketRepository(db ?? Db),
        Notifications, new NoCloudinary(), new AssistantTicketGuard(db ?? Db, Session(db)));

    private AssistantTestFixture(bool postgres)
    {
        if (postgres)
        {
            schema = "assistant_test_" + Guid.NewGuid().ToString("N");
            // Mongo database names are capped at 38 bytes; the schema name alone exceeds it.
            mongoDatabase = "assistant_" + Guid.NewGuid().ToString("N")[..12];
            var builder = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB"))
                { SearchPath = schema, Pooling = false };
            connection = builder.ConnectionString;
        }
        Db = NewDb();
    }

    public AssistantTestContext NewDb() => new(Options());
    private DbContextOptions<AppDbContext> Options()
    {
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        if (connection != null) builder.UseNpgsql(connection);
        else builder.UseInMemoryDatabase(memory).ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning));
        return builder.Options;
    }

    public static async Task<AssistantTestFixture> CreateAsync(bool postgres = false)
    {
        var fixture = new AssistantTestFixture(postgres);
        if (postgres)
        {
            var createSchema = "CREATE SCHEMA " + fixture.schema;
            await fixture.Db.Database.ExecuteSqlRawAsync(createSchema);
            await fixture.Db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            fixture.mongo = new MongoDbContext(Microsoft.Extensions.Options.Options.Create(new MongoDbSettings { ConnectionString = Environment.GetEnvironmentVariable("ASSISTANT_TEST_MONGO")!, DatabaseName = fixture.mongoDatabase! }));
            var documents = new MongoAssistantDocuments(fixture.mongo);
            await documents.EnsureReadyAsync(default);
            await documents.EnsureIndexesAsync(default);
            fixture.Documents = documents;
        }
        fixture.Db.Users.AddRange(Enumerable.Range(1, 4).Select(id => new User
        {
            Id = id, Email = $"assistant-{id}@test.invalid", FullName = $"Test {id}", Status = "Active"
        }));
        fixture.Db.Roles.AddRange(new Role { Id = 1, Name = "Customer" }, new Role { Id = 2, Name = "Staff" });
        fixture.Db.UserRoles.AddRange(new UserRole { UserId = 1, RoleId = 1 }, new UserRole { UserId = 2, RoleId = 1 },
            new UserRole { UserId = 3, RoleId = 2 }, new UserRole { UserId = 4, RoleId = 2 });
        fixture.Db.CmsPages.Add(new CmsPage { Id = 1, Title = "Rental policy", Slug = "rental-policy", Content = "Bring a valid driving license.", UpdatedBy = 3 });
        await fixture.Db.SaveChangesAsync();
        return fixture;
    }

    public async ValueTask DisposeAsync()
    {
        if (schema != null)
        {
            // Only remove this fixture's generated schema; never drop the supplied database.
            var dropSchema = "DROP SCHEMA " + schema + " CASCADE";
            await Db.Database.ExecuteSqlRawAsync(dropSchema);
        }
        if (mongo != null && mongoDatabase != null) await mongo.Database.Client.DropDatabaseAsync(mongoDatabase);
        await Db.DisposeAsync();
    }
}

internal class AssistantTestContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        var keep = new[] { typeof(User), typeof(Role), typeof(UserRole), typeof(SupportTicket), typeof(TicketMessage),
            typeof(CmsPage), typeof(AssistantNotification), typeof(AssistantSyncEvent), typeof(AssistantBusinessLink), typeof(AssistantConfirmation), typeof(AssistantOperationReceipt) };
        foreach (var type in builder.Model.GetEntityTypes().Select(x => x.ClrType).ToArray())
            if (!keep.Contains(type)) builder.Ignore(type);
    }
}

internal sealed class AssistantBaselineContext(DbContextOptions<AppDbContext> options) : AssistantTestContext(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Ignore<AssistantMessage>();
        builder.Ignore<AssistantConversation>();
        builder.Ignore<AssistantNotification>();
    }
}

internal sealed class TestAssistantScheduler : IAssistantScheduler
{
    public int Calls { get; private set; }
    public void WakeUp() => Calls++;
}

internal sealed class FakeAssistantProvider : IAssistantAiClient, IAssistantRetrievalClient, IAssistantTools, IAssistantEvidenceVerifier
{
    public int Completions { get; private set; }
    public Exception? Failure { get; set; }
    public Func<Task>? BeforeComplete { get; set; }
    public IReadOnlyList<AssistantRetrievalHit> Hits { get; set; } = [new(1, 1, "Bring a valid driving license.")];
    public AssistantCompletion Completion { get; set; } = new("Bring a valid driving license.", [new(1, 1)], false);
    public Task<AssistantPlan> PlanAsync(IReadOnlyList<AssistantHistoryItem> history, CancellationToken ct) =>
        Failure == null ? Task.FromResult(new AssistantPlan(history.Last().Content, [])) : Task.FromException<AssistantPlan>(Failure);
    public Task<IReadOnlyList<AssistantRetrievalHit>> RetrieveAsync(string query, CancellationToken ct) => Task.FromResult(Hits);
    public async Task<AssistantCompletion> CompleteAsync(AssistantGenerationRequest request, CancellationToken ct)
    {
        Completions++;
        if (BeforeComplete != null) await BeforeComplete();
        return Completion;
    }
    public Task<AssistantToolResult> ExecuteAsync(long userId, AssistantToolCall call, CancellationToken ct) => throw new NotSupportedException();
    public Task<AssistantVerification> VerifyAsync(string content, IReadOnlyList<AssistantSource> sources, CancellationToken ct) => Task.FromResult(new AssistantVerification(true, "SUPPORTED"));
}

internal sealed class FakeAssistantNotifications : INotificationService
{
    public List<CreateNotificationRequest> Sent { get; } = [];
    public bool Fail { get; set; }
    public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
    {
        if (Fail) throw new HttpRequestException("test delivery failure");
        Sent.Add(request);
        return Task.FromResult(new NotificationResponse { Id = Sent.Count });
    }
    public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotSupportedException();
    public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotSupportedException();
    public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class NoCloudinary : ICloudinaryService
{
    public Task<CloudinaryUploadResult> UploadAsync(Stream fileStream, string fileName, string folder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream fileStream, string fileName, string publicId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60) => throw new NotSupportedException();
    public Task DeleteAsync(string publicId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}
