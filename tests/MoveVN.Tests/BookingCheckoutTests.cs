using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    private sealed class CheckoutCloudinary : ICloudinaryService
    {
        public Task<CloudinaryUploadResult> UploadAsync(Stream stream, string name, string folder, CancellationToken ct = default)
            => Task.FromResult(new CloudinaryUploadResult("checkout", "https://example.test/return.jpg", 100, 100, 10));
        public Task<CloudinaryUploadResult> UploadWithPublicIdAsync(Stream stream, string name, string publicId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> GetSignedUrlAsync(string publicId, int expiryMinutes = 60) => throw new NotSupportedException();
        public Task DeleteAsync(string publicId, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static CreateInspectionReportRequest CheckoutRequest(DateTime actualReturnAt) => new()
    {
        ActualReturnAt = actualReturnAt,
        OdometerKm = 1200,
        Images = [new InspectionImageUpload { FileName = "return.jpg" }]
    };

    [Fact]
    public async Task Checkout_EarlyConfirmedPickup_CanReturnAmendAndCompleteImmediately()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var booking = await db.Bookings.SingleAsync();
        booking.StartDate = DateTime.UtcNow.AddHours(1);
        booking.EndDate = booking.StartDate.AddDays(1);
        await db.SaveChangesAsync();
        await service.ConfirmCheckInAsync(BookingId, CustomerId);
        await service.CustomerReportReturnAsync(BookingId, CustomerId);
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, CheckoutRequest(DateTime.UtcNow));
        report.LateReturnFee.Should().Be(0m);
        var edit = new CheckoutReportService(new BookingRepository(db), new FakeDisputeBookingWalletService());
        await edit.AmendAsync(booking, OwnerId, new AmendCheckoutRequest {
            ExpectedVersion = 1, Reason = "Correct handover", ActualReturnAt = DateTime.UtcNow,
            OdometerKm = 1200
        }, default);
        await db.SaveChangesAsync();
        await service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 2);
        await service.OwnerConfirmReceiptAsync(BookingId, OwnerId);
        booking.Status.Should().Be("Completed");
        booking.StartDate.Should().BeAfter(DateTime.UtcNow);
        (await db.BookingSurcharges.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task Checkout_EarlyPickup_RejectsReturnBeforeConfirmedHandover()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var booking = await db.Bookings.SingleAsync();
        booking.StartDate = DateTime.UtcNow.AddHours(1);
        booking.EndDate = booking.StartDate.AddDays(1);
        await db.SaveChangesAsync();
        await service.ConfirmCheckInAsync(BookingId, CustomerId);
        var act = () => service.CreateCheckOutReportAsync(BookingId, OwnerId, CheckoutRequest(DateTime.UtcNow.AddMinutes(-10)));
        await act.Should().ThrowAsync<ValidationException>();
        (await db.InspectionReports.CountAsync(r => r.Type == "CheckOut")).Should().Be(0);
    }

    [Fact]
    public async Task Checkout_UsesActualHandover_NotReportCreation_AndRetryDoesNotDuplicate()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, wallet: wallet);
        var booking = await db.Bookings.SingleAsync();
        booking.EndDate = DateTime.UtcNow.AddHours(-3);
        db.BookingSurchargeTerms.Add(new BookingSurchargeTerm
        {
            BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "LateReturn",
            CalculationMethod = "PerHour", UnitPrice = 10_000m
        });
        await db.SaveChangesAsync();
        var actual = booking.EndDate.AddHours(1);
        var request = CheckoutRequest(actual);
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        var retry = await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        report.ActualReturnAt.Should().Be(actual);
        report.LateReturnFee.Should().Be(10_000m);
        retry.Id.Should().Be(report.Id);
        (await db.InspectionReports.CountAsync(r => r.Type == "CheckOut")).Should().Be(1);
        (await db.CheckInOutImages.CountAsync()).Should().Be(1);
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PendingConfirmation");
        wallet.SurchargeCollectionCalls.Should().Be(0);

        await service.ConfirmCheckOutAsync(BookingId, CustomerId);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Unpaid");
        var act = () => service.ConfirmCheckOutAsync(BookingId, CustomerId);
        await act.Should().ThrowAsync<ValidationException>();
        wallet.SurchargeCollectionCalls.Should().Be(1);
    }

    [Fact]
    public async Task Checkout_ReportedReturnDoesNotStartReceiptTimer_ConfirmationDoes()
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        await service.CustomerReportReturnAsync(BookingId, CustomerId);
        var booking = await db.Bookings.SingleAsync();
        booking.CustomerReportedReturnAt.Should().NotBeNull();
        booking.ReturnedAt.Should().BeNull();
        booking.ReturnedAt = DateTime.UtcNow.AddDays(-4); // Legacy value must be replaced.
        db.InspectionReports.Add(new InspectionReport { BookingId = BookingId, Type = "CheckOut", StaffId = OwnerId });
        await db.SaveChangesAsync();
        var before = DateTime.UtcNow;
        await service.ConfirmCheckOutAsync(BookingId, CustomerId);
        booking.ReturnedAt.Should().BeOnOrAfter(before);
        (await new BookingRepository(db).GetReturnedAwaitingReceiptAsync(DateTime.UtcNow.AddHours(-72), 50)).Should().BeEmpty();
        (await service.GetInspectionReportsAsync(BookingId, CustomerId, false))
            .Single(r => r.Type == "CheckOut").IsCustomerConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task Checkout_OpenDisputeBlocksAcceptanceAndCollection()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, wallet: wallet);
        db.Disputes.Add(new Dispute { BookingId = BookingId, Status = "Open" });
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = BookingId, FeeType = "LateReturn", Amount = 50_000m, Status = "PendingConfirmation" });
        await db.SaveChangesAsync();
        var act = () => service.ConfirmCheckOutAsync(BookingId, CustomerId);
        await act.Should().ThrowAsync<ValidationException>();
        wallet.SurchargeCollectionCalls.Should().Be(0);
        (await db.Bookings.SingleAsync()).Status.Should().Be("Returning");
    }

    [Fact]
    public async Task Checkout_RejectsFutureHandoverBeforePersistingReport()
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var act = () => service.CreateCheckOutReportAsync(BookingId, OwnerId, CheckoutRequest(DateTime.UtcNow.AddHours(1)));
        await act.Should().ThrowAsync<ValidationException>();
        (await db.InspectionReports.AnyAsync(r => r.Type == "CheckOut")).Should().BeFalse();
    }

    [Theory]
    [InlineData("InProgress")]
    [InlineData("Returning")]
    public async Task Checkout_PreviousUnreturnedVehicleBlocksCustomerAndStaffCheckIn(string status)
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var next = await db.Bookings.SingleAsync();
        db.Bookings.Add(new Booking { Id = 999, VehicleId = next.VehicleId, Status = status, StartDate = next.StartDate.AddDays(-2), EndDate = next.StartDate });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(BookingId, CustomerId));
        await Assert.ThrowsAsync<ValidationException>(() => service.StaffConfirmCheckInAsync(BookingId, StaffId, "Override"));
        next.Status.Should().Be("DepositPaid");
    }

    [Theory]
    [InlineData(-60, false)]
    [InlineData(-10, true)]
    [InlineData(10, true)]
    public async Task Checkout_HistoricalActualReturnDeterminesNextCustomerProtection(int minutesAfterPickup, bool delayed)
    {
        var (_, db, _) = CreateService("DepositPaid", true, true);
        var next = await db.Bookings.SingleAsync();
        db.Bookings.Add(new Booking { Id = 999, VehicleId = next.VehicleId, Status = "Completed", StartDate = next.StartDate.AddDays(-2), EndDate = next.StartDate });
        db.InspectionReports.Add(new InspectionReport
        {
            BookingId = 999, Type = "CheckOut", ActualReturnAt = next.StartDate.AddMinutes(minutesAfterPickup),
            CreatedAt = DateTime.UtcNow // Paperwork delay must not imply actual return delay.
        });
        await db.SaveChangesAsync();
        (await BookingReturnRules.WasPickupDelayedAsync(new BookingRepository(db), next, DateTime.UtcNow, default)).Should().Be(delayed);
        await BookingReturnRules.EnsureVehicleReturnedAsync(new BookingRepository(db), next, default);
    }
}
