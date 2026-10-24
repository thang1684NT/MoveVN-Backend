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
    public async Task BookingFlow_Returned_Wallet_LateReturn_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_LateReturn_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_LateReturn_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_LateReturn_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_LateReturn_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_LateReturn_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_LateReturn_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_ExcessMileage_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Cleaning_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Deodorization_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_Wallet_Custom_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_LateReturn_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_ExcessMileage_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Cleaning_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Deodorization_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_External_Custom_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_LateReturn_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_ExcessMileage_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Cleaning_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Deodorization_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Returned_ConfirmExternal_Custom_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returned", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Returned");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_LateReturn_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_ExcessMileage_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Cleaning_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Deodorization_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_Wallet_Custom_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "Wallet",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_LateReturn_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_ExcessMileage_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Cleaning_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Deodorization_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("ExternalPending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(37500m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_External_Custom_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new CheckoutPaymentRequest
        {
            Action = "External",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_LateReturn_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("LateReturn");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_ExcessMileage_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("ExcessMileage");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Cleaning_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Cleaning");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Deodorization_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Deodorization");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_PendingConfirmation_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PendingConfirmation");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(37500m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_Unpaid_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Unpaid");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(47500m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_ExternalPending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Contain("Cash received at handover");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_Charged_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Charged");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_PaidExternal_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("PaidExternal");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(37500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_Cancelled_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Cancelled");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_Completed_ConfirmExternal_Custom_Pending_PreservesPaymentIsolation()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Pending");

        var response = await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new CheckoutPaymentRequest
        {
            Action = "ConfirmExternal",
            ExpectedVersion = 1,
            Note = "  Cash received at handover  ",
        });

        db.ChangeTracker.Clear();
        var saved = await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id);
        saved.Status.Should().Be("Pending");
        saved.BookingId.Should().Be(BookingId);
        saved.BookingSurchargeTermId.Should().Be(701);
        saved.Amount.Should().Be(37_500m);
        saved.Quantity.Should().Be(1m);
        saved.UnitPrice.Should().Be(37_500m);
        saved.FeeType.Should().Be("Custom");
        saved.EvidenceNote.Should().Be("Inspection evidence");
        response.Status.Should().Be("Completed");
        response.OutstandingSurchargeAmount.Should().Be(10000m);
        response.ExternalPendingSurchargeAmount.Should().Be(0m);
        response.ExternalPaidSurchargeAmount.Should().Be(0m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.CountAsync()).Should().Be(3);
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.InspectionReports.SingleAsync(report => report.Type == "CheckOut")).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.PendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPendingSurchargeAmount.Should().Be(0m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }
}
