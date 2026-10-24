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
    public async Task BookingFlow_Approve_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.ApproveAsync(id, actor));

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
    public async Task BookingFlow_Reject_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Pending", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.RejectAsync(id, actor, new RejectBookingRequest { Reason = "Vehicle requires maintenance" }));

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
    public async Task BookingFlow_OwnerCancel_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Approved", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.CancelByOwnerAsync(id, actor, new CancelBookingRequest { Reason = "Vehicle unavailable" }));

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
    public async Task BookingFlow_CreateCheckIn_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateCheckInReportAsync(id, actor, new CreateInspectionReportRequest()));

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
    public async Task BookingFlow_ConfirmCheckIn_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = CustomerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.ConfirmCheckInAsync(id, actor));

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
    public async Task BookingFlow_StaffCheckIn_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = StaffId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.StaffConfirmCheckInAsync(id, actor, "Verified handover in person"));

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
    public async Task BookingFlow_ReviewCheckIn_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = CustomerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.RequestCheckInRevisionAsync(id, actor, new CheckInReviewRequest { ExpectedVersion = 1, Reason = "Odometer is incorrect" }));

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
    public async Task BookingFlow_ReportReturn_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = CustomerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.CustomerReportReturnAsync(id, actor));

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
    public async Task BookingFlow_CreateCheckOut_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.CreateCheckOutReportAsync(id, actor, CheckoutRequest(DateTime.UtcNow.AddMinutes(-1))));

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
    public async Task BookingFlow_ConfirmCheckOut_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = CustomerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.ConfirmCheckOutAsync(id, actor));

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
    public async Task BookingFlow_ConfirmReceipt_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.OwnerConfirmReceiptAsync(id, actor));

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
    public async Task BookingFlow_RequestSettlement_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.RequestSettlementAsync(id, actor));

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
    public async Task BookingFlow_SelectWallet_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = CustomerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "Wallet", ExpectedVersion = 1 }));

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
    public async Task BookingFlow_SelectExternal_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = CustomerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "External", ExpectedVersion = 1 }));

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
    public async Task BookingFlow_ConfirmExternal_MissingBooking_DoesNotCreateOrChargeAnything()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var original = await db.Bookings.SingleAsync();
        var originalStatus = original.Status;
        var originalUpdatedAt = original.UpdatedAt;
        var id = 999999L;
        var actor = OwnerId;

        await Assert.ThrowsAsync<NotFoundException>(() => service.SettleCheckoutSurchargesAsync(id, actor, new CheckoutPaymentRequest { Action = "ConfirmExternal", ExpectedVersion = 1, Note = "Cash received" }));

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
