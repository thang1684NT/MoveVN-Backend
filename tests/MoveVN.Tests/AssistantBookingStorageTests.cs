using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Mongo;
using MoveVN.Infrastructure.Services.Assistant;
using Npgsql;

namespace MoveVN.Tests;

public class AssistantBookingStorageTests
{
    [AssistantPostgresFact]
    public async Task Physical_return_update_marks_all_properties_without_readmitting_schedule()
    {
        await using var f = await Fixture.CreateAsync();
        await using var db = f.NewDb();
        var now = DateTime.UtcNow;
        db.Bookings.Add(new Booking { Id = 201, CustomerId = 1, OwnerId = 1, VehicleId = 12, Status = "DepositPaid",
            StartDate = now.AddDays(1), EndDate = now.AddDays(2) });
        await db.SaveChangesAsync();
        db.Bookings.Add(new Booking { Id = 202, CustomerId = 1, OwnerId = 1, VehicleId = 12, Status = "InProgress",
            StartDate = now.AddDays(-2), EndDate = now.AddDays(-1) });
        await db.SaveChangesAsync();
        var previous = await db.Bookings.SingleAsync(b => b.Id == 202);
        previous.Status = "Returning";
        db.Bookings.Update(previous); // Repository.Update's actual behavior.
        db.InspectionReports.Add(new InspectionReport { BookingId = previous.Id, Type = "CheckOut", ActualReturnAt = now });
        await db.SaveChangesAsync();
        (await db.Bookings.SingleAsync(b => b.Id == 201)).Status.Should().Be("DepositPaid");
        (await db.InspectionReports.SingleAsync()).ActualReturnAt.Should().BeCloseTo(now, TimeSpan.FromMilliseconds(1));
    }

    [AssistantPostgresFact]
    public async Task Concurrent_confirmation_commits_one_booking_and_one_consumed_result()
    {
        await using var f = await Fixture.CreateAsync();
        var prepared = await f.PrepareAsync();
        async Task<ConfirmActionResponse> Confirm()
        {
            await using var db = f.NewDb();
            return await f.Service(db).ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        }
        var results = await Task.WhenAll(Confirm(), Confirm());
        results.Select(x => x.BookingId).Distinct().Should().ContainSingle();
        await using var verify = f.NewDb();
        (await verify.Bookings.CountAsync()).Should().Be(1);
        (await verify.AssistantConfirmations.SingleAsync()).ConsumedAt.Should().NotBeNull();
        (await verify.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    [AssistantPostgresFact]
    public async Task Confirmation_replays_after_mongo_outage_and_repairs_draft_on_restart()
    {
        await using var f = await Fixture.CreateAsync();
        var prepared = await f.PrepareAsync();
        f.Documents.FailBefore = true;
        await using (var db = f.NewDb())
        {
            var first = await f.Service(db).ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
            first.Status.Should().Be("PaymentPending");
            var repeated = await f.Service(db).ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
            repeated.BookingId.Should().Be(first.BookingId);
            (await db.Bookings.CountAsync()).Should().Be(1);
            (await db.AssistantSyncEvents.CountAsync()).Should().Be(1);
        }
        f.Documents.FailBefore = false;
        await using var recovered = f.NewDb();
        await f.Session(recovered).SweepAsync(default);
        (await f.Service(recovered).GetAsync(f.ConversationId, 1, default))!.Status.Should().Be("PaymentPending");
        (await recovered.AssistantSyncEvents.CountAsync()).Should().Be(0);
    }

    [AssistantPostgresFact]
    public async Task Sql_failure_rolls_back_booking_and_token_and_leaves_mongo_draft_unchanged()
    {
        await using var f = await Fixture.CreateAsync();
        var prepared = await f.PrepareAsync();
        await using (var db = f.NewDb())
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE assistant_sync_outbox ADD CONSTRAINT reject_projection CHECK(false)");
            await FluentActions.Awaiting(() => f.Service(db).ConfirmAsync(prepared.ConfirmToken!, 1, new(), default)).Should().ThrowAsync<DbUpdateException>();
        }
        await using var verify = f.NewDb();
        (await verify.Bookings.CountAsync()).Should().Be(0);
        (await verify.AssistantConfirmations.SingleAsync()).ConsumedAt.Should().BeNull();
        (await f.Service(verify).GetAsync(f.ConversationId, 1, default))!.Status.Should().Be("AwaitingConfirm");
    }

    [AssistantPostgresFact]
    public async Task Changed_quote_roundtrips_through_bson_and_requires_new_confirmation()
    {
        await using var f = await Fixture.CreateAsync();
        var prepared = await f.PrepareAsync();
        f.Price = 1400000;
        await using var db = f.NewDb();
        var changed = await f.Service(db).ConfirmAsync(prepared.ConfirmToken!, 1, new(), default);
        changed.Status.Should().Be("PriceChanged");
        (await db.Bookings.CountAsync()).Should().Be(0);
        var completed = await f.Service(db).ConfirmAsync(changed.Draft!.ConfirmToken!, 1, new(true), default);
        completed.Status.Should().Be("PaymentPending");
        (await db.Bookings.SingleAsync()).TotalAmount.Should().Be(f.Price);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly string schema = "assistant_booking_" + Guid.NewGuid().ToString("N");
        private readonly string connection;
        private readonly MongoDbContext mongo;
        public AssistantStorageTests.FaultingDocuments Documents { get; }
        public Guid ConversationId { get; } = Guid.NewGuid();
        public decimal Price { get; set; } = 1000000;
        private Fixture()
        {
            connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("ASSISTANT_TEST_DB")) { SearchPath = schema, Pooling = false }.ConnectionString;
            mongo = new MongoDbContext(Options.Create(new MongoDbSettings { ConnectionString = Environment.GetEnvironmentVariable("ASSISTANT_TEST_MONGO")!, DatabaseName = schema }));
            Documents = new(new MongoAssistantDocuments(mongo));
        }
        public BookingContext NewDb() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
        public AssistantDocumentSession Session(AppDbContext db) => new(db, Documents, NullLogger<AssistantDocumentSession>.Instance);
        public static async Task<Fixture> CreateAsync()
        {
            var f = new Fixture();
            await using var db = f.NewDb();
            await db.Database.ExecuteSqlRawAsync("CREATE SCHEMA " + f.schema);
            await db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
            await new MongoAssistantDocuments(f.mongo).EnsureIndexesAsync(default);
            db.Users.Add(new User { Id = 1, Email = "booking@test.invalid", FullName = "Test", Status = "Active" });
            db.Roles.Add(new Role { Id = 1, Name = "Customer" });
            db.UserRoles.Add(new UserRole { UserId = 1, RoleId = 1 });
            db.Vehicles.Add(new Vehicle { Id = 12, OwnerId = 1, Status = "Approved", Address = "Pickup", DepositPercent = 20 });
            await db.SaveChangesAsync();
            await f.Documents.ApplyAsync(0, [MongoAssistantDocuments.Change(new AssistantConversation { Id = f.ConversationId, UserId = 1 })], default);
            return f;
        }
        public BookingDraftService Service(AppDbContext db)
        {
            var pricing = Proxy<IDynamicPricingService>((_, a) => Task.FromResult(new PricingQuoteResponse { QuoteId = Guid.NewGuid().ToString(), VehicleId = 12,
                StartDateTime = (DateTime)a![1]!, EndDateTime = (DateTime)a[2]!, TotalDynamicPrice = Price, RentalDays = 2, ExpiresAt = DateTime.UtcNow.AddMinutes(10) }));
            async Task<BookingResponse> CreateBooking(object?[]? args)
            {
                var request = (CreateBookingRequest)args![0]!;
                var row = new Booking { CustomerId = 1, OwnerId = 1, VehicleId = 12, BookingCode = Guid.NewGuid().ToString(),
                    StartDate = request.StartDate, EndDate = request.EndDate, TotalAmount = request.ExpectedTotal!.Value };
                db.Bookings.Add(row); await db.SaveChangesAsync();
                return new BookingResponse { Id = row.Id, BookingCode = row.BookingCode };
            }
            return new(db, Session(db), pricing, Proxy<IPromotionService>(), Proxy<IBookingRepository>((_, _) => Task.FromResult(false)),
                Proxy<IBookingService>((m, a) => m.Name == "CreateAsync" ? CreateBooking(a) : throw new InvalidOperationException()),
                Proxy<IPaymentService>(), new ConfigurationBuilder().Build());
        }
        public async Task<DraftResponse> PrepareAsync()
        {
            await using var db = NewDb();
            var service = Service(db);
            var start = DateTimeOffset.UtcNow.AddDays(2);
            var draft = await service.PatchAsync(ConversationId, 1, 0,
                JsonSerializer.SerializeToElement(new { vehicleId = 12, startAt = start, endAt = start.AddDays(2), pickupMode = "self_pickup" }), default);
            return await service.PrepareAsync(ConversationId, 1, draft.Version, default);
        }
        public async ValueTask DisposeAsync()
        {
            await using var db = NewDb();
            await db.Database.ExecuteSqlRawAsync("DROP SCHEMA " + schema + " CASCADE");
            await mongo.Database.Client.DropDatabaseAsync(schema);
        }
    }
    private sealed class BookingContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            var keep = new[] { typeof(User), typeof(Role), typeof(UserRole), typeof(Vehicle), typeof(Area), typeof(Booking),
                typeof(AssistantConfirmation), typeof(AssistantSyncEvent), typeof(AssistantBusinessLink), typeof(AssistantOperationReceipt), typeof(Payment),
                typeof(BlockedDate), typeof(BookingStatusHistory), typeof(InspectionReport) };
            foreach (var type in builder.Model.GetEntityTypes().Select(x => x.ClrType).ToArray()) if (!keep.Contains(type)) builder.Ignore(type);
        }
    }
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? handler = null) where T : class
    {
        var proxy = DispatchProxy.Create<T, AssistantToolProxy>();
        ((AssistantToolProxy)(object)proxy).Handler = handler ?? ((_, _) => throw new InvalidOperationException("External service not called by this test."));
        return proxy;
    }
}
