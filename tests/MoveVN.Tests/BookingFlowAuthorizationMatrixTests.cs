using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Each named scenario is independently discoverable with --filter BookingFlow_.
// EF InMemory verifies service decisions and persisted records, not SQL rollback.
public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = OwnerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = OwnerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = OwnerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = OwnerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = OwnerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = OwnerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_Stranger_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 900001L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_AnonymousId_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = 0L;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_OppositeParty_CannotMutateBooking()
    {
        // Arrange a valid workflow state so rejection tests actor ownership.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var id = BookingId;
        var actor = CustomerId;

        // Act: an unrelated identity must never reach financial side effects.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert both rejection and the persisted state after a later save.
        error.Errors.Should().NotBeEmpty();
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var persisted = await db.Bookings.SingleAsync();
        persisted.Status.Should().Be(originalStatus);
        persisted.ReturnedAt.Should().BeNull();
        persisted.CompletedAt.Should().BeNull();
        persisted.CancelledAt.Should().BeNull();
        persisted.UpdatedAt.Should().Be(originalUpdatedAt);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
    }
}
