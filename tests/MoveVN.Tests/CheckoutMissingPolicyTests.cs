using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task MissingLatePolicy_RequiresOwnerProposal_ThenCustomerAcceptsTheNewVersion()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, wallet: wallet);
        var booking = await db.Bookings.SingleAsync(); booking.EndDate = DateTime.UtcNow.AddHours(-5);
        db.VehicleSurchargePolicies.Add(new VehicleSurchargePolicy { VehicleId = booking.VehicleId, FeeType = "LateReturn", Name = "Phí trả trễ", CalculationMethod = "PerHour", UnitPrice = 40000, LateGraceHours = 2, IsActive = true });
        await db.SaveChangesAsync();
        var at = booking.EndDate.AddHours(4);
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, CheckoutRequest(at));
        report.LateReturnFeeStatus.Should().Be("MissingPolicy"); report.LateReturnFee.Should().Be(0); report.ProposedLateReturnFee.Should().Be(80000);
        (await db.BookingSurchargeTerms.CountAsync()).Should().Be(0); wallet.SurchargeCollectionCalls.Should().Be(0);
        report = await service.AmendCheckoutAsync(BookingId, OwnerId, new AmendCheckoutRequest {
            ExpectedVersion = 1, ApplyCurrentLateReturnPolicy = true, Reason = "Đề xuất phí theo chính sách để khách kiểm tra", ActualReturnAt = at, OdometerKm = 1200 });
        report.Version.Should().Be(2); report.LateReturnFeeStatus.Should().Be("Configured"); report.LateReturnFee.Should().Be(80000); report.PendingSurchargeAmount.Should().Be(80000);
        (await db.BookingSurchargeTerms.SingleAsync()).UnitPrice.Should().Be(40000);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 1));
        await service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 2);
        wallet.SurchargeCollectionCalls.Should().Be(1);
    }
    [Fact]
    public async Task MissingLatePolicy_ProposalCannotReplaceAnExistingBookedTerm()
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var booking = await db.Bookings.SingleAsync(); booking.EndDate = DateTime.UtcNow.AddHours(-5);
        db.BookingSurchargeTerms.Add(new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "LateReturn", CalculationMethod = "PerHour", UnitPrice = 10000 }); await db.SaveChangesAsync();
        var at = booking.EndDate.AddHours(1); var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, CheckoutRequest(at));
        await Assert.ThrowsAsync<ValidationException>(() => service.AmendCheckoutAsync(BookingId, OwnerId, new AmendCheckoutRequest { ExpectedVersion = report.Version, ApplyCurrentLateReturnPolicy = true, Reason = "Không được đổi chính sách đã chốt", ActualReturnAt = at, OdometerKm = 1200 }));
        (await db.BookingSurchargeTerms.SingleAsync()).UnitPrice.Should().Be(10000);
    }
}
