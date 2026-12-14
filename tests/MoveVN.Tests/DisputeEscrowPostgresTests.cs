using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    internal static BookingWalletService WalletForEscrowTest(AppDbContext db)
        => CreateService("escrow-integration", database: db).Service;
}

public partial class BookingServiceStaffCheckInTests
{
    private static async Task<(BookingService Service, DisputeService Cases, Booking Trip)> HeldTrip(
        AppDbContext db, DateTime completed)
    {
        var wallet = BookingWalletServiceTests.WalletForEscrowTest(db);
        var (service, _, _) = CreateService("Completed", false, true, startDateOffsetDays: -7,
            seedCheckOut: true, wallet: wallet, database: db);
        var trip = await db.Bookings.SingleAsync();
        trip.CreatedAt = trip.StartDate.AddDays(-1);
        trip.CompletedAt = trip.ReturnedAt = completed;
        trip.EscrowStatus = "Held";
        trip.EscrowHeldAt = trip.StartDate;
        trip.EscrowAmount = 300000m;
        (await db.InspectionReports.SingleAsync()).CreatedAt = completed;
        db.Wallets.AddRange(new Wallet { UserId = CustomerId, Balance = 900000m },
            new Wallet { UserId = OwnerId, Balance = 50000m });
        db.Users.Add(new User { Id = StaffId, Email = "admin@example.invalid", FullName = "Admin", Status = "Active" });
        db.Roles.Add(new Role { Id = 1002, Name = "Admin" });
        db.UserRoles.Add(new UserRole { UserId = StaffId, RoleId = 1002 });
        await db.SaveChangesAsync();
        var repo = new DisputeRepository(db);
        var notifications = new FakeNotificationService();
        var fines = new TrafficFineService(new TrafficFineRepository(db), repo, new BookingRepository(db),
            notifications, NullLogger<TrafficFineService>.Instance);
        return (service, new DisputeService(repo, notifications, wallet, trafficFines: fines), trip);
    }

    private static async Task VerifyEscrow(BookingPostgresFixture fixture, bool released)
    {
        await using var read = fixture.NewDb();
        var booking = await read.Bookings.SingleAsync();
        booking.EscrowStatus.Should().Be(released ? "Released" : "Held");
        booking.EscrowSettledAt.HasValue.Should().Be(released);
        var owner = await read.Wallets.SingleAsync(w => w.UserId == OwnerId);
        var customer = await read.Wallets.SingleAsync(w => w.UserId == CustomerId);
        customer.Balance.Should().Be(900000m);
        (await read.Wallets.Where(w => w.UserId == StaffId).SumAsync(w => w.Balance))
            .Should().Be(released ? 75000m : 0m);
        owner.Balance.Should().Be(released ? 275000m : 50000m);
        owner.TotalEarned.Should().Be(released ? 225000m : 0m);
        var credits = await read.WalletTransactions.Where(t => t.WalletId == owner.Id).ToListAsync();
        credits.Should().HaveCount(released ? 1 : 0);
        if (!released) return;
        credits.Single().Amount.Should().Be(225000m);
        credits.Single().IdempotencyKey.Should().Be($"booking_escrow_owner_release_{BookingId}");
        credits.Single().BalanceAfter.Should().Be(owner.Balance);
    }

    [BookingPostgresFact]
    public async Task DisputeEscrow_OpenBeforeDeadlineAndCloseAfter_ReleasesOnce()
    {
        await using var fixture = await BookingPostgresFixture.CreateAsync();
        var db = fixture.Db;
        var (service, cases, trip) = await HeldTrip(db, DateTime.UtcNow.AddHours(-48).AddMinutes(1));
        (await service.AutoReleaseCompletedEscrowAsync(50)).Should().Be(0);
        await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(BookingId, OwnerId));
        await VerifyEscrow(fixture, false);
        var opened = await cases.CreateAsync(new() { BookingId = BookingId, ReportType = "Other",
            Description = "Kiểm tra biên bản trả xe." }, CustomerId, "Customer");
        // Advance the simulated age of the trip past the deadline without waiting in real time.
        trip.CompletedAt = trip.ReturnedAt = DateTime.UtcNow.AddHours(-49);
        await db.SaveChangesAsync();
        (await service.AutoReleaseCompletedEscrowAsync(50)).Should().Be(0);
        await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(BookingId, OwnerId));
        await VerifyEscrow(fixture, false);
        await cases.MarkInvestigatingAsync(opened.Id, StaffId, "Admin");
        await cases.AdminCloseAsync(opened.Id, StaffId, new() { Reason = "Hai bên đã thống nhất." });
        (await service.AutoReleaseCompletedEscrowAsync(50)).Should().Be(1);
        (await service.AutoReleaseCompletedEscrowAsync(50)).Should().Be(0);
        await service.RequestSettlementAsync(BookingId, OwnerId);
        await VerifyEscrow(fixture, true);
    }

    [BookingPostgresFact]
    public async Task DisputeEscrow_OnlyTrafficFine_DoesNotBlockOrDeductFromOwner()
    {
        await using var fixture = await BookingPostgresFixture.CreateAsync();
        var (service, cases, trip) = await HeldTrip(fixture.Db, DateTime.UtcNow.AddHours(-49));
        var opened = await cases.CreateAsync(new() { BookingId = BookingId, ReportType = "TrafficFine",
            Description = "Thông báo vi phạm.", EvidenceUrls = "https://evidence.example.invalid/notice.png",
            TrafficFine = new() { NoticeNumber = "BB-123", IssuingAuthority = "Đơn vị kiểm thử",
                PaymentMode = "CustomerPaysAuthority", LicensePlate = "TEST-PG-91", Amount = 500000m,
                ViolationAt = trip.StartDate.AddDays(1), DueAt = DateTime.UtcNow.AddDays(7) } }, OwnerId, "Owner");
        opened.TrafficFine!.Status.Should().Be("Submitted");
        await VerifyEscrow(fixture, false);
        (await service.AutoReleaseCompletedEscrowAsync(50)).Should().Be(1);
        await VerifyEscrow(fixture, true);
    }

    [BookingPostgresFact]
    public async Task DisputeEscrow_NewDisputeAfterCandidateRead_BlocksStaleWalletRelease()
    {
        await using var fixture = await BookingPostgresFixture.CreateAsync();
        var (_, cases, _) = await HeldTrip(fixture.Db, DateTime.UtcNow.AddHours(-48).AddMinutes(1));
        await using var settling = fixture.NewDb();
        var candidate = await settling.Bookings.SingleAsync();
        var repo = new DisputeRepository(settling);
        (await repo.HasOpenDisputeForBookingAsync(BookingId)).Should().BeFalse();
        await cases.CreateAsync(new() { BookingId = BookingId, ReportType = "Damage",
            Description = "Kiểm tra ảnh bàn giao." }, CustomerId, "Customer");
        var wallet = BookingWalletServiceTests.WalletForEscrowTest(settling);
        await Assert.ThrowsAsync<ValidationException>(() => repo.ExecuteInTransactionAsync(
            ct => wallet.ReleaseCompletedEscrowAsync(candidate, candidate.CompletedAt!.Value.AddHours(48), ct)));
        await VerifyEscrow(fixture, false);
    }

    [BookingPostgresFact]
    public async Task DisputeEscrow_ManualReleaseAfterWindow_AutoRetryDoesNotDoubleCredit()
    {
        await using var fixture = await BookingPostgresFixture.CreateAsync();
        var (service, cases, _) = await HeldTrip(fixture.Db, DateTime.UtcNow.AddHours(-49));
        await Assert.ThrowsAsync<ValidationException>(() => cases.CreateAsync(new() {
            BookingId = BookingId, ReportType = "Accident", Description = "Trễ hạn." }, CustomerId, "Customer"));
        await service.RequestSettlementAsync(BookingId, OwnerId);
        (await service.AutoReleaseCompletedEscrowAsync(50)).Should().Be(0);
        await VerifyEscrow(fixture, true);
    }
}
