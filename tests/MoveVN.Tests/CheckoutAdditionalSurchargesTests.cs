using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;
public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task CheckoutAdditional_CreateAmendRemoveAndConfirm_UsesSavedPricesAndMileage()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, wallet: wallet);
        var booking = await db.Bookings.SingleAsync();
        var cleaning = new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "Cleaning", Name = "Vệ sinh", CalculationMethod = "Fixed", UnitPrice = 100000 };
        var custom = new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "Custom", Name = "Phụ thu riêng", CalculationMethod = "PerHour", UnitPrice = 40000, MaxAmount = 90000 };
        db.BookingSurchargeTerms.AddRange(cleaning, custom, new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "ExcessMileage", Name = "Vượt km", CalculationMethod = "PerKm", IncludedKm = 100, AllowanceScope = "PerBooking", UnitPrice = 5000 });
        await db.SaveChangesAsync();
        var request = CheckoutRequest(DateTime.UtcNow.AddMinutes(-1));
        request.OdometerKm = 1250;
        request.AdditionalSurcharges = [new() { TermId = cleaning.Id, Quantity = 1, Note = "Bùn đất trong xe" }, new() { TermId = custom.Id, Quantity = 3, Note = "Phát sinh 3 giờ" }];
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        report.InitialOdometerKm.Should().Be(1000);
        report.TravelledKm.Should().Be(250); report.IncludedKm.Should().Be(100); report.ExcessKm.Should().Be(150);
        report.ExcessMileageFee.Should().Be(750000); report.AdditionalSurcharges.Sum(f => f.Amount).Should().Be(190000);
        report.PendingSurchargeAmount.Should().Be(940000);
        report.Revisions.Last().SnapshotJson.Should().Contain("AdditionalSurcharges");
        wallet.SurchargeCollectionCalls.Should().Be(0);
        await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        (await db.BookingSurcharges.CountAsync(f => f.Status != "Cancelled")).Should().Be(3);
        report = await service.AmendCheckoutAsync(BookingId, OwnerId, new() { ExpectedVersion = 1, Reason = "Bỏ phụ thu riêng", ActualReturnAt = request.ActualReturnAt!.Value, OdometerKm = 1150, AdditionalSurcharges = [new() { TermId = cleaning.Id, Quantity = 1, Note = "Bùn đất trong xe" }] });
        report.PendingSurchargeAmount.Should().Be(350000); report.AdditionalSurcharges.Should().ContainSingle();
        report.Revisions.Last().SnapshotJson.Should().Contain("100000");
        // Older clients omitting the field preserve the selected fees.
        report = await service.AmendCheckoutAsync(BookingId, OwnerId, new() { ExpectedVersion = 2, Reason = "Đối chiếu km", ActualReturnAt = request.ActualReturnAt!.Value, OdometerKm = 1150 });
        report.AdditionalSurcharges.Should().ContainSingle();
        await service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 3);
        (await db.BookingSurcharges.Where(f => f.Status == "Unpaid").SumAsync(f => f.Amount)).Should().Be(350000);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 3));
        wallet.SurchargeCollectionCalls.Should().Be(1);
    }

    [Fact]
    public async Task CheckoutAdditional_ExplicitEmptySelectionRemovesFeeInNewVersion()
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var booking = await db.Bookings.SingleAsync();
        var term = new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "Deodorization", Name = "Khử mùi", CalculationMethod = "Fixed", UnitPrice = 50000 };
        db.BookingSurchargeTerms.Add(term); await db.SaveChangesAsync();
        var request = CheckoutRequest(DateTime.UtcNow.AddMinutes(-1)); request.AdditionalSurcharges = [new() { TermId = term.Id, Note = "Mùi thuốc lá" }];
        await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        var report = await service.AmendCheckoutAsync(BookingId, OwnerId, new() { ExpectedVersion = 1, Reason = "Đã đối chiếu, không phát sinh", ActualReturnAt = request.ActualReturnAt!.Value, OdometerKm = 1200, AdditionalSurcharges = [] });
        report.AdditionalSurcharges.Should().BeEmpty(); report.PendingSurchargeAmount.Should().Be(0);
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Cancelled");
        report.Revisions.First().SnapshotJson.Should().Contain("50000");
    }

    [Fact]
    public async Task CheckoutAdditional_MultipleHelmets_UsesIntegerQuantityAndSavedUnitPrice()
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var booking = await db.Bookings.SingleAsync();
        var term = new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId, FeeType = "Custom", Name = "Mất mũ bảo hiểm", CalculationMethod = "Fixed", UnitPrice = 100000 };
        db.BookingSurchargeTerms.Add(term); await db.SaveChangesAsync();
        var request = CheckoutRequest(DateTime.UtcNow.AddMinutes(-1));
        request.AdditionalSurcharges = [new() { TermId = term.Id, Quantity = 3, Note = "Thiếu 3 mũ bảo hiểm" }];
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        report.AdditionalSurcharges.Should().ContainSingle().Which.Quantity.Should().Be(3);
        report.AdditionalSurcharges.Single().Amount.Should().Be(300000);
        report.PendingSurchargeAmount.Should().Be(300000);
    }

    [Theory]
    [InlineData("Fixed", 1.5, "Reason", false)]
    [InlineData("Fixed", 1, "", false)]
    [InlineData("PerHour", -1, "Reason", false)]
    [InlineData("PerHour", 1.001, "Reason", false)]
    [InlineData("PerHour", 1, "Reason", true)]
    public async Task CheckoutAdditional_RejectsInvalidOrForeignTermsBeforeCreatingReport(string method, decimal quantity, string note, bool foreign)
    {
        var (service, db, _) = CreateService("InProgress", true, true);
        var booking = await db.Bookings.SingleAsync();
        var term = new BookingSurchargeTerm { BookingId = foreign ? 999 : BookingId, VehicleId = booking.VehicleId, FeeType = "Cleaning", Name = "Cleaning", CalculationMethod = method, UnitPrice = 50000 };
        db.BookingSurchargeTerms.Add(term); await db.SaveChangesAsync();
        var request = CheckoutRequest(DateTime.UtcNow.AddMinutes(-1)); request.AdditionalSurcharges = [new() { TermId = term.Id, Quantity = quantity, Note = note }];
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckOutReportAsync(BookingId, OwnerId, request));
        (await db.InspectionReports.CountAsync(r => r.Type == "CheckOut")).Should().Be(0);
        (await db.BookingSurcharges.CountAsync()).Should().Be(0);
    }
}

public partial class BookingWalletServiceTests
{
    [Theory]
    [InlineData("Cleaning", 30000, 30000)]
    [InlineData("Deodorization", 40000, 40000)]
    [InlineData("Custom", 50000, 50000)]
    [InlineData("Cleaning", 150000, 0)]
    public async Task CheckoutAdditionalWallet_CollectsAcceptedFeesOnlyOnce(string type, int amount, int collected)
    {
        var (service, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5)); booking.Status = "Returned";
        db.Wallets.Add(new Wallet { UserId = OwnerId });
        db.BookingSurcharges.AddRange(new BookingSurcharge { BookingId = booking.Id, FeeType = type, Status = "PendingConfirmation", Amount = 20000 }, new BookingSurcharge { BookingId = booking.Id, FeeType = type, Status = "Unpaid", Amount = amount });
        await db.SaveChangesAsync();
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(collected);
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(0);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100000 - collected);
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(collected);
        (await db.BookingSurcharges.SingleAsync(f => f.Status == "PendingConfirmation")).Amount.Should().Be(20000);
    }
}
