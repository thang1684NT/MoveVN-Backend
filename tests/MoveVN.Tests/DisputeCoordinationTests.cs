using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public class DisputeCoordinationTests
{
    [Theory]
    [InlineData("CustomerPaysOwner", 10, 10)]
    [InlineData("CustomerPaysOwner", 10, 20)]
    [InlineData("CustomerPaysOwner", 20, 10)]
    [InlineData("CustomerPaysOwner", 20, 20)]
    [InlineData("OwnerRefundsCustomer", 10, 10)]
    [InlineData("OwnerRefundsCustomer", 10, 20)]
    [InlineData("OwnerRefundsCustomer", 20, 10)]
    [InlineData("OwnerRefundsCustomer", 20, 20)]
    public async Task SettlementRequiresTwoDistinctPartiesInEitherOrder(string direction, long firstAccept, long firstConfirm)
    {
        using var fixture = new Fixture();
        var proposal = fixture.Decision();
        proposal.CompensationDirection = direction;
        proposal.CompensationAmount = 150000m;
        await fixture.Service.ResolveAsync(44, 501, "Staff", proposal);
        static string Role(long id) => id == 10 ? "Customer" : "Owner";
        static long Other(long id) => id == 10 ? 20 : 10;
        Task Accept(long id) => fixture.Service.AcceptResolutionAsync(44, id, Role(id), new() { UpdatedAt = fixture.Case.UpdatedAt });
        Task Confirm(long id) => fixture.Service.ConfirmExternalSettlementAsync(44, id, Role(id), new() { UpdatedAt = fixture.Case.UpdatedAt });

        await Accept(firstAccept);
        await Accept(firstAccept);
        await Assert.ThrowsAsync<ValidationException>(() => Confirm(firstConfirm));
        fixture.Case.Status.Should().Be("DecisionIssued");
        await Accept(Other(firstAccept));
        fixture.Case.Status.Should().Be("AwaitingExternalSettlement");
        fixture.Case.ExternalSettlementAmount.Should().Be(150000m);
        await Confirm(firstConfirm);
        var notifications = fixture.Recorder.Requests.Count;
        await Confirm(firstConfirm);
        fixture.Recorder.Requests.Should().HaveCount(notifications);
        fixture.Case.Status.Should().Be("AwaitingExternalSettlement");
        await Confirm(Other(firstConfirm));
        fixture.Case.Status.Should().Be("Resolved");
        fixture.Case.CustomerExternalConfirmed.Should().BeTrue();
        fixture.Case.OwnerExternalConfirmed.Should().BeTrue();
        (await fixture.Db.Reports.SingleAsync()).Status.Should().Be("Closed");
        fixture.Db.AuditLogs.Count(log => log.Action == "DisputeResultAccepted").Should().Be(2);
        fixture.Wallet.TransferCalls.Should().Be(0);
        fixture.Db.WalletTransactions.Should().BeEmpty();
    }

    [Theory]
    [InlineData(10, "Customer", 20, "Owner")]
    [InlineData(20, "Owner", 10, "Customer")]
    public async Task RevisedAdminProposalRequiresFreshAcceptanceFromBothParties(
        long accepted, string acceptedRole, long objected, string objectedRole)
    {
        using var fixture = new Fixture();
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        await fixture.Service.AdminOverrideAsync(44, 601, "Admin", fixture.Decision());
        await fixture.Service.AcceptResolutionAsync(44, accepted, acceptedRole, new() { UpdatedAt = fixture.Case.UpdatedAt });
        var review = fixture.Decision();
        review.RequestAdminReview = true;
        review.Resolution = "Vui lòng đối chiếu lại ảnh trả xe.";
        await fixture.Service.EscalateAsync(44, objected, objectedRole, review);
        var revision = fixture.Decision();
        revision.Resolution = "Sau khi xem lại ảnh, hai bên không phải bồi thường.";
        await fixture.Service.AdminOverrideAsync(44, 601, "Admin", revision);
        fixture.Case.CustomerAccepted.Should().BeFalse();
        fixture.Case.OwnerAccepted.Should().BeFalse();
        fixture.Case.CustomerAcceptedAt.Should().BeNull();
        fixture.Case.OwnerAcceptedAt.Should().BeNull();
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.AcceptResolutionAsync(
            44, accepted, acceptedRole, new() { UpdatedAt = review.UpdatedAt }));
        await fixture.Service.AcceptResolutionAsync(44, objected, objectedRole, new() { UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Case.Status.Should().Be("DecisionIssued");
        await fixture.Service.AcceptResolutionAsync(44, accepted, acceptedRole, new() { UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Case.Status.Should().Be("Resolved");
        fixture.Db.WalletTransactions.Should().BeEmpty();
    }

    public class NotificationRecorder : DispatchProxy
    {
        public List<CreateNotificationRequest> Requests { get; } = [];
        public long? FailForUserId { get; set; }
        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method?.Name != "CreateAsync") throw new NotSupportedException();
            var request = (CreateNotificationRequest)args![0]!;
            Requests.Add(request);
            if (request.UserId == FailForUserId) throw new InvalidOperationException("Notification delivery is unavailable.");
            return Task.FromResult(new NotificationResponse());
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _database = Guid.NewGuid().ToString();
        public AppDbContext Db { get; }
        public DisputeService Service { get; }
        public INotificationService Notifications { get; } = DispatchProxy.Create<INotificationService, NotificationRecorder>();
        public NotificationRecorder Recorder => (NotificationRecorder)Notifications;
        public FakeDisputeBookingWalletService Wallet { get; } = new();
        public Dispute Case { get; } = new() { Id = 44, BookingId = 77, ReportId = 9, OpenedBy = 10, AssignedStaffId = 501,
            Status = "Investigating", UpdatedAt = DateTime.UtcNow.AddMinutes(-10), CreatedAt = DateTime.UtcNow.AddHours(-1) };

        public Fixture()
        {
            Db = Open();
            Db.Users.AddRange(new User { Id = 10, FullName = "Nguyễn Minh Anh", Email = "customer@example.invalid", Status = "Active" },
                new User { Id = 20, FullName = "Lê Hoàng Nam", Email = "owner@example.invalid", Status = "Active" },
                new User { Id = 501, FullName = "Trần Minh Phương", Email = "staff-one@example.invalid", Status = "Active" },
                new User { Id = 502, FullName = "Phạm Thanh Hà", Email = "staff-two@example.invalid", Status = "Active" },
                new User { Id = 601, FullName = "Nguyễn Hải An", Email = "admin@example.invalid", Status = "Active" });
            Db.Roles.AddRange(new Role { Id = 1001, Name = "Staff" }, new Role { Id = 1002, Name = "Admin" });
            Db.UserRoles.AddRange(new UserRole { UserId = 501, RoleId = 1001 }, new UserRole { UserId = 502, RoleId = 1001 }, new UserRole { UserId = 601, RoleId = 1002 });
            Db.Bookings.Add(new Booking { Id = 77, BookingCode = "BK-0077", CustomerId = 10, OwnerId = 20, Status = "Completed" });
            Db.Reports.Add(new Report { Id = 9, BookingId = 77, ReporterId = 10, ReportType = "Other", Description = "Hai bên cần đối chiếu bằng chứng.", Status = "Open" });
            Db.Disputes.Add(Case);
            Db.SaveChanges();
            Service = new(new DisputeRepository(Db), Notifications, Wallet);
        }

        public AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(_database)
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public ResolveDisputeRequest Decision() => new() { Resolution = "Đã đối chiếu hồ sơ và xác định kết quả xử lý.", UpdatedAt = Case.UpdatedAt };
        public Task<DisputeDetailResponse> RequestBoth() => Service.RequestMoreEvidenceAsync(44, 501, "Staff", new() { RequestedFrom = "Both", Message = "Gửi ảnh bàn giao gốc của mỗi bên.", UpdatedAt = Case.UpdatedAt });
        public Task<DisputeDetailResponse> Respond(long actor, string role) => Service.AddEvidenceAsync(44, actor, role, new() { Message = "Đã gửi giải trình cho đợt yêu cầu hiện tại.", UpdatedAt = Case.UpdatedAt });
        public void Dispose() => Db.Dispose();
    }

    [Theory]
    [InlineData("Open", null)]
    [InlineData("Open", 501L)]
    [InlineData("Investigating", null)]
    public async Task StaffMustReceiveBeforeDecisionOrEvidenceRequest(string status, long? assigned)
    {
        using var fixture = new Fixture();
        fixture.Case.Status = status; fixture.Case.AssignedStaffId = assigned;
        await fixture.Db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision()));
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.RequestMoreEvidenceAsync(44, 501, "Staff", new() { RequestedFrom = "Both", Message = "Gửi ảnh gốc" }));
        fixture.Db.AuditLogs.Should().BeEmpty();
        await fixture.Service.MarkInvestigatingAsync(44, 501, "Staff");
        await fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision());
        fixture.Case.Status.Should().Be("DecisionIssued");
    }

    [Fact]
    public async Task Allocation_IsPersistedAndReturnedForBothParties_WithCalculatedTransfer()
    {
        using var fixture = new Fixture();
        var decision = fixture.Decision();
        decision.CompensationDirection = "CustomerPaysOwner";
        decision.CompensationTotalAmount = 1_000_001;
        decision.CustomerResponsibilityPercent = 70;
        decision.OwnerResponsibilityPercent = 30;
        decision.CompensationAmount = 1;
        var result = await fixture.Service.ResolveAsync(44, 501, "Staff", decision);
        result.CompensationAmount.Should().Be(700_001);
        result.ExternalSettlementAmount.Should().Be(700_001);
        using var read = fixture.Open();
        var stored = await new DisputeRepository(read).GetDetailByIdAsync(44);
        stored!.CompensationTotalAmount.Should().Be(1_000_001);
        stored.CustomerResponsibilityPercent.Should().Be(70);
        stored.OwnerResponsibilityPercent.Should().Be(30);
        stored.FinalCompensationAmount.Should().Be(700_001);
        stored.AuditLogs.Last().NewValue.Should().Contain("CustomerResponsibilityPercent");
        fixture.Wallet.TransferCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("Open", false)]
    [InlineData("Investigating", false)]
    [InlineData("Investigating", true)]
    [InlineData("Escalated", true)]
    [InlineData("NeedMoreEvidence", true)]
    [InlineData("DecisionIssued", false)]
    [InlineData("AwaitingExternalSettlement", false)]
    public async Task AdminMustExplicitlyReceiveBeforeDecisionEvidenceOrClosure(string status, bool adminManaged)
    {
        using var fixture = new Fixture();
        fixture.Case.Status = status; fixture.Case.AdminManaged = adminManaged;
        await fixture.Db.SaveChangesAsync();
        var updatedAt = fixture.Case.UpdatedAt;

        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.AdminOverrideAsync(44, 601, "Admin", fixture.Decision()));
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.RequestMoreEvidenceAsync(44, 601, "Admin", new() { RequestedFrom = "Both", Message = "Cần đối chiếu ảnh gốc." }));
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.AdminCloseAsync(44, 601, new() { Reason = "Đóng hồ sơ" }));
        fixture.Case.UpdatedAt.Should().Be(updatedAt);
        fixture.Db.AuditLogs.Should().BeEmpty();
        fixture.Recorder.Requests.Should().BeEmpty();

        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        fixture.Case.Status.Should().Be(status is "Open" or "Escalated" ? "Investigating" : status);
        fixture.Case.AssignedStaffId.Should().Be(501);
        var receivedAt = fixture.Case.UpdatedAt;
        var notifications = fixture.Recorder.Requests.Count;
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        fixture.Case.UpdatedAt.Should().Be(receivedAt);
        fixture.Recorder.Requests.Should().HaveCount(notifications);
        fixture.Db.AuditLogs.Should().ContainSingle(log => log.ActorId == 601 && log.Action == "DisputeInvestigating");

        using var read = fixture.Open();
        (await new DisputeRepository(read).HasAdminReceivedAsync(44, 601)).Should().BeTrue();
        (await new DisputeRepository(read).HasAdminReceivedAsync(44, 602)).Should().BeFalse();
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.ResolveAsync(44, 602, "Admin", fixture.Decision()));
        await fixture.Service.ResolveAsync(44, 601, "Admin", fixture.Decision());
        fixture.Case.Status.Should().Be("DecisionIssued");
    }

    [Fact]
    public async Task AdminReception_PreservesCurrentEvidenceRequestAndRemainsValidAfterResponses()
    {
        using var fixture = new Fixture();
        await fixture.RequestBoth();
        var requestedAt = fixture.Case.EvidenceRequestedAt;
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        fixture.Case.Status.Should().Be("NeedMoreEvidence");
        fixture.Case.EvidenceRequestedAt.Should().Be(requestedAt);
        fixture.Case.EvidenceRequestedFrom.Should().Be("Both");
        await fixture.Respond(10, "Customer"); await fixture.Respond(20, "Owner");
        fixture.Case.Status.Should().Be("Escalated");
        await fixture.Service.ResolveAsync(44, 601, "Admin", fixture.Decision());
        fixture.Case.Status.Should().Be("DecisionIssued");
    }

    [Fact]
    public async Task InspectionPhotos_ReturnRecordedAngleForComparison()
    {
        using var fixture = new Fixture();
        fixture.Db.InspectionReports.Add(new InspectionReport { Id = 11, BookingId = 77, Type = "CheckIn", Version = 1 });
        fixture.Db.CheckInOutImages.Add(new CheckInOutImage { Id = 12, BookingId = 77, InspectionId = 11, ImageType = "CheckIn", PhotoCategory = "Front", ImageUrl = "https://example.invalid/front.png" });
        await fixture.Db.SaveChangesAsync();
        var result = await new DisputeRepository(fixture.Db).GetDetailByIdAsync(44);
        result!.InspectionReports.Single().Images.Single().PhotoCategory.Should().Be("Front");
    }

    [Theory]
    [InlineData("receive")]
    [InlineData("evidence")]
    [InlineData("decision")]
    [InlineData("escalate")]
    public async Task AssignedCase_RejectsOtherStaffBeforeAnyChangesOrNotifications(string action)
    {
        using var fixture = new Fixture();
        var previousUpdatedAt = fixture.Case.UpdatedAt;
        Func<Task> call = action switch {
            "receive" => () => fixture.Service.MarkInvestigatingAsync(44, 502, "Staff"),
            "evidence" => () => fixture.Service.RequestMoreEvidenceAsync(44, 502, "Staff", new() { RequestedFrom = "Customer", Message = "Yêu cầu khác", UpdatedAt = previousUpdatedAt }),
            "decision" => () => fixture.Service.ResolveAsync(44, 502, "Staff", fixture.Decision()),
            _ => () => fixture.Service.EscalateAsync(44, 502, "Staff", fixture.Decision()),
        };

        var exception = await Assert.ThrowsAsync<AppException>(call);

        exception.ErrorCode.Should().Be(ErrorCode.FORBIDDEN);
        fixture.Case.AssignedStaffId.Should().Be(501);
        fixture.Case.Status.Should().Be("Investigating");
        fixture.Case.UpdatedAt.Should().Be(previousUpdatedAt);
        fixture.Db.AuditLogs.Should().BeEmpty();
        fixture.Recorder.Requests.Should().BeEmpty();
        fixture.Wallet.TransferCalls.Should().Be(0);
    }

    [Fact]
    public async Task Receive_ClaimsUnassignedCase_AndRepeatedReceiveDoesNotNotifyAgain()
    {
        using var fixture = new Fixture();
        fixture.Case.Status = "Open"; fixture.Case.AssignedStaffId = null;
        await fixture.Db.SaveChangesAsync();

        await fixture.Service.MarkInvestigatingAsync(44, 501, "Staff");
        var claimedAt = fixture.Case.UpdatedAt;
        await fixture.Service.MarkInvestigatingAsync(44, 501, "Staff");

        fixture.Case.AssignedStaffId.Should().Be(501);
        fixture.Case.UpdatedAt.Should().Be(claimedAt);
        fixture.Db.AuditLogs.Should().ContainSingle();
        fixture.Recorder.Requests.Select(request => request.UserId).Should().BeEquivalentTo([10, 20]);
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.MarkInvestigatingAsync(44, 502, "Staff"));
    }

    [Fact]
    public async Task ConcurrentClaims_OnlyFirstStaffKeepsTheAssignment()
    {
        using var fixture = new Fixture();
        fixture.Case.Status = "Open"; fixture.Case.AssignedStaffId = null;
        await fixture.Db.SaveChangesAsync();
        using var second = fixture.Open();
        await second.Disputes.SingleAsync();
        var secondService = new DisputeService(new DisputeRepository(second), fixture.Notifications, fixture.Wallet);

        await fixture.Service.MarkInvestigatingAsync(44, 501, "Staff");
        await Assert.ThrowsAsync<ValidationException>(() => secondService.MarkInvestigatingAsync(44, 502, "Staff"));

        using var read = fixture.Open();
        (await read.Disputes.SingleAsync()).AssignedStaffId.Should().Be(501);
        (await read.AuditLogs.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task EvidenceToDecisionToAcceptance_RequiresCurrentResponsesAndNotifiesOnlyAssignedHandler()
    {
        using var fixture = new Fixture();
        await fixture.RequestBoth();
        fixture.Db.DisputeEvidenceSubmissions.Add(new DisputeEvidenceSubmission { DisputeId = 44, SubmittedBy = 10, SubmittedRole = "Customer", Message = "Ảnh đợt cũ", CreatedAt = fixture.Case.EvidenceRequestedAt!.Value.AddMinutes(-1) });
        await fixture.Db.SaveChangesAsync();
        fixture.Recorder.Requests.Clear();

        await fixture.Respond(20, "Owner");

        fixture.Case.Status.Should().Be("NeedMoreEvidence");
        fixture.Recorder.Requests.Select(request => request.UserId).Should().BeEquivalentTo([501, 10]);
        fixture.Recorder.Requests.Single(request => request.UserId == 501).DataJson.Should().Contain("/staff/disputes?disputeId=44");
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision()));
        fixture.Case.Resolution.Should().BeNull();

        await fixture.Respond(10, "Customer");
        fixture.Case.Status.Should().Be("Investigating");
        await fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision());
        fixture.Case.Status.Should().Be("DecisionIssued");
        await fixture.Service.AcceptResolutionAsync(44, 10, "Customer", new() { UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Case.Status.Should().Be("DecisionIssued");
        await fixture.Service.AcceptResolutionAsync(44, 20, "Owner", new() { UpdatedAt = fixture.Case.UpdatedAt });

        fixture.Case.Status.Should().Be("Resolved");
        (await fixture.Db.Reports.SingleAsync()).Status.Should().Be("Closed");
        fixture.Recorder.Requests.Should().NotContain(request => request.UserId == 502 || request.UserId == 601);
        fixture.Wallet.TransferCalls.Should().Be(0);
    }

    [Fact]
    public async Task NewEvidenceRequest_DoesNotReuseResponsesFromAnEarlierRound()
    {
        using var fixture = new Fixture();
        await fixture.RequestBoth();
        await fixture.Respond(10, "Customer"); await fixture.Respond(20, "Owner");
        await fixture.RequestBoth();
        await fixture.Respond(20, "Owner");

        fixture.Case.Status.Should().Be("NeedMoreEvidence");
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision()));
        fixture.Case.Status.Should().Be("NeedMoreEvidence");
    }

    [Fact]
    public async Task AdminTakeover_PreservesOriginalStaffAndRoutesNewEvidenceToAdmin()
    {
        using var fixture = new Fixture();
        await fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision());
        var handoff = fixture.Decision(); handoff.AgreementFailed = true;
        await fixture.Service.EscalateAsync(44, 501, "Staff", handoff);
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        fixture.Case.AdminManaged.Should().BeTrue();
        fixture.Case.AssignedStaffId.Should().Be(501);
        fixture.Case.Status.Should().Be("Investigating");
        fixture.Recorder.Requests.Should().Contain(request => request.UserId == 501 && request.Title == "Admin đã tiếp nhận tranh chấp");
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision()));
        await fixture.Service.RequestMoreEvidenceAsync(44, 601, "Admin", new() { RequestedFrom = "Customer", Message = "Admin cần ảnh gốc.", UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Recorder.Requests.Clear();

        await fixture.Respond(10, "Customer");

        fixture.Case.Status.Should().Be("Escalated");
        fixture.Recorder.Requests.Select(request => request.UserId).Should().BeEquivalentTo([601, 20]);
        fixture.Recorder.Requests.Single(request => request.UserId == 601).DataJson.Should().Contain("/admin/disputes?disputeId=44");
    }

    [Fact]
    public async Task AdminProposal_StillRequiresBothPartiesAndNotifiesOriginalStaff()
    {
        using var fixture = new Fixture();
        await fixture.RequestBoth();
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        fixture.Recorder.Requests.Clear();

        var result = await fixture.Service.AdminOverrideAsync(44, 601, "Admin", fixture.Decision());

        result.Status.Should().Be("DecisionIssued");
        fixture.Case.AssignedStaffId.Should().Be(501);
        fixture.Recorder.Requests.Select(request => request.UserId).Should().BeEquivalentTo([10, 20, 601, 501]);
    }

    [Fact]
    public async Task AdminRequestingEvidence_AfterReceptionKeepsOriginalStaffReadOnly()
    {
        using var fixture = new Fixture();

        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        fixture.Recorder.Requests.Should().Contain(request => request.UserId == 501 && request.Title == "Admin đã tiếp nhận tranh chấp");
        fixture.Recorder.Requests.Clear();

        await fixture.Service.RequestMoreEvidenceAsync(44, 601, "Admin", new() { RequestedFrom = "Customer", Message = "Admin cần đối chiếu ảnh gốc.", UpdatedAt = fixture.Case.UpdatedAt });

        fixture.Case.AdminManaged.Should().BeTrue();
        fixture.Case.AssignedStaffId.Should().Be(501);
        fixture.Recorder.Requests.Select(request => request.UserId).Should().BeEquivalentTo([10]);
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.RequestMoreEvidenceAsync(44, 501, "Staff", new() { RequestedFrom = "Owner", Message = "Nhân viên cũ không tiếp tục thao tác.", UpdatedAt = fixture.Case.UpdatedAt }));
    }

    [Fact]
    public async Task NotificationFailure_DoesNotTurnARecordedDecisionIntoAFailedSubmission()
    {
        using var fixture = new Fixture();
        fixture.Recorder.FailForUserId = 10;

        var result = await fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision());

        result.Status.Should().Be("DecisionIssued");
        fixture.Db.AuditLogs.Should().ContainSingle(log => log.Action == "DisputeDecisionIssued");
        fixture.Recorder.Requests.Should().Contain(request => request.UserId == 20);
    }

    [Fact]
    public async Task EscalationByParticipant_NotifiesTheOriginalStaffAsWellAsAdmin()
    {
        using var fixture = new Fixture();
        await fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision());
        fixture.Recorder.Requests.Clear();

        await fixture.Service.EscalateAsync(44, 10, "Customer", fixture.Decision());

        fixture.Recorder.Requests.Select(request => request.UserId).Should().BeEquivalentTo([601, 10, 20, 501]);
        var staffNotification = fixture.Recorder.Requests.Single(request => request.UserId == 501);
        using var data = JsonDocument.Parse(staffNotification.DataJson!);
        data.RootElement.GetProperty("targetPath").GetString().Should().Be("/staff/disputes?disputeId=44");
    }

    [Theory]
    [InlineData("Open", "Staff", 501)]
    [InlineData("Investigating", "Staff", 501)]
    [InlineData("NeedMoreEvidence", "Staff", 501)]
    [InlineData("Investigating", "Customer", 10)]
    [InlineData("Investigating", "Owner", 20)]
    public async Task Handoff_RequiresARecordedProposalEvenWhenAReasonAndConfirmationAreProvided(string status, string role, long actor)
    {
        using var fixture = new Fixture();
        fixture.Case.Status = status;
        await fixture.Db.SaveChangesAsync();
        var request = fixture.Decision(); request.AgreementFailed = true;
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, actor, role, request));
        fixture.Case.Status.Should().Be(status);
        fixture.Case.AdminManaged.Should().BeFalse();
        fixture.Db.AuditLogs.Should().BeEmpty();
        fixture.Recorder.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Handoff_RequiresFailedAgreementConfirmationAndKeepsTheStaffProposal()
    {
        using var fixture = new Fixture();
        await fixture.Service.ResolveAsync(44, 501, "Staff", fixture.Decision());
        var proposal = fixture.Case.Resolution;
        var request = fixture.Decision(); request.Resolution = "Đã trao đổi nhưng chưa thống nhất trách nhiệm.";
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, 501, "Staff", request));
        fixture.Case.Status.Should().Be("DecisionIssued");
        request.AgreementFailed = true;
        await fixture.Service.EscalateAsync(44, 501, "Staff", request);
        fixture.Case.Status.Should().Be("Escalated");
        fixture.Case.Resolution.Should().Be(proposal);
        fixture.Db.AuditLogs.Should().ContainSingle(log => log.Action == "DisputeEscalated");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Handoff_RejectsIncompleteLegacyDecision(bool missingTimestamp)
    {
        using var fixture = new Fixture();
        fixture.Case.Status = "DecisionIssued";
        fixture.Case.Resolution = missingTimestamp ? "Đã ghi nhận." : " ";
        fixture.Case.DecisionIssuedAt = missingTimestamp ? null : DateTime.UtcNow;
        await fixture.Db.SaveChangesAsync();
        var request = fixture.Decision(); request.AgreementFailed = true;
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, 501, "Staff", request));
        fixture.Db.AuditLogs.Should().BeEmpty();
        fixture.Case.AdminManaged.Should().BeFalse();
    }

    [Fact]
    public async Task AuthorityContactOption_IsPersistedReturnedToParticipantsAndRetainedAfterHandoff()
    {
        using var fixture = new Fixture();
        var request = fixture.Decision(); request.ContactAuthoritiesIfUnresolved = true;
        var response = await fixture.Service.ResolveAsync(44, 501, "Staff", request);
        response.ContactAuthoritiesIfUnresolved.Should().BeTrue();
        using var read = fixture.Open();
        (await new DisputeRepository(read).GetDetailByIdAsync(44))!.ContactAuthoritiesIfUnresolved.Should().BeTrue();
        var handoff = fixture.Decision(); handoff.AgreementFailed = true;
        await fixture.Service.EscalateAsync(44, 501, "Staff", handoff);
        (await fixture.Service.GetByIdAsync(44, 10, false)).ContactAuthoritiesIfUnresolved.Should().BeTrue();
        fixture.Wallet.TransferCalls.Should().Be(0);
    }

    [Theory]
    [InlineData("Damage", "Staff", 501)]
    [InlineData("Other", "Staff", 501)]
    [InlineData("Payment", "Staff", 501)]
    [InlineData("LateReturn", "Staff", 501)]
    [InlineData("Accident", "Staff", 501)]
    [InlineData("Damage", "Admin", 601)]
    [InlineData("Other", "Admin", 601)]
    [InlineData("Payment", "Admin", 601)]
    [InlineData("LateReturn", "Admin", 601)]
    [InlineData("Accident", "Admin", 601)]
    public async Task EveryProposal_RequiresPartyAgreementAndNeverTouchesMoney(string reportType, string role, long actor)
    {
        using var fixture = new Fixture();
        (await fixture.Db.Reports.SingleAsync()).ReportType = reportType;
        await fixture.Db.SaveChangesAsync();
        await fixture.Service.MarkInvestigatingAsync(44, actor, role);
        var request = fixture.Decision();
        request.CompensationDirection = "OwnerRefundsCustomer";
        request.CompensationAmount = 275000m;
        request.SettlementMethod = "DepositThenExternal"; // Old clients must not trigger wallet access.
        request.PaymentAdjustmentNote = reportType == "Payment" ? "Đề xuất chủ xe hoàn trực tiếp theo thỏa thuận." : null;
        fixture.Wallet.PayerWalletBalance = 1_000_000m;

        var proposed = await fixture.Service.ResolveAsync(44, actor, role, request);
        proposed.Status.Should().Be("DecisionIssued");
        proposed.SettlementMethod.Should().Be("ExternalOnly");
        proposed.PlatformSettledAmount.Should().Be(0m);
        proposed.ExternalSettlementAmount.Should().Be(275000m);
        await fixture.Service.AcceptResolutionAsync(44, 10, "Customer", new() { UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Case.Status.Should().Be("DecisionIssued");
        await fixture.Service.AcceptResolutionAsync(44, 20, "Owner", new() { UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Case.Status.Should().Be("AwaitingExternalSettlement");
        await fixture.Service.ConfirmExternalSettlementAsync(44, 20, "Owner", new() { UpdatedAt = fixture.Case.UpdatedAt });
        await fixture.Service.ConfirmExternalSettlementAsync(44, 10, "Customer", new() { UpdatedAt = fixture.Case.UpdatedAt });

        fixture.Case.Status.Should().Be("Resolved");
        fixture.Wallet.BalanceReadCalls.Should().Be(0);
        fixture.Wallet.TransferCalls.Should().Be(0);
        fixture.Wallet.SurchargeCollectionCalls.Should().Be(0);
        fixture.Wallet.EscrowReleaseCalls.Should().Be(0);
        fixture.Wallet.PayerWalletBalance.Should().Be(1_000_000m);
        fixture.Case.PlatformSettlementCompletedAt.Should().BeNull();
        fixture.Db.WalletTransactions.Should().BeEmpty();
    }

    [Fact]
    public async Task LegacyCheckoutAdjustment_IsRejectedBeforeSavingOrMovingMoney()
    {
        using var fixture = new Fixture();
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        var request = fixture.Decision();
        request.CheckoutAdjustment = new() { ExpectedVersion = 1, FinalLateReturnFee = 0, RefundExternalPaymentsToWallet = true };
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.ResolveAsync(44, 601, "Admin", request));
        fixture.Case.Status.Should().Be("Investigating");
        fixture.Case.CheckoutAdjustmentJson.Should().BeNull();
        fixture.Wallet.TransferCalls.Should().Be(0);
        fixture.Db.AuditLogs.Should().OnlyContain(log => log.Action == "DisputeInvestigating");
    }

    [Theory]
    [InlineData(10, "Customer")]
    [InlineData(20, "Owner")]
    public async Task ParticipantCanReturnAdminProposalForReview(long id, string role)
    {
        using var fixture = new Fixture();
        await fixture.Service.MarkInvestigatingAsync(44, 601, "Admin");
        await fixture.Service.AdminOverrideAsync(44, 601, "Admin", fixture.Decision());
        var previous = fixture.Case.Resolution;
        var request = fixture.Decision();
        request.RequestAdminReview = true;
        request.Resolution = " ";
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, id, role, request));
        request.Resolution = "Vui lòng xem lại biên bản.";
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, 501, "Staff", request));
        await Assert.ThrowsAsync<AppException>(() => fixture.Service.EscalateAsync(44, 999, role, request));
        await fixture.Service.EscalateAsync(44, id, role, request);
        fixture.Case.Status.Should().Be("Investigating");
        fixture.Case.Resolution.Should().Be(previous);
        fixture.Case.AdminManaged.Should().BeTrue();
        fixture.Db.AuditLogs.Should().ContainSingle(x => x.Action == "DisputeReviewRequested" && x.NewValue == request.Resolution);
        request.UpdatedAt = fixture.Case.UpdatedAt;
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, id, role, request));
        await fixture.Service.AdminOverrideAsync(44, 601, "Admin", fixture.Decision());
        await fixture.Service.AcceptResolutionAsync(44, id, role, new() { UpdatedAt = fixture.Case.UpdatedAt });
        request.UpdatedAt = fixture.Case.UpdatedAt;
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.EscalateAsync(44, id, role, request));
        await fixture.Service.AdminCloseAsync(44, 601, new() { Reason = "Hai bên chưa đạt thỏa thuận.", UpdatedAt = fixture.Case.UpdatedAt });
        fixture.Case.Status.Should().Be("Resolved");
        fixture.Case.AdminCloseReason.Should().Be("Hai bên chưa đạt thỏa thuận.");
        fixture.Wallet.TransferCalls.Should().Be(0);
    }
}
