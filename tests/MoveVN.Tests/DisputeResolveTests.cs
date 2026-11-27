using FluentAssertions;
using System.Text.Json;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public class DisputeResolveTests
{
    private sealed class FakeDisputeRepository : IDisputeRepository
    {
        public Booking Booking { get; set; } = new() { Id = 77, BookingCode = "BK77", CustomerId = 10, OwnerId = 20, Status = "Completed" };
        public Dispute? Dispute { get; set; } = DefaultDispute();
        public Report? Report { get; set; } = new() { Id = 9, BookingId = 77, ReporterId = 10, ReportType = "Damage", Description = "Damage issue", Status = "Open", CreatedAt = DateTime.UtcNow.AddDays(-1) };
        public List<AuditLog> AuditLogs { get; } = [];
        public Dispute? Updated { get; private set; }

        public Task<Dispute?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
            => Task.FromResult(Dispute is not null && Dispute.Id == id ? Dispute : null);

        public Task<Report?> GetReportByIdAsync(long id, CancellationToken cancellationToken = default)
            => Task.FromResult(Report is not null && Report.Id == id ? Report : null);

        public void Update(Dispute dispute) => Updated = dispute;

        public Task AddAuditLogAsync(AuditLog auditLog, CancellationToken cancellationToken = default)
        {
            auditLog.Id = auditLog.Id == 0 ? AuditLogs.Count + 1 : auditLog.Id;
            AuditLogs.Add(auditLog);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) => action(cancellationToken);
        public Task<Booking?> GetBookingByIdAsync(long bookingId, CancellationToken cancellationToken = default) => Task.FromResult<Booking?>(Booking.Id == bookingId ? Booking : null);

        public Task<DisputeDetailResponse?> GetDetailByIdAsync(long id, CancellationToken cancellationToken = default)
        {
            if (Dispute is null || Report is null || Dispute.Id != id) return Task.FromResult<DisputeDetailResponse?>(null);
            return Task.FromResult<DisputeDetailResponse?>(new DisputeDetailResponse
            {
                Id = Dispute.Id,
                BookingId = Dispute.BookingId,
                BookingCode = Booking.BookingCode,
                OpenedBy = Dispute.OpenedBy,
                CustomerId = Booking.CustomerId,
                OwnerId = Booking.OwnerId,
                Status = Dispute.Status,
                ReportType = Report.ReportType,
                Description = Report.Description,
                Resolution = Dispute.Resolution,
                CompensationDirection = Dispute.CompensationDirection,
                SettlementMethod = Dispute.SettlementMethod,
                PaymentAdjustmentNote = Dispute.PaymentAdjustmentNote,
                CompensationAmount = Dispute.CompensationAmount,
                AdminApprovedAmount = Dispute.AdminApprovedAmount,
                PlatformSettledAmount = Dispute.PlatformSettledAmount,
                ExternalSettlementAmount = Dispute.ExternalSettlementAmount,
                DecidedBy = Dispute.DecidedBy,
                DecisionIssuedAt = Dispute.DecisionIssuedAt,
                ClosedBy = Dispute.ClosedBy,
                ClosedAt = Dispute.ClosedAt,
                ResolvedAt = Dispute.ResolvedAt,
                CreatedAt = Dispute.CreatedAt,
                UpdatedAt = Dispute.UpdatedAt
            });
        }

        public Task<List<long>> GetStaffUserIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult(new List<long> { 501 });
        public Task<List<long>> GetAdminUserIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult(new List<long> { 601 });
        public Task<bool> HasPlatformPaymentAsync(long bookingId, string scope, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<InspectionReport?> GetInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> HasOpenDisputeForBookingAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<decimal> GetCompletedPlatformSettlementForBookingAsync(long bookingId, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task<decimal> GetCompletedDepositRefundForBookingAsync(long bookingId, CancellationToken cancellationToken = default) => Task.FromResult(0m);
        public Task AddDisputeAsync(Dispute dispute, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddReportAsync(Report report, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddEvidenceSubmissionAsync(DisputeEvidenceSubmission submission, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<DisputeListItem> Items, int TotalCount)> GetUserDisputesAsync(long userId, DisputeListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<DisputeListItem> Items, int TotalCount)> GetStaffQueueAsync(DisputeListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<InspectionReport>> GetInspectionReportsAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<CheckInOutImage>> GetCheckInOutImagesAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<DisputeEvidenceSubmissionItem>> GetEvidenceSubmissionsAsync(long disputeId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateReport(Report report) => Report = report;
    }

    private sealed class CapturingNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Created { get; } = [];
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            return Task.FromResult(new NotificationResponse());
        }
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotImplementedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotImplementedException();
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class Fixture
    {
        public FakeDisputeRepository Repository { get; } = new();
        public CapturingNotificationService Notifications { get; } = new();
        public FakeDisputeBookingWalletService Wallet { get; } = new();
        public DisputeService Service { get; }
        public Fixture() => Service = new DisputeService(Repository, Notifications, Wallet);
    }

    private static Dispute DefaultDispute() => new()
    {
        Id = 44,
        BookingId = 77,
        ReportId = 9,
        OpenedBy = 10,
        Status = "Investigating",
        CompensationDirection = "NoCompensation",
        SettlementMethod = "ExternalOnly",
        CreatedAt = DateTime.UtcNow.AddDays(-1),
        UpdatedAt = DateTime.UtcNow.AddMinutes(-5)
    };

    private static ResolveDisputeRequest Request(string direction = "NoCompensation", decimal? amount = null) => new()
    {
        Resolution = " Customer and owner reached decision ",
        CompensationDirection = direction,
        CompensationAmount = amount
    };

    [Fact]
    public async Task UTCID01_StaffResolveDamageNoCompensation_FromInvestigating_IssuesDecision()
    {
        var fx = new Fixture();
        var result = await fx.Service.ResolveAsync(44, 501, "Staff", Request(), CancellationToken.None);
        result.Status.Should().Be("DecisionIssued");
        result.Resolution.Should().Be("Customer and owner reached decision");
        result.ExternalSettlementAmount.Should().Be(0);
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([10, 20]);
    }

    [Fact]
    public async Task UTCID02_StaffResolveDamageCustomerPaysOwner_FromNeedMoreEvidence_IssuesDecision()
    {
        var fx = new Fixture();
        fx.Repository.Dispute!.Status = "NeedMoreEvidence";
        var result = await fx.Service.ResolveAsync(44, 501, "Staff", Request("CustomerPaysOwner", 100000m), CancellationToken.None);
        result.Status.Should().Be("DecisionIssued");
        result.ExternalSettlementAmount.Should().Be(100000m);
    }

    [Fact]
    public async Task UTCID03_AdminResolveDamageOwnerRefundsCustomer_SetsAwaitingExternalSettlement()
    {
        var fx = new Fixture();
        var result = await fx.Service.ResolveAsync(44, 601, "Admin", Request("OwnerRefundsCustomer", 50000m), CancellationToken.None);
        result.Status.Should().Be("AwaitingExternalSettlement");
        result.AdminApprovedAmount.Should().Be(50000m);
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([10, 20, 501, 601]);
    }

    [Fact]
    public async Task UTCID04_AdminResolveNoCompensation_ClosesAsResolved()
    {
        var fx = new Fixture();
        var result = await fx.Service.ResolveAsync(44, 601, "Admin", Request(), CancellationToken.None);
        result.Status.Should().Be("Resolved");
        result.ClosedBy.Should().Be(601);
    }

    [Fact]
    public async Task UTCID05_Resolve_WhenDisputeNotFound_ThrowsNotFound()
    {
        var fx = new Fixture();
        fx.Repository.Dispute = null;
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request(), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID06_Resolve_ByCustomer_ThrowsForbidden()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.ResolveAsync(44, 10, "Customer", Request(), CancellationToken.None));
        ex.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
    }

    [Fact]
    public async Task UTCID07_StaffResolve_AdminManagedDispute_ThrowsForbidden()
    {
        var fx = new Fixture();
        fx.Repository.Dispute!.AdminManaged = true;
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request(), CancellationToken.None));
        ex.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
    }

    [Fact]
    public async Task UTCID08_StaffResolve_FromOpenStatus_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.Dispute!.Status = "Open";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request(), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID09_Resolve_WhenUpdatedAtStale_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request();
        request.UpdatedAt = fx.Repository.Dispute!.UpdatedAt.AddSeconds(-1);
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None));
    }

    [Fact]
    public async Task UTCID10_Resolve_WithBlankResolution_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request();
        request.Resolution = "   ";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None));
    }

    [Fact]
    public async Task UTCID11_Resolve_WithInvalidCompensationDirection_ThrowsValidation()
    {
        var fx = new Fixture();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request("Invalid", 1000m), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID12_Resolve_WithNoCompensationAndAmount_ThrowsValidation()
    {
        var fx = new Fixture();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request("NoCompensation", 1m), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID13_Resolve_WithCompensationDirectionAndMissingAmount_ThrowsValidation()
    {
        var fx = new Fixture();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request("CustomerPaysOwner"), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID14_Resolve_WithNegativeAmount_ThrowsValidation()
    {
        var fx = new Fixture();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request("CustomerPaysOwner", -1m), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID15_ResolvePayment_WithPaymentAdjustmentNoteAndNoCompensation_Succeeds()
    {
        var fx = new Fixture();
        fx.Repository.Report!.ReportType = "Payment";
        var request = Request();
        request.PaymentAdjustmentNote = "Refund outside platform";
        var result = await fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None);
        result.PaymentAdjustmentNote.Should().Be("Refund outside platform");
    }

    [Fact]
    public async Task UTCID16_ResolvePayment_WithoutPaymentAdjustmentNote_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.Report!.ReportType = "Payment";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", Request(), CancellationToken.None));
    }

    [Fact]
    public async Task UTCID17_ResolvePayment_WithCompensationFields_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.Report!.ReportType = "Payment";
        var request = Request("OwnerRefundsCustomer", 1000m);
        request.PaymentAdjustmentNote = "Payment note";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None));
    }

    [Fact]
    public async Task UTCID18_ResolveNonPayment_WithPaymentAdjustmentNote_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request();
        request.PaymentAdjustmentNote = "Payment note";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None));
    }

    [Fact]
    public void UTCID19_Calculator_CustomerPaysOwnerDepositThenExternal_SplitsHeldAndExternalAmounts()
    {
        var result = DisputeSettlementCalculator.Calculate("CustomerPaysOwner", "DepositThenExternal", 100000m, 70000m);
        result.PlatformAmount.Should().Be(70000m);
        result.ExternalAmount.Should().Be(30000m);
    }

    [Fact]
    public void UTCID20_Calculator_DecisionLessThanHeldAmount_UsesOnlyDecisionAmount()
    {
        var result = DisputeSettlementCalculator.Calculate("CustomerPaysOwner", "DepositThenExternal", 50000m, 70000m);
        result.PlatformAmount.Should().Be(50000m);
        result.ExternalAmount.Should().Be(0m);
    }

    [Fact]
    public void UTCID21_Calculator_ExternalOnly_DoesNotUsePlatformAmount()
    {
        var result = DisputeSettlementCalculator.Calculate("CustomerPaysOwner", "ExternalOnly", 50000m, 70000m);
        result.PlatformAmount.Should().Be(0m);
        result.ExternalAmount.Should().Be(50000m);
    }

    [Fact]
    public async Task UTCID22_ResolveCustomerPaysOwner_WhenPayerWalletInsufficient_ForcesExternalOnly()
    {
        var fx = new Fixture();
        fx.Wallet.PayerWalletBalance = 0m;
        var request = Request("CustomerPaysOwner", 100_000m);
        request.SettlementMethod = "DepositThenExternal";

        var result = await fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None);

        result.PlatformSettledAmount.Should().Be(0m);
        result.ExternalSettlementAmount.Should().Be(100_000m);
    }

    [Fact]
    public async Task UTCID23_ResolveCustomerPaysOwner_WhenPayerWalletHasBalance_UsesWalletFirst()
    {
        var fx = new Fixture();
        fx.Wallet.PayerWalletBalance = 100_000m;
        var request = Request("CustomerPaysOwner", 100_000m);
        request.SettlementMethod = "DepositThenExternal";

        var result = await fx.Service.ResolveAsync(44, 501, "Staff", request, CancellationToken.None);

        result.PlatformSettledAmount.Should().Be(100_000m);
        result.ExternalSettlementAmount.Should().Be(0m);
    }

    // --- Phase 1: chặn dead-end trước khi ghi nhận xác nhận ---

    [Fact]
    public async Task UTCID24_ConfirmExternal_WhenPayerWalletShort_ThrowsAndKeepsPendingConfirmation()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "AwaitingExternalSettlement";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        dispute.CustomerExternalConfirmed = true;
        dispute.UpdatedAt = DateTime.UtcNow;
        fx.Wallet.PayerWalletBalance = 40_000m;

        await Assert.ThrowsAsync<ValidationException>(() =>
            fx.Service.ConfirmExternalSettlementAsync(44, 20, "Owner", new ConfirmExternalSettlementRequest(), CancellationToken.None));

        dispute.OwnerExternalConfirmed.Should().BeFalse();
        dispute.Status.Should().Be("AwaitingExternalSettlement");
        fx.Wallet.TransferCalls.Should().Be(0);
    }

    [Fact]
    public async Task UTCID25_ConfirmExternal_WhenPayerWalletSufficient_ClosesAndTransfersOnce()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "AwaitingExternalSettlement";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        dispute.CustomerExternalConfirmed = true;
        dispute.UpdatedAt = DateTime.UtcNow;
        fx.Wallet.PayerWalletBalance = 100_000m;

        var result = await fx.Service.ConfirmExternalSettlementAsync(
            44, 20, "Owner", new ConfirmExternalSettlementRequest(), CancellationToken.None);

        result.Status.Should().Be("Resolved");
        dispute.OwnerExternalConfirmed.Should().BeTrue();
        fx.Wallet.TransferCalls.Should().Be(1);
        fx.Wallet.PayerWalletBalance.Should().Be(0m);
    }

    [Fact]
    public async Task UTCID26_AcceptResolution_WhenPayerWalletShort_ThrowsAndKeepsBothAcceptFlags()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "DecisionIssued";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        dispute.CustomerAccepted = true;
        dispute.UpdatedAt = DateTime.UtcNow;
        fx.Wallet.PayerWalletBalance = 0m;

        await Assert.ThrowsAsync<ValidationException>(() =>
            fx.Service.AcceptResolutionAsync(44, 20, "Owner", new ConfirmExternalSettlementRequest(), CancellationToken.None));

        dispute.OwnerAccepted.Should().BeFalse();
        dispute.Status.Should().Be("DecisionIssued");
        fx.Wallet.TransferCalls.Should().Be(0);
    }

    [Fact]
    public async Task UTCID27_AcceptResolution_FirstPartyStillRecordsAccept_WhenPayerWalletShort()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "DecisionIssued";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        dispute.UpdatedAt = DateTime.UtcNow;
        fx.Wallet.PayerWalletBalance = 0m;

        await fx.Service.AcceptResolutionAsync(44, 10, "Customer", new ConfirmExternalSettlementRequest(), CancellationToken.None);

        dispute.CustomerAccepted.Should().BeTrue();
        dispute.OwnerAccepted.Should().BeFalse();
        fx.Wallet.TransferCalls.Should().Be(0);
    }

    [Fact]
    public async Task UTCID28_AdminClose_WhenPayerWalletShort_ThrowsAndDoesNotClose()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "Investigating";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        fx.Wallet.PayerWalletBalance = 0m;

        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.AdminCloseAsync(
            44, 601, new AdminCloseDisputeRequest { Reason = "Đóng hồ sơ" }, CancellationToken.None));

        dispute.Status.Should().Be("Investigating");
        dispute.ClosedAt.Should().BeNull();
        fx.Wallet.TransferCalls.Should().Be(0);
    }

    // --- Phase 2: idempotency quyết toán + ý nghĩa cờ ---

    [Fact]
    public async Task UTCID29_ConfirmExternal_WhenPlatformAlreadySettled_DoesNotTransferAgain()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "AwaitingExternalSettlement";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        dispute.PlatformSettlementCompletedAt = DateTime.UtcNow.AddMinutes(-1);
        dispute.CustomerExternalConfirmed = true;
        dispute.UpdatedAt = DateTime.UtcNow;
        fx.Wallet.PayerWalletBalance = 0m;

        var result = await fx.Service.ConfirmExternalSettlementAsync(
            44, 20, "Owner", new ConfirmExternalSettlementRequest(), CancellationToken.None);

        result.Status.Should().Be("Resolved");
        fx.Wallet.TransferCalls.Should().Be(0);
        dispute.OwnerExternalConfirmed.Should().BeTrue();
    }

    [Fact]
    public async Task UTCID30_AdminClose_WhenTransferFails_DoesNotSilentlyMoveAmountToExternal()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "Investigating";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        fx.Wallet.PayerWalletBalance = 100_000m;
        fx.Wallet.ForceTransferFailure = true;

        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.AdminCloseAsync(
            44, 601, new AdminCloseDisputeRequest { Reason = "Đóng hồ sơ" }, CancellationToken.None));

        dispute.PlatformSettledAmount.Should().Be(100_000m);
        dispute.ExternalSettlementAmount.Should().Be(0m);
        dispute.PlatformSettlementCompletedAt.Should().BeNull();
    }

    [Fact]
    public async Task UTCID31_AdminClose_WhenTransferSucceeds_SetsSettlementCompletedFlag()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "Investigating";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 0m;
        fx.Wallet.PayerWalletBalance = 100_000m;

        var result = await fx.Service.AdminCloseAsync(
            44, 601, new AdminCloseDisputeRequest { Reason = "Đóng hồ sơ" }, CancellationToken.None);

        result.Status.Should().Be("Resolved");
        dispute.PlatformSettlementCompletedAt.Should().NotBeNull();
        fx.Wallet.TransferCalls.Should().Be(1);
        fx.Wallet.PayerWalletBalance.Should().Be(0m);
    }

    [Fact]
    public async Task UTCID32_AdminClose_WhenNoPlatformAmount_ClosesWithoutTransfer()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "Investigating";
        dispute.PlatformSettledAmount = 0m;
        dispute.ExternalSettlementAmount = 0m;
        fx.Wallet.PayerWalletBalance = 0m;

        var result = await fx.Service.AdminCloseAsync(
            44, 601, new AdminCloseDisputeRequest { Reason = "Đóng hồ sơ" }, CancellationToken.None);

        result.Status.Should().Be("Resolved");
        dispute.PlatformSettlementCompletedAt.Should().BeNull();
        fx.Wallet.TransferCalls.Should().Be(0);
    }

    [Fact]
    public async Task ConfirmExternal_RetryAfterResolutionDoesNotTransferOrNotifyAgain()
    {
        var fx = new Fixture();
        var dispute = fx.Repository.Dispute!;
        dispute.Status = "AwaitingExternalSettlement";
        dispute.CompensationDirection = "CustomerPaysOwner";
        dispute.PlatformSettledAmount = 100_000m;
        dispute.ExternalSettlementAmount = 50_000m;
        dispute.CustomerExternalConfirmed = true;
        fx.Wallet.PayerWalletBalance = 100_000m;
        var request = new ConfirmExternalSettlementRequest { UpdatedAt = dispute.UpdatedAt };
        await fx.Service.ConfirmExternalSettlementAsync(44, 20, "Owner", request);
        var notifications = fx.Notifications.Created.Count;

        (await fx.Service.ConfirmExternalSettlementAsync(44, 20, "Owner", request)).Status.Should().Be("Resolved");
        fx.Wallet.TransferCalls.Should().Be(1);
        fx.Notifications.Created.Count.Should().Be(notifications);
        await Assert.ThrowsAsync<AppException>(() => fx.Service.ConfirmExternalSettlementAsync(44, 999, "Customer", request));
    }

    // --- Phase 5a: deep link theo vai trò ---

    [Fact]
    public async Task UTCID33_Notifications_CarryRoleSpecificDisputeTargetPath()
    {
        var fx = new Fixture();

        await fx.Service.ResolveAsync(44, 601, "Admin", Request("OwnerRefundsCustomer", 50_000m), CancellationToken.None);

        var paths = fx.Notifications.Created.ToDictionary(
            notification => notification.UserId,
            notification => JsonDocument.Parse(notification.DataJson!).RootElement.GetProperty("targetPath").GetString());

        paths[10].Should().Be("/customer/disputes?disputeId=44");
        paths[20].Should().Be("/owner/disputes?disputeId=44");
        paths[501].Should().Be("/staff/disputes?disputeId=44");
        paths[601].Should().Be("/admin/disputes?disputeId=44");
    }
}
