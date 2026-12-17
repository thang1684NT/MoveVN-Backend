using FluentAssertions;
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

public class DisputeCreateTests
{
    private sealed class FakeDisputeRepository : IDisputeRepository
    {
        public Booking? Booking { get; set; } = DefaultBooking();
        public bool HasOpenDispute { get; set; }
        public bool HasPlatformPayment { get; set; } = true;
        public InspectionReport? CheckOutReport { get; set; } = new()
        {
            Id = 5,
            BookingId = 77,
            Type = "CheckOut",
            CreatedAt = DateTime.UtcNow.AddHours(-1)
        };
        public List<long> StaffIds { get; set; } = [501];
        public List<long> AdminIds { get; set; } = [601];
        public bool ReturnDetail { get; set; } = true;
        public List<Report> Reports { get; } = [];
        public List<Dispute> Disputes { get; } = [];
        public List<AuditLog> AuditLogs { get; } = [];

        public Task<bool> HasAdminReceivedAsync(long disputeId, long adminId, CancellationToken cancellationToken = default)
            => Task.FromResult(AuditLogs.Any(log => log.EntityType == "Dispute" && log.EntityId == disputeId
                && log.ActorId == adminId && log.ActorRole == "Admin" && log.Action == "DisputeInvestigating"));

        public Task<Booking?> GetBookingByIdAsync(long bookingId, CancellationToken cancellationToken = default)
            => Task.FromResult(Booking is not null && Booking.Id == bookingId ? Booking : null);

        public Task<bool> HasOpenDisputeForBookingAsync(long bookingId, CancellationToken cancellationToken = default)
            => Task.FromResult(HasOpenDispute);

        public Task<bool> HasPlatformPaymentAsync(long bookingId, string scope, CancellationToken cancellationToken = default)
            => Task.FromResult(HasPlatformPayment);

        public Task<InspectionReport?> GetInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default)
            => Task.FromResult(CheckOutReport is not null && CheckOutReport.BookingId == bookingId && CheckOutReport.Type == type ? CheckOutReport : null);

        public Task AddReportAsync(Report report, CancellationToken cancellationToken = default)
        {
            report.Id = report.Id == 0 ? Reports.Count + 1 : report.Id;
            Reports.Add(report);
            return Task.CompletedTask;
        }

        public Task AddDisputeAsync(Dispute dispute, CancellationToken cancellationToken = default)
        {
            dispute.Id = dispute.Id == 0 ? Disputes.Count + 1 : dispute.Id;
            Disputes.Add(dispute);
            return Task.CompletedTask;
        }

        public Task AddAuditLogAsync(AuditLog auditLog, CancellationToken cancellationToken = default)
        {
            auditLog.Id = auditLog.Id == 0 ? AuditLogs.Count + 1 : auditLog.Id;
            AuditLogs.Add(auditLog);
            return Task.CompletedTask;
        }

        public Task<DisputeDetailResponse?> GetDetailByIdAsync(long id, CancellationToken cancellationToken = default)
        {
            if (!ReturnDetail) return Task.FromResult<DisputeDetailResponse?>(null);
            var dispute = Disputes.FirstOrDefault(x => x.Id == id);
            var report = Reports.FirstOrDefault(x => x.Id == dispute?.ReportId);
            if (dispute is null || report is null || Booking is null) return Task.FromResult<DisputeDetailResponse?>(null);

            return Task.FromResult<DisputeDetailResponse?>(new DisputeDetailResponse
            {
                Id = dispute.Id,
                BookingId = dispute.BookingId,
                BookingCode = Booking.BookingCode,
                OpenedBy = dispute.OpenedBy,
                CustomerId = Booking.CustomerId,
                OwnerId = Booking.OwnerId,
                Status = dispute.Status,
                ReportType = report.ReportType,
                Description = report.Description,
                EvidenceUrls = report.EvidenceUrls,
                CompensationDirection = dispute.CompensationDirection,
                SettlementMethod = dispute.SettlementMethod,
                PaymentScope = dispute.PaymentScope,
                CreatedAt = dispute.CreatedAt,
                UpdatedAt = dispute.UpdatedAt
            });
        }

        public Task<List<long>> GetStaffUserIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult(StaffIds);
        public Task<List<long>> GetAdminUserIdsAsync(CancellationToken cancellationToken = default) => Task.FromResult(AdminIds);
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken = default) => action(cancellationToken);

        public Task<Dispute?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<Report?> GetReportByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<decimal> GetCompletedPlatformSettlementForBookingAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<decimal> GetCompletedDepositRefundForBookingAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddEvidenceSubmissionAsync(DisputeEvidenceSubmission submission, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void Update(Dispute dispute) => throw new NotImplementedException();
        public Task<(List<DisputeListItem> Items, int TotalCount)> GetUserDisputesAsync(long userId, DisputeListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<(List<DisputeListItem> Items, int TotalCount)> GetStaffQueueAsync(DisputeListRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<InspectionReport>> GetInspectionReportsAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<CheckInOutImage>> GetCheckInOutImagesAsync(long bookingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<DisputeEvidenceSubmissionItem>> GetEvidenceSubmissionsAsync(long disputeId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateReport(Report report) => throw new NotImplementedException();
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
        public DisputeService Service { get; }
        public Fixture() => Service = new DisputeService(Repository, Notifications, new FakeDisputeBookingWalletService());
    }

    private static Booking DefaultBooking() => new() { Id = 77, BookingCode = "BK77", CustomerId = 10, OwnerId = 20, Status = "Completed" };

    [Theory]
    [InlineData("Damage")]
    [InlineData("Payment")]
    [InlineData("LateReturn")]
    [InlineData("Accident")]
    [InlineData("Other")]
    public async Task OrdinaryDisputes_EnforceReturnWindowForBothParties(string type)
    {
        foreach (var (id, role) in new[] { (10, "Customer"), (20, "Owner") })
        {
            var fx = new Fixture();
            var booking = fx.Repository.Booking!;
            var request = Request(type);
            if (type == "Payment") request.PaymentScope = "BookingDeposit";
            booking.ReturnedAt = DateTime.UtcNow.AddHours(-50);
            await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, id, role));
            booking.CompletedAt = DateTime.UtcNow.AddHours(-49);
            await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, id, role));
            fx.Repository.Disputes.Should().BeEmpty();
            fx.Repository.Reports.Should().BeEmpty();
            booking.CompletedAt = DateTime.UtcNow.AddHours(-47);
            (await fx.Service.CreateAsync(request, id, role)).Status.Should().Be("Open");
        }
    }

    [Fact]
    public async Task MissingBookingDates_UseCheckoutAndRejectUnknownOrExpiredReturns()
    {
        var fx = new Fixture();
        fx.Repository.CheckOutReport!.CreatedAt = DateTime.UtcNow.AddDays(-3);
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request(), 10, "Customer"));
        fx.Repository.CheckOutReport = null;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request(), 10, "Customer"));
        fx.Repository.Booking!.ReturnedAt = DateTime.UtcNow.AddHours(-1);
        (await fx.Service.CreateAsync(Request(), 10, "Customer")).Status.Should().Be("Open");
    }

    [Fact]
    public async Task PendingCheckout_CanDisputeBeforeAcceptingEvenWhenReportIsOld()
    {
        var fx = new Fixture();
        fx.Repository.Booking!.Status = "Returning";
        fx.Repository.CheckOutReport!.CreatedAt = DateTime.UtcNow.AddDays(-4);
        (await fx.Service.CreateAsync(Request("Damage"), 10, "Customer")).Status.Should().Be("Open");
    }

    [Fact]
    public async Task PendingCheckout_WithoutReportCannotOpenCheckoutDispute()
    {
        var fx = new Fixture();
        fx.Repository.Booking!.Status = "Returning";
        fx.Repository.CheckOutReport = null;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request("Damage"), 10, "Customer"));
    }

    private static CreateDisputeRequest Request(string reportType = "Other") => new()
    {
        BookingId = 77,
        ReportType = reportType,
        Description = " The booking has an issue ",
        EvidenceUrls = "https://img.test/evidence.png"
    };

    [Fact]
    public async Task UTCID01_CreateDispute_WithOtherReportByCustomer_CreatesOpenDisputeAuditAndNotifications()
    {
        var fx = new Fixture();
        var result = await fx.Service.CreateAsync(Request(), 10, "Customer");
        result.Status.Should().Be("Open");
        result.Description.Should().Be("The booking has an issue");
        fx.Repository.Reports.Should().ContainSingle();
        fx.Repository.Disputes.Should().ContainSingle();
        fx.Repository.AuditLogs.Should().ContainSingle().Which.Action.Should().Be("DisputeCreated");
        fx.Notifications.Created.Select(x => x.UserId).Should().BeEquivalentTo([501, 601, 20]);
    }

    [Fact]
    public async Task UTCID02_CreateDispute_WithPaymentBookingDepositAndPlatformPayment_CreatesPaymentDispute()
    {
        var fx = new Fixture();
        var request = Request("Payment");
        request.PaymentScope = "BookingDeposit";
        var result = await fx.Service.CreateAsync(request, 10, "Customer");
        result.PaymentScope.Should().Be("BookingDeposit");
    }

    [Fact]
    public async Task UTCID03_CreateDispute_WithPaymentPlatformCommissionAndPlatformPayment_CreatesPaymentDispute()
    {
        var fx = new Fixture();
        var request = Request("Payment");
        request.PaymentScope = "PlatformCommission";
        var result = await fx.Service.CreateAsync(request, 20, "Owner");
        result.PaymentScope.Should().Be("PlatformCommission");
        result.OpenedBy.Should().Be(20);
    }

    [Fact]
    public async Task UTCID04_CreateDispute_WithDamageReportInsideFortyEightHours_CreatesDispute()
    {
        var fx = new Fixture();
        fx.Repository.CheckOutReport!.CreatedAt = DateTime.UtcNow.AddHours(-48).AddSeconds(1);
        var result = await fx.Service.CreateAsync(Request("Damage"), 10, "Customer");
        result.ReportType.Should().Be("Damage");
    }

    [Fact]
    public async Task UTCID05_CreateDispute_WhenBookingNotFound_ThrowsNotFound()
    {
        var fx = new Fixture();
        fx.Repository.Booking = null;
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.CreateAsync(Request(), 10, "Customer"));
    }

    [Fact]
    public async Task UTCID06_CreateDispute_WhenUserIsNotParticipant_ThrowsForbidden()
    {
        var fx = new Fixture();
        var ex = await Assert.ThrowsAsync<AppException>(() => fx.Service.CreateAsync(Request(), 99, "Customer"));
        ex.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
    }

    [Fact]
    public async Task UTCID07_CreateDispute_WhenOpenDisputeExists_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.HasOpenDispute = true;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request(), 10, "Customer"));
    }

    [Fact]
    public async Task UTCID08_CreateDispute_WhenReportTypeInvalid_ThrowsValidation()
    {
        var fx = new Fixture();
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request("Invalid"), 10, "Customer"));
    }

    [Fact]
    public async Task UTCID09_CreateDispute_WhenBookingNotCompleted_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.Booking!.Status = "Approved";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request(), 10, "Customer"));
    }

    [Fact]
    public async Task UTCID10_CreateDispute_WithPaymentInvalidScope_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request("Payment");
        request.PaymentScope = "Deposit";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, 10, "Customer"));
    }

    [Fact]
    public async Task UTCID11_CreateDispute_WithPaymentWithoutPlatformPayment_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.HasPlatformPayment = false;
        var request = Request("Payment");
        request.PaymentScope = "BookingDeposit";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, 10, "Customer"));
    }

    [Fact]
    public async Task UTCID12_CreateDispute_WithDamageWithoutCheckOutReport_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.CheckOutReport = null;
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request("Damage"), 10, "Customer"));
    }

    [Fact]
    public async Task UTCID13_CreateDispute_WithDamageAfterFortyEightHours_ThrowsValidation()
    {
        var fx = new Fixture();
        fx.Repository.CheckOutReport!.CreatedAt = DateTime.UtcNow.AddHours(-48).AddSeconds(-5);
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(Request("Damage"), 10, "Customer"));
    }

    [Fact]
    public async Task UTCID14_CreateDispute_WithBlankDescription_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request();
        request.Description = "   ";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, 10, "Customer"));
    }

    [Fact]
    public async Task UTCID15_CreateDispute_WithMoreThanSixEvidenceUrls_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request();
        request.EvidenceUrls = string.Join(",", Enumerable.Range(1, 7).Select(i => $"https://img.test/{i}.png"));
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, 10, "Customer"));
    }

    [Fact]
    public async Task UTCID16_CreateDispute_WithNonHttpsEvidenceUrl_ThrowsValidation()
    {
        var fx = new Fixture();
        var request = Request();
        request.EvidenceUrls = "http://img.test/evidence.png";
        await Assert.ThrowsAsync<ValidationException>(() => fx.Service.CreateAsync(request, 10, "Customer"));
    }

    [Fact]
    public async Task UTCID17_CreateDispute_WithSixHttpsEvidenceUrls_Succeeds()
    {
        var fx = new Fixture();
        var request = Request();
        request.EvidenceUrls = string.Join(",", Enumerable.Range(1, 6).Select(i => $"https://img.test/{i}.png"));
        var result = await fx.Service.CreateAsync(request, 10, "Customer");
        result.EvidenceUrls.Should().Be(string.Join("\n", Enumerable.Range(1, 6).Select(i => $"https://img.test/{i}.png")));
    }

    [Fact]
    public async Task UTCID18_CreateDispute_WhenDetailLookupReturnsNull_ThrowsNotFoundAfterCreateFlow()
    {
        var fx = new Fixture();
        fx.Repository.ReturnDetail = false;
        await Assert.ThrowsAsync<NotFoundException>(() => fx.Service.CreateAsync(Request(), 10, "Customer"));
        fx.Repository.Disputes.Should().ContainSingle();
        fx.Notifications.Created.Should().HaveCount(3);
    }
}
