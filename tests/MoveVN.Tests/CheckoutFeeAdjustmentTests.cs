using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    [Theory]
    [InlineData(0, 100000)]
    [InlineData(70000, 30000)]
    [InlineData(120000, 0)]
    public async Task CheckoutDecision_ReplacesPaidFee_RefundsDifference_OnlyAdditionalAmountRemainsDue(int finalFee, int refund)
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2)); booking.Status = "Returned";
        db.Wallets.Add(new Wallet { UserId = OwnerId, Balance = 100_000m });
        var term = new BookingSurchargeTerm { BookingId = booking.Id, FeeType = "LateReturn", UnitPrice = 10000m, CalculationMethod = "PerHour" };
        db.BookingSurchargeTerms.Add(term);
        var report = new InspectionReport { BookingId = booking.Id, Type = "CheckOut", ActualReturnAt = DateTime.UtcNow.AddHours(-1) };
        db.InspectionReports.Add(report); await db.SaveChangesAsync();
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = booking.Id, BookingSurchargeTermId = term.Id, FeeType = "LateReturn", Amount = 100_000m, Status = "Charged" });
        await db.SaveChangesAsync();
        var service = new CheckoutReportService(new BookingRepository(db), wallet);
        var dispute = new Dispute { Id = 880, BookingId = booking.Id, Resolution = "Điều chỉnh mức phạt", Status = "Resolved", DecidedBy = 900 };
        await new DisputeRepository(db).ExecuteInTransactionAsync(async ct =>
        {
            await service.ApplyDecisionAsync(booking, dispute, new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = finalFee }, ct);
            await db.SaveChangesAsync(ct);
        });
        db.ChangeTracker.Clear();
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(100_000m - refund);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100_000m + refund);
        var active = await db.BookingSurcharges.Where(f => f.Status != "Cancelled").ToListAsync();
        active.Sum(f => f.Amount).Should().Be(finalFee);
        active.Where(f => f.Status == "Unpaid").Sum(f => f.Amount).Should().Be(Math.Max(finalFee - 100_000, 0));
        (await db.InspectionReports.SingleAsync()).Version.Should().Be(2);
        (await db.Set<InspectionReportRevision>().CountAsync()).Should().Be(2);
        (await db.WalletTransactions.CountAsync()).Should().Be(refund > 0 ? 2 : 0);
    }

    [Fact]
    public async Task CheckoutDecision_WaiverCancelsPendingFeeBeforeCustomerCanBeCharged()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2)); booking.Status = "Returning";
        db.InspectionReports.Add(new InspectionReport { BookingId = booking.Id, Type = "CheckOut" });
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = booking.Id, FeeType = "LateReturn", Amount = 100_000m, Status = "PendingConfirmation" });
        await db.SaveChangesAsync();
        await new CheckoutReportService(new BookingRepository(db), wallet).ApplyDecisionAsync(booking,
            new Dispute { Id = 881, Resolution = "Không phạt" }, new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = 0 }, default);
        await db.SaveChangesAsync();
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Cancelled");
        (await db.Wallets.SingleAsync()).Balance.Should().Be(100_000m);
    }

    [Fact]
    public async Task CheckoutDecision_InsufficientRefundDoesNotMarkFeeReplaced()
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2)); booking.Status = "Returned";
        db.Wallets.Add(new Wallet { UserId = OwnerId, Balance = 0m });
        db.InspectionReports.Add(new InspectionReport { BookingId = booking.Id, Type = "CheckOut" });
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = booking.Id, FeeType = "LateReturn", Amount = 100_000m, Status = "Charged" });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => new CheckoutReportService(new BookingRepository(db), wallet).ApplyDecisionAsync(booking,
            new Dispute { Id = 882, Resolution = "Miễn phạt" }, new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = 0 }, default));
        db.ChangeTracker.Clear();
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Charged");
        (await db.InspectionReports.SingleAsync()).Version.Should().Be(1);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
    }
}
