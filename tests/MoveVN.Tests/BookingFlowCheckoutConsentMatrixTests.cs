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
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_LateReturn_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_LateReturn_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_LateReturn_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_LateReturn_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_LateReturn_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_LateReturn_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_ExcessMileage_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_ExcessMileage_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_ExcessMileage_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_ExcessMileage_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_ExcessMileage_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_ExcessMileage_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Cleaning_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Cleaning_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Cleaning_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Cleaning_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Cleaning_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Cleaning_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Deodorization_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Deodorization_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Deodorization_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Deodorization_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Deodorization_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Deodorization_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Custom_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Custom_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Custom_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Custom_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Custom_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_Wallet_Custom_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_LateReturn_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_LateReturn_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_LateReturn_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_LateReturn_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_LateReturn_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_LateReturn_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_ExcessMileage_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_ExcessMileage_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_ExcessMileage_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_ExcessMileage_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_ExcessMileage_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_ExcessMileage_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Cleaning_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Cleaning_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Cleaning_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Cleaning_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Cleaning_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Cleaning_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Deodorization_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Deodorization_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Deodorization_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Deodorization_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Deodorization_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Deodorization_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Custom_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Custom_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Custom_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Custom_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Custom_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_InProgress_External_Custom_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("InProgress");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_LateReturn_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_LateReturn_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_LateReturn_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_LateReturn_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_LateReturn_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_LateReturn_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_ExcessMileage_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_ExcessMileage_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_ExcessMileage_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_ExcessMileage_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_ExcessMileage_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_ExcessMileage_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Cleaning_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Cleaning_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Cleaning_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Cleaning_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Cleaning_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Cleaning_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Deodorization_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Deodorization_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Deodorization_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Deodorization_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Deodorization_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Deodorization_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Custom_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Custom_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Custom_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Custom_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Custom_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_Wallet_Custom_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "Wallet",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_LateReturn_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_LateReturn_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_LateReturn_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_LateReturn_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_LateReturn_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_LateReturn_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "LateReturn", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_ExcessMileage_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_ExcessMileage_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_ExcessMileage_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_ExcessMileage_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_ExcessMileage_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_ExcessMileage_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Cleaning_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Cleaning_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Cleaning_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Cleaning_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Cleaning_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Cleaning_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Cleaning", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Deodorization_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Deodorization_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Deodorization_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Deodorization_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Deodorization_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Deodorization_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Deodorization", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Custom_PendingConfirmation_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PendingConfirmation");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Custom_Unpaid_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Unpaid");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Custom_ExternalPending_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "ExternalPending");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("ExternalPending");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(47500m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Custom_Charged_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Charged");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Charged");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Custom_PaidExternal_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "PaidExternal");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("PaidExternal");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(37500m);
    }

    [Fact]
    [Trait("Category", "BookingFlow")]
    public async Task BookingFlow_CheckoutConsent_Returning_External_Custom_Cancelled_RetryDoesNotRecollect()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, unrelated, otherBooking) = await SeedFlowSurchargesAsync(db, "Custom", "Cancelled");
        var before = DateTime.UtcNow;

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });
        var retry = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = 1,
            PaymentMethod = "External",
        });

        accepted.Status.Should().Be("Returned");
        retry.Status.Should().Be("Returned");
        retry.ReturnedAt.Should().Be(accepted.ReturnedAt);
        db.ChangeTracker.Clear();
        var savedBooking = await db.Bookings.SingleAsync();
        savedBooking.ReturnedAt.Should().BeOnOrAfter(before);
        savedBooking.CompletedAt.Should().BeNull();
        savedBooking.CustomerReportedReturnAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Status.Should().Be("Cancelled");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == target.Id)).Amount.Should().Be(37_500m);
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == unrelated.Id)).Status.Should().Be("Unpaid");
        (await db.BookingSurcharges.SingleAsync(fee => fee.Id == otherBooking.Id)).Status.Should().Be("ExternalPending");
        var history = await db.BookingStatusHistory.SingleAsync();
        history.FromStatus.Should().Be("Returning");
        history.ToStatus.Should().Be("Returned");
        history.ChangedBy.Should().Be(CustomerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        var visibleReport = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(report => report.Type == "CheckOut");
        visibleReport.BookingId.Should().Be(BookingId);
        visibleReport.IsCustomerConfirmed.Should().BeTrue();
        visibleReport.Version.Should().Be(1);
        visibleReport.OutstandingSurchargeAmount.Should().Be(10000m);
        visibleReport.ExternalPaidSurchargeAmount.Should().Be(0m);
    }
}
