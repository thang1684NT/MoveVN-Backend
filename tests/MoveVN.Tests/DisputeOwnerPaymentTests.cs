using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using System.Reflection;

namespace MoveVN.Tests;

public class DisputeOwnerPaymentTests
{
    private static DisputeDetailResponse Payable() => new()
    {
        Id = 7, BookingId = 42, OwnerId = 20, ReportType = "Other", Status = "AwaitingExternalSettlement",
        CompensationDirection = "CustomerPaysOwner", ExternalSettlementAmount = 500000
    };

    private static OwnerProfile Bank() => new()
    {
        UserId = 20, BankName = "Vietcombank", BankBin = "970436",
        BankAccountNumber = "0123456789", BankAccountHolderName = "NGUYEN VAN A"
    };

    [Fact]
    public void QrMatchesExistingWebVietQrEncoder_IncludingLeadingZeroAccountAndCrc()
    {
        var payment = DisputeOwnerPayment.Create(Payable(), Bank())!;
        payment.QrCode.Should().Be("00020101021238540010A00000072701240006970436011001234567890208QRIBFTTA530370454065000005802VN62210817MOVEVN TC 7 BK 4263047289");
        payment.Amount.Should().Be(500000);
        payment.TransferContent.Should().Be("MOVEVN TC 7 BK 42");
    }

    [Theory]
    [InlineData("Open", "CustomerPaysOwner", false, 500000)]
    [InlineData("DecisionIssued", "CustomerPaysOwner", false, 500000)]
    [InlineData("Resolved", "CustomerPaysOwner", false, 500000)]
    [InlineData("AwaitingExternalSettlement", "OwnerRefundsCustomer", false, 500000)]
    [InlineData("AwaitingExternalSettlement", "NoCompensation", false, 500000)]
    [InlineData("AwaitingExternalSettlement", "CustomerPaysOwner", true, 500000)]
    [InlineData("AwaitingExternalSettlement", "CustomerPaysOwner", false, 0)]
    public void NoOwnerBankDetails_WhenCustomerShouldNotPay(string status, string direction, bool paid, int amount)
    {
        var detail = Payable(); detail.Status = status; detail.CompensationDirection = direction;
        detail.CustomerExternalConfirmed = paid; detail.ExternalSettlementAmount = amount;
        DisputeOwnerPayment.Create(detail, Bank()).Should().BeNull();
    }

    [Theory]
    [InlineData("ReimburseOwner", "AwaitingPayment", true)]
    [InlineData("CustomerPaysAuthority", "AwaitingPayment", false)]
    [InlineData("ReimburseOwner", "AwaitingCustomerResponse", false)]
    [InlineData("ReimburseOwner", "PaymentProofSubmitted", false)]
    [InlineData("ReimburseOwner", "Resolved", false)]
    [InlineData("ReimburseOwner", "Rejected", false)]
    public void TrafficFine_OnlyOffersOwnerQrForAcceptedReimbursement(string mode, string status, bool payable)
    {
        var detail = Payable(); detail.ReportType = "TrafficFine"; detail.Status = "Investigating";
        detail.TrafficFine = new() { PaymentMode = mode, Status = status, Amount = 250000 };
        var payment = DisputeOwnerPayment.Create(detail, Bank());
        (payment is not null).Should().Be(payable);
        if (payable) payment!.Amount.Should().Be(250000);
    }

    [Fact]
    public void MissingOrWrongOwnerBank_DoesNotProducePaymentInstructions()
    {
        DisputeOwnerPayment.Create(Payable(), null).Should().BeNull();
        var bank = Bank(); bank.UserId = 99;
        DisputeOwnerPayment.Create(Payable(), bank).Should().BeNull();
        bank = Bank(); bank.BankAccountHolderName = " ";
        DisputeOwnerPayment.Create(Payable(), bank).Should().BeNull();
    }

    [Fact]
    public void LegacyBank_ResolvesKnownName_AndFallsBackToManualDetailsForUnknownBank()
    {
        var bank = Bank(); bank.BankBin = null;
        DisputeOwnerPayment.Create(Payable(), bank)!.QrCode.Should().NotBeNull();
        bank.BankName = "Unknown bank";
        var payment = DisputeOwnerPayment.Create(Payable(), bank)!;
        payment.QrCode.Should().BeNull();
        payment.BankAccountNumber.Should().Be("0123456789");
    }

    [Fact]
    public async Task OldCompletedBooking_UsesCurrentOwnerBank_AndKeepsParticipantAuthorization()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.AddRange(new User { Id = 10, FullName = "Customer" }, new User { Id = 20, FullName = "Owner" });
        db.OwnerProfiles.Add(Bank());
        db.Bookings.Add(new Booking { Id = 42, OwnerId = 20, CustomerId = 10, Status = "Completed", CompletedAt = DateTime.UtcNow.AddYears(-1) });
        db.Reports.Add(new Report { Id = 5, BookingId = 42, ReporterId = 10, ReportType = "Other" });
        db.Disputes.Add(new Dispute { Id = 7, BookingId = 42, ReportId = 5, OpenedBy = 10, Status = "AwaitingExternalSettlement", CompensationDirection = "CustomerPaysOwner", ExternalSettlementAmount = 500000 });
        await db.SaveChangesAsync();
        var repository = new DisputeRepository(db);
        var service = new DisputeService(repository, DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), new FakeDisputeBookingWalletService());

        var detail = await service.GetByIdAsync(7, 10, false);
        detail.OwnerPayment!.BankAccountNumber.Should().Be("0123456789");
        db.OwnerProfiles.Single().BankAccountNumber = "0987654321";
        await db.SaveChangesAsync();
        (await service.GetByIdAsync(7, 10, false)).OwnerPayment!.BankAccountNumber.Should().Be("0987654321");
        await Assert.ThrowsAsync<AppException>(() => service.GetByIdAsync(7, 99, false));
        db.WalletTransactions.Should().BeEmpty();
        db.Disputes.Single().CustomerExternalConfirmed.Should().BeFalse();
    }
}
