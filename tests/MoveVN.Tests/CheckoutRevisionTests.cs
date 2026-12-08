using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task CheckoutRevision_RecalculatesPendingFee_PreservesHistory_RejectsStaleAcceptance()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, wallet: wallet);
        var booking = await db.Bookings.SingleAsync();
        booking.EndDate = DateTime.UtcNow.AddHours(-3);
        db.BookingSurchargeTerms.Add(new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "LateReturn", CalculationMethod = "PerHour", UnitPrice = 10_000m });
        await db.SaveChangesAsync();
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, CheckoutRequest(booking.EndDate.AddHours(2)));
        var revised = await service.AmendCheckoutAsync(BookingId, OwnerId, new AmendCheckoutRequest
        {
            ExpectedVersion = report.Version, Reason = "Sửa giờ bàn giao theo bằng chứng", ActualReturnAt = booking.EndDate.AddHours(1), OdometerKm = 1200
        });
        revised.Version.Should().Be(2); revised.LateReturnFee.Should().Be(10_000m);
        revised.Revisions.Select(r => r.Version).Should().Equal(1, 2);
        revised.Revisions[0].SnapshotJson.Should().Contain("20000");
        (await db.BookingSurcharges.CountAsync(f => f.Status == "Cancelled")).Should().Be(1);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 1));
        await service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 2);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        await Assert.ThrowsAsync<ValidationException>(() => service.OwnerConfirmReceiptAsync(BookingId, OwnerId));
        booking.Status.Should().Be("Returned");
        await service.SettleCheckoutSurchargesAsync(BookingId, CustomerId, new() { ExpectedVersion = 2, Action = "External" });
        await service.SettleCheckoutSurchargesAsync(BookingId, OwnerId, new() { ExpectedVersion = 2, Action = "ConfirmExternal", Note = "Đã nhận đủ phụ phí trả trễ." });
        var completed = await service.OwnerConfirmReceiptAsync(BookingId, OwnerId);
        completed.OutstandingSurchargeAmount.Should().Be(0);
        await Assert.ThrowsAsync<ValidationException>(() => service.AmendCheckoutAsync(BookingId, OwnerId, new AmendCheckoutRequest { ExpectedVersion = 2, Reason = "Sửa sau xác nhận" }));
    }

    [Theory]
    [InlineData(-1, false, null)]
    [InlineData(999, false, null)]
    [InlineData(1200, true, " ")]
    public async Task CheckoutRevision_InvalidKilometOrDamageDescriptionDoesNotCreateReport(int km, bool damage, string? description)
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var request = CheckoutRequest(DateTime.UtcNow.AddMinutes(-1));
        request.OdometerKm = km; request.DamageNoted = damage; request.DamageDescription = description;
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(BookingId, OwnerId, request));
        (await db.InspectionReports.AnyAsync(r => r.Type == "CheckOut")).Should().BeFalse();
    }

    [Fact]
    public async Task CheckoutRevision_OpenDisputeBlocksOwnerEdits()
    {
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true);
        db.Disputes.Add(new Dispute { BookingId = BookingId, Status = "Investigating" }); await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.AmendCheckoutAsync(BookingId, OwnerId, new AmendCheckoutRequest
            { ExpectedVersion = 1, Reason = "Sửa giờ", ActualReturnAt = DateTime.UtcNow.AddMinutes(-1), OdometerKm = 1200 }));
        (await db.InspectionReports.SingleAsync(r => r.Type == "CheckOut")).Version.Should().Be(1);
    }
}
