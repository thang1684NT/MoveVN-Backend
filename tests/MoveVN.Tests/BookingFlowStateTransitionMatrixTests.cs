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
    public async Task BookingFlow_Approve_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Approve_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Reject_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_OwnerCancel_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckIn_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckIn_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_StaffCheckIn_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = StaffId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReviewCheckIn_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ReportReturn_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CustomerReportReturnAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CreateCheckOut_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmCheckOut_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromCompleted_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmReceipt_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromReturned_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_RequestSettlement_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(id, actor));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectWallet_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_SelectExternal_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = CustomerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromPending_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromApproved_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromDepositPaid_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromConfirmed_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Confirmed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromInProgress_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromReturning_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromCancelled_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Cancelled", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromRejected_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Rejected", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_ConfirmExternal_FromExpired_RejectsIllegalTransition()
    {
        // Arrange: all reports exist except for a new checkout creation.
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Expired", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var originalStatus = booking.Status;
        var originalUpdatedAt = booking.UpdatedAt;
        var reportCount = await db.InspectionReports.CountAsync();
        var id = BookingId;
        var actor = OwnerId;

        // Act: the actor is legitimate, but the lifecycle step is not.
        var error = await Assert.ThrowsAsync<ValidationException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

        // Assert: refusing a transition must not leave a success event behind.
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
        (await db.InspectionReports.CountAsync()).Should().Be(reportCount);
    }
}
