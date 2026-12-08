using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    private static async Task<(BookingWalletService Wallet, AppDbContext Db, Booking Booking, long CleaningId)> SeedDisputeFees(string status, string bookingStatus = "Returned")
    {
        var (wallet, db) = CreateService(Guid.NewGuid().ToString());
        var booking = await SeedDepositPaidBookingAsync(db, DateTime.UtcNow.AddDays(-2));
        booking.Status = bookingStatus;
        db.Wallets.Add(new Wallet { UserId = OwnerId, Balance = 300000 });
        var late = new BookingSurchargeTerm { BookingId = booking.Id, FeeType = "LateReturn", Name = "Trả trễ", MaxAmount = 200000 };
        var mileage = new BookingSurchargeTerm { BookingId = booking.Id, FeeType = "ExcessMileage", Name = "Vượt km", MaxAmount = 200000 };
        var cleaning = new BookingSurchargeTerm { BookingId = booking.Id, FeeType = "Cleaning", Name = "Vệ sinh", MaxAmount = 100000 };
        db.BookingSurchargeTerms.AddRange(late, mileage, cleaning);
        db.InspectionReports.AddRange(new InspectionReport { BookingId = booking.Id, Type = "CheckIn", OdometerKm = 1000 }, new InspectionReport { BookingId = booking.Id, Type = "CheckOut", OdometerKm = 1300 });
        await db.SaveChangesAsync();
        foreach (var (term, amount) in new[] { (late, 40000m), (mileage, 80000m), (cleaning, 60000m) })
            db.BookingSurcharges.Add(new BookingSurcharge { BookingId = booking.Id, BookingSurchargeTermId = term.Id, FeeType = term.FeeType, Name = term.Name, Amount = amount, Status = status });
        await db.SaveChangesAsync();
        return (wallet, db, booking, cleaning.Id);
    }

    [Theory]
    [InlineData("PendingConfirmation", "Returning")]
    [InlineData("Unpaid", "Returned")]
    [InlineData("ExternalPending", "Returned")]
    [InlineData("Charged", "Completed")]
    [InlineData("PaidExternal", "Completed")]
    public async Task DisputeAllFees_AdjustsEachFeeAndRefundsOnlyMoneyAlreadyPaid(string status, string bookingStatus)
    {
        var (wallet, db, booking, cleaning) = await SeedDisputeFees(status, bookingStatus);
        var checkout = new CheckoutReportService(new BookingRepository(db), wallet);
        await new DisputeRepository(db).ExecuteInTransactionAsync(async ct => {
            await checkout.ApplyDecisionAsync(booking, new Dispute { Id = 9001, Resolution = "Giảm phụ thu" }, new() {
                ExpectedVersion = 1, FinalLateReturnFee = 10000, FinalExcessMileageFee = 20000,
                AdditionalSurchargeAdjustments = [new() { TermId = cleaning, FinalAmount = 30000 }],
                RefundExternalPaymentsToWallet = status == "PaidExternal"
            }, ct);
            await db.SaveChangesAsync(ct);
        });
        var active = await db.BookingSurcharges.Where(f => f.Status != "Cancelled").ToListAsync();
        active.Sum(f => f.Amount).Should().Be(60000);
        active.Single(f => f.FeeType == "ExcessMileage").Amount.Should().Be(20000);
        active.Single(f => f.FeeType == "Cleaning").Amount.Should().Be(30000);
        var paid = status is "Charged" or "PaidExternal";
        active.Should().OnlyContain(f => f.Status == status);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(paid ? 220000 : 100000);
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(paid ? 180000 : 300000);
        (await db.WalletTransactions.CountAsync()).Should().Be(paid ? 2 : 0);
    }

    [Fact]
    public async Task DisputeFeeRefund_InsufficientOwnerWalletLeavesFeesUnchangedUntilRetry()
    {
        var (wallet, db, booking, cleaning) = await SeedDisputeFees("Charged", "Completed");
        var owner = await db.Wallets.SingleAsync(w => w.UserId == OwnerId);
        owner.Balance = 0; await db.SaveChangesAsync();
        var checkout = new CheckoutReportService(new BookingRepository(db), wallet);
        var dispute = new Dispute { Id = 9005 };
        var adjustment = new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = 0, FinalExcessMileageFee = 0,
            AdditionalSurchargeAdjustments = [new() { TermId = cleaning, FinalAmount = 0 }] };
        await Assert.ThrowsAsync<ValidationException>(() => checkout.ApplyDecisionAsync(booking, dispute, adjustment, default));
        db.WalletTransactions.Should().BeEmpty();
        (await db.BookingSurcharges.ToListAsync()).Should().OnlyContain(f => f.Status == "Charged");
        (await db.InspectionReports.SingleAsync(r => r.Type == "CheckOut")).Version.Should().Be(1);
        owner.Balance = 180000; await db.SaveChangesAsync();
        await checkout.ApplyDecisionAsync(booking, dispute, adjustment, default);
        await db.SaveChangesAsync();
        owner.Balance.Should().Be(0);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(280000);
        db.WalletTransactions.Should().HaveCount(2);
    }

    [Fact]
    public async Task DisputeAllFees_OptionalFieldsPreserveUnselectedFees()
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("Unpaid");
        await new CheckoutReportService(new BookingRepository(db), wallet).ApplyDecisionAsync(booking, new Dispute { Id = 9002 }, new() { ExpectedVersion = 1, FinalLateReturnFee = 0 }, default);
        await db.SaveChangesAsync();
        var active = await db.BookingSurcharges.Where(f => f.Status != "Cancelled").ToListAsync();
        active.Sum(f => f.Amount).Should().Be(140000);
        active.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(0.5, false)]
    [InlineData(200001, false)]
    [InlineData(20000, true)]
    public async Task DisputeAllFees_RejectsInvalidMoneyOrDuplicateTermsBeforeAnyTransfer(double mileageAmount, bool duplicate)
    {
        var (wallet, db, booking, cleaning) = await SeedDisputeFees("Charged");
        var request = new CheckoutAdjustmentRequest { ExpectedVersion = 1, FinalLateReturnFee = 0, FinalExcessMileageFee = (decimal)mileageAmount };
        if (duplicate) request.AdditionalSurchargeAdjustments = [new() { TermId = cleaning, FinalAmount = 0 }, new() { TermId = cleaning, FinalAmount = 0 }];
        await Assert.ThrowsAsync<ValidationException>(() => new CheckoutReportService(new BookingRepository(db), wallet).ApplyDecisionAsync(booking, new Dispute { Id = 9003 }, request, default));
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
        (await db.BookingSurcharges.CountAsync(f => f.Status == "Charged")).Should().Be(3);
    }

    [Fact]
    public async Task DisputeAllFees_DirectPaidRefundNeedsExplicitConsent()
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("PaidExternal", "Completed");
        await Assert.ThrowsAsync<ValidationException>(() => new CheckoutReportService(new BookingRepository(db), wallet).ApplyDecisionAsync(booking, new Dispute { Id = 9004 }, new() { ExpectedVersion = 1, FinalLateReturnFee = 0 }, default));
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DisputeAllFees_DetailHasCorrectAmountsAndConfirmedReports()
    {
        var (_, db, booking, _) = await SeedDisputeFees("Charged", "Completed");
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "Other", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, Status = "Open" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var detail = (await new DisputeRepository(db).GetDetailByIdAsync(dispute.Id))!;
        var checkout = detail.InspectionReports.Single(r => r.Type == "CheckOut");
        checkout.ExcessMileageFee.Should().Be(80000);
        checkout.AdditionalSurcharges.Single().Amount.Should().Be(60000);
        checkout.PaidSurchargeAmount.Should().Be(180000);
        checkout.IsCustomerConfirmed.Should().BeTrue();
        detail.InspectionReports.Single(r => r.Type == "CheckIn").IsCustomerConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task DisputeAllFees_StaffDecisionWaitsForBothAcceptancesAndClosesUnderlyingReport()
    {
        var (wallet, db, booking, cleaning) = await SeedDisputeFees("Charged", "Completed");
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "Other", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, Status = "Investigating" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var service = new DisputeService(new DisputeRepository(db), DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), wallet, new CheckoutReportService(new BookingRepository(db), wallet));
        await service.MarkInvestigatingAsync(dispute.Id, 900, "Staff");
        await Assert.ThrowsAsync<ValidationException>(() => service.ResolveAsync(dispute.Id, 900, "Staff", new() {
            UpdatedAt = dispute.UpdatedAt, Resolution = "Miễn toàn bộ phụ thu", CompensationDirection = "NoCompensation",
            CheckoutAdjustment = new() { ExpectedVersion = 1, FinalLateReturnFee = 0, FinalExcessMileageFee = 0, AdditionalSurchargeAdjustments = [new() { TermId = cleaning, FinalAmount = 0 }] }
        }));
        await service.ResolveAsync(dispute.Id, 900, "Staff", new() { UpdatedAt = dispute.UpdatedAt, Resolution = "Đề xuất hai bên tự thỏa thuận phụ thu.", CompensationDirection = "NoCompensation" });
        db.WalletTransactions.Should().BeEmpty();
        await service.AcceptResolutionAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt });
        db.WalletTransactions.Should().BeEmpty();
        await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        dispute.Status.Should().Be("Resolved");
        report.Status.Should().Be("Closed");
        (await db.BookingSurcharges.CountAsync(f => f.Status != "Cancelled")).Should().Be(3);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100000);
        await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DisputeRecommendation_ExternalConfirmationDoesNotDependOnWalletBalance()
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("Unpaid", "Completed");
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "Damage", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, Status = "Investigating" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var service = new DisputeService(new DisputeRepository(db), DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), wallet);
        await service.MarkInvestigatingAsync(dispute.Id, 900, "Admin");
        await service.ResolveAsync(dispute.Id, 900, "Admin", new() { UpdatedAt = dispute.UpdatedAt, Resolution = "Bồi thường", CompensationDirection = "CustomerPaysOwner", CompensationAmount = 150000, SettlementMethod = "DepositThenExternal" });
        await service.AcceptResolutionAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt });
        await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        await service.ConfirmExternalSettlementAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt });
        var customerWallet = await db.Wallets.SingleAsync(w => w.UserId == CustomerId);
        customerWallet.Balance = 0; await db.SaveChangesAsync();
        await service.ConfirmExternalSettlementAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        db.ChangeTracker.Clear();
        dispute = await db.Disputes.SingleAsync();
        dispute.Status.Should().Be("Resolved");
        dispute.ExternalSettlementAmount.Should().Be(150000);
        dispute.CustomerExternalConfirmed.Should().BeTrue();
        dispute.OwnerExternalConfirmed.Should().BeTrue();
        dispute.ClosedAt.Should().NotBeNull();
        db.WalletTransactions.Should().BeEmpty();
    }
    [Fact]
    public async Task DisputeOwnerRefund_OnlyRecordsExternalAgreementAndConfirmation()
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("Unpaid", "Completed");
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "Other", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, Status = "Investigating" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var service = new DisputeService(new DisputeRepository(db), DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), wallet);
        await service.MarkInvestigatingAsync(dispute.Id, 900, "Staff");
        await service.ResolveAsync(dispute.Id, 900, "Staff", new() {
            UpdatedAt = dispute.UpdatedAt, Resolution = "Chủ xe bồi thường", CompensationDirection = "OwnerRefundsCustomer",
            CompensationAmount = 50000, SettlementMethod = "DepositThenExternal"
        });
        await service.AcceptResolutionAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt });
        await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        dispute.Status.Should().Be("AwaitingExternalSettlement");
        await service.ConfirmExternalSettlementAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        await service.ConfirmExternalSettlementAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt });
        (await db.Wallets.SingleAsync(w => w.UserId == OwnerId)).Balance.Should().Be(300000);
        (await db.Wallets.SingleAsync(w => w.UserId == CustomerId)).Balance.Should().Be(100000);
        dispute.Status.Should().Be("Resolved");
        report.Status.Should().Be("Closed");
        await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        (await db.WalletTransactions.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0.5)]
    [InlineData(1000000000001)]
    public void DisputeCompensation_RejectsInvalidVNDAmounts(double amount)
        => Assert.Throws<ValidationException>(() => DisputeWorkflowRules.ValidateResolution("Damage", "CustomerPaysOwner", (decimal)amount, null));

    [Theory]
    [InlineData(false, "Investigating")]
    [InlineData(true, "Escalated")]
    public async Task DisputeEvidence_BothPartiesMustRespondAndTheCounterpartyIsNotified(bool adminManaged, string finalStatus)
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("Unpaid");
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "Other", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, Status = "NeedMoreEvidence", EvidenceRequestedFrom = "Both", EvidenceRequestedAt = DateTime.UtcNow.AddMinutes(-1), AdminManaged = adminManaged };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        var capture = (CheckoutReminderTests.NotificationProxy)notifications;
        var service = new DisputeService(new DisputeRepository(db), notifications, wallet);
        await service.AddEvidenceAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt, Message = "Ảnh và lời giải thích của khách" });
        dispute.Status.Should().Be("NeedMoreEvidence");
        dispute.EvidenceRespondedAt.Should().BeNull();
        capture.Requests.Should().Contain(n => n.UserId == OwnerId);
        await service.AddEvidenceAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt, Message = "Phản hồi chủ xe" });
        dispute.Status.Should().Be(finalStatus);
        dispute.EvidenceRespondedAt.Should().NotBeNull();
        (await db.DisputeEvidenceSubmissions.CountAsync()).Should().Be(2);
        capture.Requests.Should().Contain(n => n.UserId == CustomerId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DisputeEvidence_RejectsWrongPartyAndStaleSubmission(bool wrongParty)
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("Unpaid");
        var dispute = new Dispute { BookingId = booking.Id, OpenedBy = CustomerId, Status = "NeedMoreEvidence", EvidenceRequestedFrom = "Customer" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var service = new DisputeService(new DisputeRepository(db), DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), wallet);
        await Assert.ThrowsAsync<ValidationException>(() => service.AddEvidenceAsync(dispute.Id, wrongParty ? OwnerId : CustomerId, wrongParty ? "Owner" : "Customer",
            new() { UpdatedAt = wrongParty ? dispute.UpdatedAt : dispute.UpdatedAt.AddMinutes(-1), Message = "Evidence" }));
        (await db.DisputeEvidenceSubmissions.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task DisputeEscalation_StaffCannotChangeAdminManagedCase()
    {
        var (wallet, db, booking, _) = await SeedDisputeFees("Unpaid");
        var report = new Report { BookingId = booking.Id, ReporterId = CustomerId, ReportType = "Other", Status = "Open" };
        db.Reports.Add(report); await db.SaveChangesAsync();
        var dispute = new Dispute { BookingId = booking.Id, ReportId = report.Id, OpenedBy = CustomerId, Status = "Open" };
        db.Disputes.Add(dispute); await db.SaveChangesAsync();
        var service = new DisputeService(new DisputeRepository(db), DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), wallet);
        await service.MarkInvestigatingAsync(dispute.Id, 900, "Staff");
        await service.ResolveAsync(dispute.Id, 900, "Staff", new() { UpdatedAt = dispute.UpdatedAt, Resolution = "Đã đối chiếu và gửi phương án cho hai bên." });
        await service.EscalateAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt, Resolution = "Yêu cầu Admin xem xét" });
        dispute.AdminManaged.Should().BeTrue();
        await Assert.ThrowsAsync<AppException>(() => service.MarkInvestigatingAsync(dispute.Id, 900, "Staff"));
        await service.MarkInvestigatingAsync(dispute.Id, 901, "Admin");
        await service.ResolveAsync(dispute.Id, 901, "Admin", new() { UpdatedAt = dispute.UpdatedAt, Resolution = "Đã kiểm tra, không phát sinh bồi thường", CompensationDirection = "NoCompensation" });
        dispute.Status.Should().Be("DecisionIssued");
        await service.AcceptResolutionAsync(dispute.Id, CustomerId, "Customer", new() { UpdatedAt = dispute.UpdatedAt });
        await service.AcceptResolutionAsync(dispute.Id, OwnerId, "Owner", new() { UpdatedAt = dispute.UpdatedAt });
        dispute.Status.Should().Be("Resolved");
    }

}
