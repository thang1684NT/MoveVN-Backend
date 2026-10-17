using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("PerBooking", 1250, null, 50, 250000)]
    [InlineData("PerDay", 1650, null, 50, 250000)]
    [InlineData("PerBooking", 1200, null, 0, 0)]
    [InlineData("PerBooking", 1250, 100000, 50, 100000)]
    public void Mileage_UsesBookedAllowanceAndCap(string scope, int finalKm, int? cap, int excess, int amount)
    {
        var result = ExcessMileageSurchargeCalculator.Calculate(new Booking { TotalDays = 3 }, 1000, finalKm,
            new BookingSurchargeTerm { CalculationMethod = "PerKm", IncludedKm = 200, AllowanceScope = scope, UnitPrice = 5000, MaxAmount = cap });
        result!.ExcessKm.Should().Be(excess); result.Amount.Should().Be(amount);
    }

    [Fact]
    public async Task Mileage_CreateAmendAndConfirm_ReplacesPendingFeesAndRejectsStaleVersion()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("InProgress", true, true, wallet: wallet);
        var booking = await db.Bookings.SingleAsync();
        db.BookingSurchargeTerms.Add(new BookingSurchargeTerm { BookingId = BookingId, VehicleId = booking.VehicleId,
            FeeType = "ExcessMileage", Name = "Vượt km", CalculationMethod = "PerKm", IncludedKm = 100,
            AllowanceScope = "PerBooking", UnitPrice = 5000 });
        await db.SaveChangesAsync();
        var request = CheckoutRequest(DateTime.UtcNow.AddMinutes(-1)); request.OdometerKm = 1250;
        var report = await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        report.ExcessMileageFee.Should().Be(750000); report.PendingSurchargeAmount.Should().Be(750000);
        report.TravelledKm.Should().Be(250); report.ExcessKm.Should().Be(150);
        wallet.SurchargeCollectionCalls.Should().Be(0);
        report = await service.AmendCheckoutAsync(BookingId, OwnerId, new AmendCheckoutRequest {
            ExpectedVersion = 1, Reason = "Đối chiếu đồng hồ km", ActualReturnAt = request.ActualReturnAt!.Value, OdometerKm = 1150 });
        report.ExcessMileageFee.Should().Be(250000); report.PendingSurchargeAmount.Should().Be(250000);
        report.Revisions.Last().SnapshotJson.Should().Contain("ExcessMileageFee").And.Contain("250000");
        (await db.BookingSurcharges.CountAsync(f => f.Status == "Cancelled")).Should().Be(1);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 1));
        await service.ConfirmCheckOutAsync(BookingId, CustomerId, expectedVersion: 2);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        (await db.BookingSurcharges.SingleAsync(f => f.Status != "Cancelled")).Status.Should().Be("Unpaid");
    }

    [Fact]
    public void Mileage_MissingReadingRequiresReconciliation()
    {
        Action calculate = () => ExcessMileageSurchargeCalculator.Calculate(new Booking(), null, 1200,
            new BookingSurchargeTerm { CalculationMethod = "PerKm", IncludedKm = 200, UnitPrice = 5000 });
        calculate.Should().Throw<ValidationException>();
    }

    [Fact]
    public void InspectionPdf_RendersVietnameseAndBothReportTypes()
    {
        var booking = new BookingResponse { Id = 51, BookingCode = "BK-PDF-TEST", CustomerName = "Nguyễn Văn An", OwnerName = "Trần Thị Bình",
            VehicleName = "Honda City", TotalAmount = 2000000, EscrowAmount = 500000,
            StartDate = DateTime.UtcNow.AddDays(-3), EndDate = DateTime.UtcNow };
        foreach (var type in new[] { "CheckIn", "CheckOut" })
        {
            var report = new InspectionReportResponse { Id = 60, Type = type, Version = 2, CreatedAt = DateTime.UtcNow,
                OdometerKm = 1250, FuelLevel = "Đầy", DamageNoted = true, DamageDescription = "Vết xước nhỏ ở cửa xe bên trái.",
                TravelledKm = 250, IncludedKm = 200, ExcessKm = 50, ExcessMileageFee = 250000, PendingSurchargeAmount = 250000 };
            var bytes = new InspectionPdfGenerator().Generate(booking, report);
            System.Text.Encoding.ASCII.GetString(bytes.Take(5).ToArray()).Should().Be("%PDF-");
            var directory = Environment.GetEnvironmentVariable("MOVEVN_PDF_QA_DIR");
            if (directory is not null) { Directory.CreateDirectory(directory); File.WriteAllBytes(Path.Combine(directory, $"{type}.pdf"), bytes); }
        }
    }
}

public partial class BookingWalletServiceTests
{
    [Theory]
    [InlineData(30000, 30000, "Charged")]
    [InlineData(150000, 0, "Unpaid")]
    public async Task MileageWallet_CollectsOnlyAcceptedFeesOnce_LeavesInsufficientBalanceUnpaid(int amount, int collected, string status)
    {
        var (service, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(5)); booking.Status = "Returned";
        db.Wallets.Add(new Wallet { UserId = OwnerId });
        db.BookingSurcharges.AddRange(
            new BookingSurcharge { BookingId = booking.Id, FeeType = "ExcessMileage", Status = "PendingConfirmation", Amount = 20000 },
            new BookingSurcharge { BookingId = booking.Id, FeeType = "ExcessMileage", Status = "Unpaid", Amount = amount });
        await db.SaveChangesAsync();
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(collected);
        db.ChangeTracker.Clear(); booking = await db.Bookings.SingleAsync();
        (await db.BookingSurcharges.SingleAsync(f => f.Amount == amount)).Status.Should().Be(status);
        (await service.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow)).Should().Be(0);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100000 - collected);
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(collected);
    }
}
