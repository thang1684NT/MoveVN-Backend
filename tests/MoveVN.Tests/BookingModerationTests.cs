using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("Pending", null, true, true)]
    [InlineData("Pending", null, false, false)]
    [InlineData("Pending", "Rejected before edit", true, false)]
    [InlineData("Rejected", "Invalid document", true, false)]
    [InlineData("Hidden", null, true, true)]
    public async Task BookingModeration_ExistingBookingChecksLastDecision(string status, string? reason, bool verified, bool allowed)
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var vehicle = await db.Vehicles.SingleAsync();
        vehicle.Status = status;
        vehicle.ApprovedAt = DateTime.UtcNow.AddDays(-10);
        vehicle.RejectionReason = reason;
        if (verified)
            db.VehicleDocuments.Add(new VehicleDocument { VehicleId = vehicle.Id, Verified = true,
                VerificationStatus = VehicleDocumentVerificationStatus.Verified });
        await db.SaveChangesAsync();
        (await db.Vehicles.PublicListings().AnyAsync()).Should().BeFalse();
        var result = await service.GetByIdAsync(BookingId, CustomerId, false);
        result.CanCheckInNow.Should().Be(allowed);
        if (allowed)
            (await service.ConfirmCheckInAsync(BookingId, CustomerId)).Status.Should().Be("InProgress");
        else
            await FluentActions.Awaiting(() => service.StaffConfirmCheckInAsync(BookingId, StaffId, "Review"))
                .Should().ThrowAsync<ValidationException>();
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("Hidden")]
    [InlineData("Rejected")]
    public async Task BookingModeration_PaidCustomerCanReadVehicleInBooking(string vehicleStatus)
    {
        var (service, db, _) = CreateService("DepositPaid", false, true);
        var vehicle = await db.Vehicles.SingleAsync();
        vehicle.Status = vehicleStatus;
        vehicle.Year = 2024;
        vehicle.LicensePlate = "43A-12345";
        db.VehicleImages.Add(new VehicleImage { VehicleId = vehicle.Id, ImageUrl = "https://example.test/vehicle.jpg", IsPrimary = true });
        await db.SaveChangesAsync();

        var detail = await service.GetByIdAsync(BookingId, CustomerId, false);
        detail.VehicleDetails.Should().NotBeNull();
        detail.VehicleDetails!.IsPublicListing.Should().BeFalse();
        detail.VehicleDetails.Year.Should().Be(2024);
        detail.VehicleDetails.LicensePlate.Should().Be("43A-12345");
        detail.VehicleImage.Should().Be("https://example.test/vehicle.jpg");
        (await db.Vehicles.PublicListings().AnyAsync()).Should().BeFalse();
        await FluentActions.Awaiting(() => service.GetByIdAsync(BookingId, StaffId, false))
            .Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task BookingModeration_HoldSurvivesResubmissionAndBlocksStaffOverride()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var vehicle = await db.Vehicles.SingleAsync();
        vehicle.ModerationHoldReportId = Guid.NewGuid();
        vehicle.Status = VehicleStatus.Pending;
        await db.SaveChangesAsync();
        await FluentActions.Awaiting(() => service.StaffConfirmCheckInAsync(BookingId, StaffId, "Review"))
            .Should().ThrowAsync<ValidationException>();
        (await db.Bookings.SingleAsync()).Status.Should().Be("DepositPaid");
    }

    [Fact]
    public async Task BookingModeration_StaffCanConfirmVerifiedReturnForLockedCustomer()
    {
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true);
        var request = new StaffConfirmCheckoutRequest { ExpectedVersion = 1, Reason = "Verified physical return" };
        await FluentActions.Awaiting(() => service.StaffConfirmCheckOutAsync(BookingId, StaffId, request, default))
            .Should().ThrowAsync<ValidationException>();

        (await db.Users.SingleAsync(u => u.Id == CustomerId)).Status = "Suspended";
        await db.SaveChangesAsync();
        (await service.StaffConfirmCheckOutAsync(BookingId, StaffId, request, default)).Status.Should().Be("Returned");
        (await db.BookingStatusHistory.SingleAsync(h => h.BookingId == BookingId && h.ToStatus == "Returned"))
            .ChangedBy.Should().Be(StaffId);
    }

    [Fact]
    public async Task BookingModeration_OwnerSuspensionAndReactivationAffectEligibility()
    {
        var (_, db, _) = CreateService("DepositPaid", true, true);
        var booking = await db.Bookings.SingleAsync();
        var owner = await db.Users.SingleAsync(u => u.Id == OwnerId);
        var repo = new BookingRepository(db);
        owner.Status = "Suspended";
        await db.SaveChangesAsync();
        (await db.Vehicles.PublicListings().AnyAsync()).Should().BeFalse();
        (await repo.GetRestrictionAsync(booking, default)).Should().Be(BookingRestriction.Owner);
        owner.Status = "Active";
        await db.SaveChangesAsync();
        (await db.Vehicles.PublicListings().AnyAsync()).Should().BeTrue();
        (await repo.GetRestrictionAsync(booking, default)).Should().Be(BookingRestriction.None);
    }
}

public partial class BookingWalletServiceTests
{
    [Fact]
    public async Task BookingModeration_NoShowWorkerKeepsDepositWhileOwnerIsLocked()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(-30));
        (await db.Users.SingleAsync(u => u.Id == OwnerId)).Status = "Suspended";
        await db.SaveChangesAsync();

        var config = CreateConfig(m => m.Name == "GetIntAsync"
            ? Task.FromResult(24) : throw new NotSupportedException(m.Name));
        using var provider = CreateAutoCancelProvider(db, wallet, config);
        await CreateJob(provider).AutoCancelOverdueBookingsAsync(provider, config, default);
        booking.Status.Should().Be("DepositPaid");
        booking.EscrowStatus.Should().Be("Held");
        db.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task BookingModeration_ExpiredPickupRemainsForStaffWhileModerationTicketIsOpen()
    {
        var (_, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(-1));
        var ticket = new SupportTicket
        {
            BookingId = booking.Id, UserId = CustomerId, Status = "Open",
            Subject = $"[{booking.BookingCode}] {BookingModeration.PickupReviewTicketSubject}"
        };
        db.SupportTickets.Add(ticket);
        await db.SaveChangesAsync();

        var repo = new BookingRepository(db);
        (await repo.GetRestrictionAsync(booking, default)).Should().Be(BookingRestriction.ReviewRequired);
        ticket.Status = "Resolved";
        await db.SaveChangesAsync();
        (await repo.GetRestrictionAsync(booking, default)).Should().Be(BookingRestriction.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BookingModeration_FullRefundWithoutCustomerPenalty(bool staff)
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddHours(6));
        (await db.Users.SingleAsync(u => u.Id == OwnerId)).Status = "Suspended";
        db.TrustScores.Add(new TrustScore { UserId = CustomerId });
        await db.SaveChangesAsync();
        var contracts = DispatchProxy.Create<IContractService, CancelContractProxy>();
        ((CancelContractProxy)contracts).Handler = (m, _) => m.Name switch
        {
            nameof(IContractService.CancelLiveForBookingAsync) => Task.CompletedTask,
            nameof(IContractService.CancelPendingExtensionForBookingAsync) => Task.FromResult(false),
            _ => throw new NotSupportedException(m.Name)
        };
        var service = CreateCancelBookingService(db, wallet, contracts);
        var quote = await service.GetCancellationQuoteAsync(booking.Id, CustomerId);
        quote.RefundAmount.Should().Be(500_000);
        if (staff)
            await service.ResolveRestrictionAsync(booking.Id, 999, new ResolveRestrictedBookingRequest { Reason = "Owner suspended" }, default);
        else
            await service.CancelByCustomerAsync(booking.Id, CustomerId, new CancelBookingRequest());
        booking.Status.Should().Be("Cancelled");
        booking.CancellationRefundAmount.Should().Be(500_000);
        booking.CancellationPlatformFee.Should().Be(0);
        booking.CancellationOwnerCompensation.Should().Be(0);
        (await db.TrustScores.SingleAsync()).CancellationCount.Should().Be(0);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(600_000);
    }
}

public partial class PaymentServiceWalletDepositTests
{
    [Fact]
    public async Task BookingModeration_LockedCustomerCannotPayDeposit()
    {
        var (service, db, _, _) = CreateService(Guid.NewGuid().ToString());
        var (customerId, _, bookingId) = await SeedApprovedBookingWithWalletAsync(db, 900_000, 500_000);
        (await db.Users.SingleAsync(u => u.Id == customerId)).Status = "Suspended";
        await db.SaveChangesAsync();
        await FluentActions.Awaiting(() => service.PayDepositWithWalletAsync(bookingId, customerId))
            .Should().ThrowAsync<ValidationException>();
        (await db.Wallets.SingleAsync()).Balance.Should().Be(900_000);
        db.Payments.Should().BeEmpty();
    }
}
