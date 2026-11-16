using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Npgsql;

namespace MoveVN.Tests;

// Vehicle embeddings belong to AI search, not the booking transaction boundary.
public sealed class BookingPostgresFactAttribute : FactAttribute
{
    public BookingPostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("BOOKING_TEST_POSTGRES")))
            Skip = "Set BOOKING_TEST_POSTGRES to an isolated local booking_tests database.";
    }
}

internal sealed class BookingTestContext(DbContextOptions<AppDbContext> options) : AppDbContext(options)
{
    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Ignore<VehicleEmbedding>();
    }
}

internal sealed class BookingPostgresFixture : IAsyncDisposable
{
    private readonly string schema = "booking_test_" + Guid.NewGuid().ToString("N");
    private readonly string connection;
    public AppDbContext Db { get; }
    private BookingPostgresFixture()
    {
        var settings = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("BOOKING_TEST_POSTGRES"));
        if (settings.Host != "127.0.0.1" || settings.Database != "booking_tests") throw new InvalidOperationException("Booking tests require isolated local booking_tests.");
        settings.SearchPath = schema; settings.Pooling = false;
        connection = settings.ConnectionString; Db = NewDb();
    }
    public AppDbContext NewDb() => new BookingTestContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connection).Options);
    internal static async Task SeedApprovedVehicleAsync(AppDbContext db, long vehicleId, long ownerId)
    {
        if (!await db.Users.AnyAsync(user => user.Id == ownerId))
            db.Users.Add(new User { Id = ownerId, Email = $"owner-{ownerId}@test.invalid", Status = "Active", FullName = "Test owner" });
        if (!await db.VehicleBrand.AnyAsync(brand => brand.Id == 91001)) db.VehicleBrand.Add(new VehicleBrand { Id = 91001, Name = "Test brand", VehicleType = "Car" });
        if (!await db.VehicleModel.AnyAsync(model => model.Id == 91001)) db.VehicleModel.Add(new VehicleModel { Id = 91001, BrandId = 91001, Name = "Test model" });
        db.Vehicles.Add(new Vehicle { Id = vehicleId, OwnerId = ownerId, BrandId = 91001, ModelId = 91001, LicensePlate = "TEST-PG-" + vehicleId, VehicleType = "Car", Status = "Approved" });
        await db.SaveChangesAsync();
    }
    public static async Task<BookingPostgresFixture> CreateAsync()
    {
        var f = new BookingPostgresFixture();
        await f.Db.Database.ExecuteSqlRawAsync("CREATE SCHEMA " + f.schema);
        await f.Db.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
        return f;
    }
    public async ValueTask DisposeAsync()
    {
        await Db.Database.ExecuteSqlRawAsync("DROP SCHEMA " + schema + " CASCADE");
        await Db.DisposeAsync();
    }
}

public partial class BookingServiceStaffCheckInTests
{
    [BookingPostgresFact]
    public async Task Postgres_ConfirmReturnRetry_PreservesSingleHistoryAndConfirmationTime()
    {
        await using var f = await BookingPostgresFixture.CreateAsync();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, database: f.Db);
        await service.ConfirmCheckOutAsync(BookingId, CustomerId);
        await using var snapshot = f.NewDb();
        var returnedAt = (await snapshot.Bookings.SingleAsync()).ReturnedAt;
        await service.ConfirmCheckOutAsync(BookingId, CustomerId);
        await using var verify = f.NewDb();
        (await verify.Bookings.SingleAsync()).ReturnedAt.Should().Be(returnedAt);
        (await verify.Set<BookingStatusHistory>().CountAsync(h => h.ToStatus == "Returned")).Should().Be(1);
        verify.WalletTransactions.Should().BeEmpty();
    }
}

public partial class BookingWalletServiceTests
{
    [BookingPostgresFact]
    public async Task Postgres_EarlyHandoverBlocksActualIntervalAndAppearsOnCorrectCalendarDay()
    {
        await using var f = await BookingPostgresFixture.CreateAsync();
        var (_, db) = CreateService(Guid.NewGuid().ToString(), database: f.Db);
        var planned = DateTime.UtcNow.AddDays(3).Date.AddHours(17).AddMinutes(30);
        var actual = planned.AddHours(-3);
        var booking = await SeedDepositPaidBookingAsync(db, planned);
        booking.Status = "InProgress";
        db.BookingStatusHistory.Add(new BookingStatusHistory { BookingId = booking.Id, ToStatus = "InProgress", CreatedAt = actual });
        await db.SaveChangesAsync();
        (await new BookingRepository(db).HasCommittedOverlapAsync(booking.VehicleId, actual, actual.AddMinutes(30))).Should().BeTrue();
        var periods = await new MoveVN.Infrastructure.Persistence.Repositories.VehicleCatalogRepository(db).GetVehicleBusyPeriodsAsync(booking.VehicleId);
        periods.Should().ContainSingle(p => p.StartDate == DateOnly.FromDateTime(actual.AddHours(7)));
        (await db.Bookings.SingleAsync()).StartDate.Should().Be(planned);
    }

    [BookingPostgresFact]
    public async Task Postgres_CheckoutAdjustmentFailure_RollsBackRealWalletLedgerAndReportTogether()
    {
        await using var f = await BookingPostgresFixture.CreateAsync();
        var (wallet, db) = CreateService(Guid.NewGuid().ToString(), database: f.Db);
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2));
        booking.Status = "Completed";
        db.Wallets.Add(new Wallet { UserId = OwnerId, Balance = 100000 });
        db.InspectionReports.Add(new InspectionReport { BookingId = booking.Id, Type = "CheckOut" });
        var term = new BookingSurchargeTerm { BookingId = booking.Id, VehicleId = 91, FeeType = "LateReturn", MaxAmount = 100000 };
        db.BookingSurchargeTerms.Add(term);
        await db.SaveChangesAsync();
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = booking.Id, BookingSurchargeTermId = term.Id, FeeType = "LateReturn", Amount = 100000, Status = "Charged" });
        await db.SaveChangesAsync();
        var checkout = new CheckoutReportService(new BookingRepository(db), wallet);
        var repo = new DisputeRepository(db);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.ExecuteInTransactionAsync(async ct => {
            await checkout.ApplyDecisionAsync(booking, new Dispute { Id = 901 }, new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = 0 }, ct);
            await db.SaveChangesAsync(ct);
            throw new InvalidOperationException("failure after refund and report saved, before commit");
        }));
        await using var verify = f.NewDb();
        (await verify.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(100000);
        (await verify.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100000);
        verify.WalletTransactions.Should().BeEmpty();
        (await verify.InspectionReports.SingleAsync()).Version.Should().Be(1);
        (await verify.BookingSurcharges.SingleAsync()).Status.Should().Be("Charged");
        verify.Set<InspectionReportRevision>().Should().BeEmpty();
    }

    [BookingPostgresFact]
    public async Task Postgres_ConcurrentDisputeAndReturn_RejectsStaleBookingAndRollsBackDispute()
    {
        await using var f = await BookingPostgresFixture.CreateAsync();
        var (_, db) = CreateService(Guid.NewGuid().ToString(), database: f.Db);
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2));
        booking.Status = "Returning"; await db.SaveChangesAsync();
        await using var returning = f.NewDb(); await using var opening = f.NewDb();
        var first = await returning.Bookings.SingleAsync(); var stale = await opening.Bookings.SingleAsync();
        first.Status = "Returned"; await returning.SaveChangesAsync();
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new DisputeRepository(opening).ExecuteInTransactionAsync(async ct => {
            opening.Disputes.Add(new Dispute { BookingId = booking.Id, Status = "Open" });
            await opening.SaveChangesAsync(ct);
            stale.UpdatedAt = DateTime.UtcNow;
            await opening.SaveChangesAsync(ct);
        }));
        await using var verify = f.NewDb();
        verify.Disputes.Should().BeEmpty();
        (await verify.Bookings.SingleAsync()).Status.Should().Be("Returned");
    }

    [BookingPostgresFact]
    public async Task Postgres_SupportActiveIndexRejectsDuplicateButAllowsNewThreadAfterClose()
    {
        await using var f = await BookingPostgresFixture.CreateAsync();
        var (_, db) = CreateService(Guid.NewGuid().ToString(), database: f.Db);
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(2));
        db.SupportTickets.Add(new SupportTicket { BookingId = booking.Id, UserId = CustomerId, TicketNumber = "FIRST" });
        await db.SaveChangesAsync();
        await using var other = f.NewDb();
        other.SupportTickets.Add(new SupportTicket { BookingId = booking.Id, UserId = CustomerId, TicketNumber = "SECOND" });
        await Assert.ThrowsAsync<DbUpdateException>(() => other.SaveChangesAsync());
        var ticket = await db.SupportTickets.SingleAsync(); ticket.Status = "Closed"; await db.SaveChangesAsync();
        await other.SaveChangesAsync();
        (await db.SupportTickets.CountAsync()).Should().Be(2);
    }
}

public class BookingMigrationPostgresTests
{
    [BookingPostgresFact]
    public async Task Postgres_NewBookingMigrationsApplyAndPreserveExistingReport()
    {
        await using var f = await BookingPostgresFixture.CreateAsync();
        await BookingPostgresFixture.SeedApprovedVehicleAsync(f.Db, 91, 10001);
        f.Db.Users.Add(new User { Id = 10002, Email = "migration-customer@test.invalid", Status = "Active" });
        f.Db.Bookings.Add(new Booking { Id = 1, BookingCode = "MIGRATION-KEEP", VehicleId = 91, OwnerId = 10001, CustomerId = 10002,
            StartDate = DateTime.UtcNow.AddDays(2), EndDate = DateTime.UtcNow.AddDays(3) });
        f.Db.InspectionReports.Add(new InspectionReport { Id = 1, BookingId = 1, Type = "CheckIn", OdometerKm = 12345 });
        await f.Db.SaveChangesAsync();
        var checkin = new MoveVN.Infrastructure.Persistence.Migrations.AddCheckInRevisionReview();
        var support = new MoveVN.Infrastructure.Persistence.Migrations.AddBookingSupportLink();
        var sql = f.Db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrationsSqlGenerator>();
        await using var tx = await f.Db.Database.BeginTransactionAsync();
        foreach (var operations in new[] { support.DownOperations, checkin.DownOperations, checkin.UpOperations, support.UpOperations })
            foreach (var command in sql.Generate(operations, f.Db.Model))
                await f.Db.Database.ExecuteSqlRawAsync(command.CommandText);
        await tx.CommitAsync();
        f.Db.ChangeTracker.Clear();
        var preserved = await f.Db.InspectionReports.SingleAsync();
        preserved.OdometerKm.Should().Be(12345);
        preserved.RequiresRevision.Should().BeFalse();
        preserved.RevisionReason.Should().BeNull();
        (await f.Db.Bookings.SingleAsync()).BookingCode.Should().Be("MIGRATION-KEEP");
        await using var cmd = f.Db.Database.GetDbConnection().CreateCommand();
        await f.Db.Database.OpenConnectionAsync();
        cmd.CommandText = "SELECT count(*) FROM pg_indexes WHERE schemaname = current_schema() AND indexname = 'IX_SupportTickets_active_booking_user'";
        Convert.ToInt64(await cmd.ExecuteScalarAsync()).Should().Be(1);
    }
}
