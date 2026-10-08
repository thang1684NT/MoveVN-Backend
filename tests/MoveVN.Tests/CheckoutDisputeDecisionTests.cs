using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    [Theory]
    [InlineData("Staff")]
    [InlineData("Admin")]
    public async Task CheckoutDispute_FinalDecisionWaivesFeeExactlyOnce_StaffWaitsForBothParties(string role)
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2)); booking.Status = "Returning";
        db.InspectionReports.Add(new InspectionReport { BookingId = booking.Id, Type = "CheckOut" });
        db.BookingSurcharges.Add(new BookingSurcharge { BookingId = booking.Id, FeeType = "LateReturn", Amount = 100_000m, Status = "PendingConfirmation" });
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "LateReturn", Description = "Giờ trả bị nhập sai", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, AssignedStaffId = 900, Status = "Investigating" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var service = new DisputeService(new DisputeRepository(db),
            DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), wallet,
            new CheckoutReportService(new BookingRepository(db), wallet));
        await service.ResolveAsync(dispute.Id, 900, role, new ResolveDisputeRequest
        {
            Resolution = "Không phạt trả trễ", CompensationDirection = "NoCompensation", UpdatedAt = dispute.UpdatedAt,
            // Also verify the fallback for an old admin client.
            CheckoutAdjustment = role == "Admin" ? null : new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = 0 }
        });
        if (role == "Staff")
        {
            (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PendingConfirmation");
            (await db.InspectionReports.SingleAsync()).Version.Should().Be(1);
            await service.AcceptResolutionAsync(dispute.Id, CustomerId, "Customer", new ConfirmExternalSettlementRequest { UpdatedAt = dispute.UpdatedAt });
            (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PendingConfirmation");
            await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new ConfirmExternalSettlementRequest { UpdatedAt = dispute.UpdatedAt });
            await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new ConfirmExternalSettlementRequest { UpdatedAt = dispute.UpdatedAt });
        }
        dispute.Status.Should().Be("Resolved"); dispute.CheckoutAdjustmentAppliedAt.Should().NotBeNull();
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Cancelled");
        (await db.InspectionReports.SingleAsync()).Version.Should().Be(2);
        (await db.Set<InspectionReportRevision>().CountAsync()).Should().Be(2);
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
    }
}
