using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [Trait("Category", "BookingFlow")]
    [InlineData("Wallet", true)]
    [InlineData("Wallet", false)]
    [InlineData("External", true)]
    [InlineData("External", false)]
    public async Task BookingFlow_PickupToReceipt_PreservesOrderedHandoverEvents(
        string paymentMethod,
        bool customerReportsReturn)
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("DepositPaid", true, true, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        var initialReport = await db.InspectionReports.SingleAsync();
        var originalStart = booking.StartDate;
        var originalEnd = booking.EndDate;
        var originalTotal = booking.TotalAmount;

        var pickup = await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, initialReport.Version);
        pickup.Status.Should().Be("InProgress");
        (await db.InspectionReports.SingleAsync()).Version.Should().Be(2);

        if (customerReportsReturn)
        {
            var selfReported = await service.CustomerReportReturnAsync(BookingId, CustomerId);
            selfReported.Status.Should().Be("Returning");
            selfReported.CustomerReportedReturnAt.Should().NotBeNull();
            selfReported.ReturnedAt.Should().BeNull();
        }

        var handoverAt = DateTime.UtcNow;
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest
        {
            ActualReturnAt = handoverAt,
            OdometerKm = 1250,
            FuelLevel = "Full",
            Images = [new InspectionImageUpload { FileName = "handover.jpg" }],
        });
        report.IsCustomerConfirmed.Should().BeFalse();
        report.ActualReturnAt.Should().Be(handoverAt);
        wallet.SurchargeCollectionCalls.Should().Be(0);

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId, new ConfirmCheckoutRequest
        {
            ExpectedVersion = report.Version,
            PaymentMethod = paymentMethod,
        });
        accepted.Status.Should().Be("Returned");
        accepted.ReturnedAt.Should().NotBeNull();
        accepted.CompletedAt.Should().BeNull();

        var completed = await service.OwnerConfirmReceiptAsync(BookingId, OwnerId);
        completed.Status.Should().Be("Completed");
        completed.CompletedAt.Should().BeOnOrAfter(accepted.ReturnedAt!.Value);
        completed.StartDate.Should().Be(originalStart);
        completed.EndDate.Should().Be(originalEnd);
        completed.TotalAmount.Should().Be(originalTotal);
        var history = await db.BookingStatusHistory.OrderBy(row => row.Id).ToListAsync();
        history.Select(row => row.ToStatus).Should().Equal(customerReportsReturn
            ? new[] { "InProgress", "Returning", "Returning", "Returned", "Completed" }
            : new[] { "InProgress", "Returning", "Returned", "Completed" });
        history.First().ChangedBy.Should().Be(CustomerId);
        history.Last().ChangedBy.Should().Be(OwnerId);
        (await db.InspectionReports.CountAsync()).Should().Be(2);
        (await db.CheckInOutImages.SingleAsync()).ImageType.Should().Be("After");
        (await db.BookingSurcharges.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);

        // Receipt completion does not bypass the customer's 48-hour dispute hold.
        await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(BookingId, OwnerId));
        (await db.Bookings.SingleAsync()).Status.Should().Be("Completed");
    }

    [Theory]
    [Trait("Category", "BookingFlow")]
    [InlineData("Open")]
    [InlineData("Investigating")]
    public async Task BookingFlow_DisputedReturn_DoesNotAcceptCollectOrComplete(string disputeStatus)
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var (target, _, _) = await SeedFlowSurchargesAsync(db, "LateReturn", "PendingConfirmation");
        db.Disputes.Add(new Dispute { BookingId = BookingId, Status = disputeStatus });
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutWithPaymentAsync(
            BookingId, CustomerId, new ConfirmCheckoutRequest { ExpectedVersion = 1, PaymentMethod = "Wallet" }));
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutWithPaymentAsync(
            BookingId, CustomerId, new ConfirmCheckoutRequest { ExpectedVersion = 1, PaymentMethod = "External" }));
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var booking = await db.Bookings.SingleAsync();
        booking.Status.Should().Be("Returning");
        booking.ReturnedAt.Should().BeNull();
        booking.CompletedAt.Should().BeNull();
        (await db.BookingSurcharges.SingleAsync(row => row.Id == target.Id)).Status.Should().Be("PendingConfirmation");
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);
    }

    [Theory]
    [Trait("Category", "BookingFlow")]
    [InlineData("Wallet")]
    [InlineData("External")]
    public async Task BookingFlow_StaleCheckoutConsent_CannotAcceptLatestReport(string paymentMethod)
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        await using var database = db;
        var report = await db.InspectionReports.SingleAsync(row => row.Type == "CheckOut");
        report.Version = 4;
        report.OdometerKm = 1350;
        var (target, _, _) = await SeedFlowSurchargesAsync(db, "ExcessMileage", "PendingConfirmation");

        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutWithPaymentAsync(
            BookingId, CustomerId, new ConfirmCheckoutRequest { ExpectedVersion = 3, PaymentMethod = paymentMethod }));

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var visible = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(row => row.Type == "CheckOut");
        visible.Version.Should().Be(4);
        visible.OdometerKm.Should().Be(1350);
        visible.IsCustomerConfirmed.Should().BeFalse();
        visible.PendingSurchargeAmount.Should().Be(37_500m);
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returning");
        (await db.BookingSurcharges.SingleAsync(row => row.Id == target.Id)).Status.Should().Be("PendingConfirmation");
        (await db.BookingStatusHistory.CountAsync()).Should().Be(0);
        wallet.SurchargeCollectionCalls.Should().Be(0);

        var accepted = await service.ConfirmCheckOutWithPaymentAsync(BookingId, CustomerId,
            new ConfirmCheckoutRequest { ExpectedVersion = 4, PaymentMethod = paymentMethod });
        accepted.Status.Should().Be("Returned");
        (await db.BookingStatusHistory.CountAsync()).Should().Be(1);
    }

    [Theory]
    [Trait("Category", "BookingFlow")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public async Task BookingFlow_RepeatedCheckInReviewCycles_PreserveEachPreviousVersion(int cycles)
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        await using var database = db;
        var reportId = (await db.InspectionReports.SingleAsync()).Id;
        var currentVersion = 1;

        for (var cycle = 1; cycle <= cycles; cycle++)
        {
            var requested = await service.RequestCheckInRevisionAsync(BookingId, CustomerId, new CheckInReviewRequest
            {
                ExpectedVersion = currentVersion,
                Reason = $"Correct handover record, review {cycle}",
            });
            requested.Version.Should().Be(currentVersion + 1);
            requested.RequiresRevision.Should().BeTrue();
            await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInVersionAsync(
                BookingId, CustomerId, requested.Version));

            var replacement = await service.CreateCheckInReportAsync(BookingId, OwnerId, new CreateInspectionReportRequest
            {
                ExpectedVersion = requested.Version,
                OdometerKm = 1000 + cycle,
                FuelLevel = "Full",
                Images = [new InspectionImageUpload { FileName = $"review-{cycle}.jpg" }],
            });
            replacement.Id.Should().Be(reportId);
            replacement.Version.Should().Be(currentVersion + 2);
            replacement.RequiresRevision.Should().BeFalse();
            replacement.RevisionReason.Should().BeNull();
            replacement.OdometerKm.Should().Be(1000 + cycle);
            replacement.Images.Should().HaveCount(1);
            (await db.Bookings.SingleAsync()).Status.Should().Be("DepositPaid");
            currentVersion = replacement.Version;
        }

        var revisions = await db.Set<InspectionReportRevision>().OrderBy(row => row.Version).ToListAsync();
        revisions.Should().HaveCount(cycles);
        revisions.Select(row => row.Version).Should().Equal(Enumerable.Range(1, cycles).Select(value => value * 2));
        revisions.Should().OnlyContain(row => row.ChangedBy == OwnerId);
        (await db.InspectionReports.CountAsync()).Should().Be(1);
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, currentVersion)).Status.Should().Be("InProgress");
        (await db.InspectionReports.SingleAsync()).Version.Should().Be(currentVersion + 1);
    }
}
