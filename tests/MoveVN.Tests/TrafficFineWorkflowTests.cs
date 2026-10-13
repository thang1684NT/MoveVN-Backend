using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public class TrafficFineWorkflowTests
{
    private const string Evidence = "https://evidence.example.invalid/notice.png";
    private class Fixture : IDisposable
    {
        public string Name { get; } = Guid.NewGuid().ToString();
        public AppDbContext Db { get; }
        public TrafficFineService Fine { get; }
        public DisputeService Disputes { get; }
        public FakeDisputeBookingWalletService Wallet { get; } = new();
        public CheckoutReminderTests.NotificationProxy Notifications { get; }
        public Booking Booking { get; } = new() { Id = 88, CustomerId = 40, OwnerId = 8, VehicleId = 1, BookingCode = "BK-88",
            Status = "Completed", CreatedAt = DateTime.UtcNow.AddDays(-100), StartDate = DateTime.UtcNow.AddDays(-30), EndDate = DateTime.UtcNow.AddDays(-28),
            CompletedAt = DateTime.UtcNow.AddDays(-28), EscrowStatus = "Released", EscrowAmount = 100_000, DepositAmount = 100_000 };
        public Fixture()
        {
            Db = Open();
            var notifications = DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
            Notifications = (CheckoutReminderTests.NotificationProxy)notifications;
            var repo = new DisputeRepository(Db);
            Fine = new(new TrafficFineRepository(Db), repo, new BookingRepository(Db), notifications, NullLogger<TrafficFineService>.Instance);
            Disputes = new(repo, notifications, Wallet, trafficFines: Fine);
            Db.Users.AddRange(new User { Id = 40, FullName = "Khách thuê", Email = "customer@example.invalid" }, new User { Id = 8, FullName = "Chủ xe", Email = "owner@example.invalid" }, new User { Id = 9, FullName = "Nhân viên", Email = "staff@example.invalid" });
            Db.Vehicles.Add(new Vehicle { Id = 1, OwnerId = 8, LicensePlate = "43-A1 123.45" }); Db.Bookings.Add(Booking);
            Db.BookingStatusHistory.Add(new BookingStatusHistory { BookingId = 88, ToStatus = "InProgress", CreatedAt = Booking.StartDate.AddHours(1) });
            Db.InspectionReports.Add(new InspectionReport { BookingId = 88, Type = "CheckOut", ActualReturnAt = Booking.EndDate.AddHours(2), CreatedAt = Booking.EndDate.AddHours(2) });
            Db.Wallets.AddRange(new Wallet { UserId = 40, Balance = 123_000 }, new Wallet { UserId = 8, Balance = 456_000 });
            Db.SaveChanges();
        }
        public AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Name)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public CreateTrafficFineRequest Notice(string mode = "CustomerPaysAuthority") => new() { NoticeNumber = "BB-2026-001", IssuingAuthority = "Đơn vị thông báo A", LicensePlate = "43A1-12345",
            ViolationAt = Booking.StartDate.AddDays(1), DueAt = DateTime.UtcNow.AddHours(10), Amount = 500_000, PaymentMode = mode,
            OwnerPaidAt = mode == "ReimburseOwner" ? Booking.EndDate.AddDays(1) : null, OwnerPaymentEvidenceUrls = mode == "ReimburseOwner" ? Evidence : null };
        public Task<DisputeDetailResponse> Create(CreateTrafficFineRequest? notice = null) => Disputes.CreateAsync(new() { BookingId = 88, ReportType = "TrafficFine", Description = "Thông báo phạt giao thông trong thời gian thuê", EvidenceUrls = Evidence, TrafficFine = notice ?? Notice() }, 8, "Owner");
        public Task<TrafficFineCase> Case(long id) => Db.Set<TrafficFineCase>().Include(f => f.PaymentProofs).SingleAsync(f => f.DisputeId == id);
        public Task Verify(long id, int version) => Fine.VerifyAsync(id, 9, "Staff", new() { ExpectedVersion = version, Note = "Đã đối chiếu biển số, thời điểm bàn giao và thông báo." }, default);
        public async Task<TrafficFineCase> AwaitPayment(string mode = "CustomerPaysAuthority")
        {
            var detail = await Create(Notice(mode)); var f = await Case(detail.Id);
            await Verify(detail.Id, f.Version);
            await Fine.RespondAsync(detail.Id, 40, new() { ExpectedVersion = f.Version, AcceptResponsibility = true }, default);
            return f;
        }
        public Task Submit(TrafficFineCase f, long actor = 40, decimal amount = 500_000) => Fine.SubmitPaymentAsync(f.DisputeId, actor, new() { ExpectedVersion = f.Version,
            Amount = amount, PaidAt = DateTime.UtcNow.AddMinutes(-5), TransactionReference = "RECEIPT-001", EvidenceUrls = Evidence }, default);
        public void Dispose() => Db.Dispose();
    }

    [Theory]
    [InlineData("CustomerPaysAuthority")]
    [InlineData("ReimburseOwner")]
    public async Task FullWorkflow_OnlyReviewedPaymentClosesCase_LeavesAllPlatformMoneyUnchanged(string mode)
    {
        using var x = new Fixture(); var revision = x.Booking.Revision;
        var f = await x.AwaitPayment(mode);
        f.Status.Should().Be("AwaitingPayment"); (await x.Db.Disputes.SingleAsync()).Status.Should().Be("Investigating");
        f.Version.Should().Be(3); f.HasConfirmedRentalTimes.Should().BeTrue();
        await x.Submit(f); f.Status.Should().Be("PaymentProofSubmitted");
        (await x.Db.Disputes.SingleAsync()).Status.Should().NotBe("Resolved");
        var proof = f.PaymentProofs.Single();
        if (mode == "ReimburseOwner")
        {
            await FluentActions.Invoking(() => x.Fine.ReviewPaymentAsync(f.DisputeId, 9, "Staff", new() { ExpectedVersion = f.Version, ProofId = proof.Id, Accept = true, Note = "Đã đối chiếu biên lai" }, default)).Should().ThrowAsync<ValidationException>();
            await x.Fine.ConfirmOwnerReceiptAsync(f.DisputeId, 8, new() { ExpectedVersion = f.Version }, default);
        }
        await x.Fine.ReviewPaymentAsync(f.DisputeId, 9, "Staff", new() { ExpectedVersion = f.Version, ProofId = proof.Id, Accept = true, Note = "Đã đối chiếu số tiền và biên lai gốc." }, default);
        f.Status.Should().Be("Resolved"); proof.Status.Should().Be("Approved");
        (await x.Db.Disputes.SingleAsync()).Status.Should().Be("Resolved"); (await x.Db.Reports.SingleAsync()).Status.Should().Be("Closed");
        (await x.Db.Wallets.OrderBy(w => w.UserId).Select(w => w.Balance).ToListAsync()).Should().Equal(456_000m, 123_000m);
        (await x.Db.WalletTransactions.CountAsync()).Should().Be(0); x.Booking.EscrowStatus.Should().Be("Released"); x.Booking.Revision.Should().Be(revision);
        x.Wallet.TransfersByKey.Should().BeEmpty(); x.Wallet.SurchargeCollectionCalls.Should().Be(0);
        (await x.Db.AuditLogs.CountAsync()).Should().Be(mode == "ReimburseOwner" ? 6 : 5);
        x.Notifications.Requests.Should().Contain(n => n.Type == "TrafficFine" && n.DataJson!.Contains("/customer/disputes?disputeId="));
    }

    [Fact]
    public async Task RejectedProof_CanBeResubmitted_AndNeverErasesEarlierEvidence()
    {
        using var x = new Fixture(); var f = await x.AwaitPayment(); await x.Submit(f); var proof = f.PaymentProofs.Single();
        await x.Fine.ReviewPaymentAsync(f.DisputeId, 9, "Staff", new() { ExpectedVersion = f.Version, ProofId = proof.Id, Accept = false, Note = "Biên lai không thể hiện đúng cơ quan nhận tiền." }, default);
        f.Status.Should().Be("AwaitingPayment"); proof.Status.Should().Be("Rejected"); (await x.Db.Disputes.SingleAsync()).Status.Should().Be("Investigating");
        await x.Submit(f); f.PaymentProofs.Should().HaveCount(2); f.PaymentProofs.Count(p => p.Status == "Pending").Should().Be(1);
    }

    [Fact]
    public async Task RejectedResponsibility_MustReturnToVerification_InsteadOfMarkingPaid()
    {
        using var x = new Fixture(); var d = await x.Create(); var f = await x.Case(d.Id); await x.Verify(d.Id, f.Version);
        await x.Fine.RespondAsync(d.Id, 40, new() { ExpectedVersion = f.Version, AcceptResponsibility = false, Note = "Tôi đã trả xe trước thời điểm thông báo." }, default);
        f.Status.Should().Be("ResponsibilityDisputed"); await FluentActions.Invoking(() => x.Submit(f)).Should().ThrowAsync<ValidationException>();
        await x.Verify(d.Id, f.Version); f.Status.Should().Be("AwaitingCustomerResponse");
    }

    [Theory]
    [InlineData("resolve")]
    [InlineData("accept")]
    [InlineData("external")]
    [InlineData("admin")]
    public async Task OldClosingRoutes_CannotBypassPaymentEvidence_EvenForLegacyFines(string action)
    {
        using var x = new Fixture();
        x.Db.Reports.Add(new Report { Id = 77, BookingId = 88, ReportType = "TrafficFine", ReporterId = 8 });
        x.Db.Disputes.Add(new Dispute { Id = 77, BookingId = 88, ReportId = 77, OpenedBy = 8, Status = "DecisionIssued", IsTrafficFine = false });
        await x.Db.SaveChangesAsync();
        Func<Task> call = action switch {
            "resolve" => () => x.Disputes.ResolveAsync(77, 9, "Admin", new() { Resolution = "Đồng ý trách nhiệm" }),
            "accept" => () => x.Disputes.AcceptResolutionAsync(77, 40, "Customer", new()),
            "external" => () => x.Disputes.ConfirmExternalSettlementAsync(77, 40, "Customer", new()),
            _ => () => x.Disputes.AdminCloseAsync(77, 9, new() { Reason = "Đóng hồ sơ không có chứng từ" }),
        };
        await FluentActions.Invoking(call).Should().ThrowAsync<ValidationException>();
        (await x.Db.Disputes.SingleAsync()).Status.Should().Be("DecisionIssued");
    }

    [Fact]
    public async Task FineCreation_DoesNotBlockCheckoutOrOtherDisputes_AndAllowsDifferentNotices()
    {
        using var x = new Fixture(); await x.Create(); var second = x.Notice(); second.NoticeNumber = "BB-002"; await x.Create(second);
        var repo = new DisputeRepository(x.Db); (await repo.HasOpenDisputeForBookingAsync(88)).Should().BeFalse();
        x.Db.Disputes.Add(new Dispute { BookingId = 88, OpenedBy = 40, Status = "Open" }); await x.Db.SaveChangesAsync();
        (await repo.HasOpenDisputeForBookingAsync(88)).Should().BeTrue();
    }

    [Fact]
    public async Task DuplicateNoticeAndMissingReceipt_AreRejectedBeforeCreatingAnotherDispute()
    {
        using var x = new Fixture(); await x.Create();
        await FluentActions.Invoking(() => x.Create()).Should().ThrowAsync<ValidationException>();
        var n = x.Notice("ReimburseOwner"); n.NoticeNumber = "BB-002"; n.OwnerPaymentEvidenceUrls = null;
        await FluentActions.Invoking(() => x.Create(n)).Should().ThrowAsync<ValidationException>();
        (await x.Db.Disputes.CountAsync()).Should().Be(1);
    }

    [Theory]
    [InlineData("plate")]
    [InlineData("amount")]
    [InlineData("due")]
    [InlineData("future")]
    [InlineData("missing-date")]
    public async Task InvalidNotice_IsRejected(string invalid)
    {
        using var x = new Fixture(); var n = x.Notice();
        switch (invalid) { case "plate": n.LicensePlate = "59A1-88888"; break; case "amount": n.Amount = 0.5m; break; case "due": n.DueAt = n.ViolationAt.AddDays(-1); break; case "future": n.ViolationAt = DateTime.UtcNow.AddDays(1); break; case "missing-date": n.ViolationAt = default; break; }
        await FluentActions.Invoking(() => x.Create(n)).Should().ThrowAsync<ValidationException>(); (await x.Db.Disputes.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task ViolationOutsideActualRental_CannotBeVerified_ButCanBeRejectedWithExplicitReason()
    {
        using var x = new Fixture(); var n = x.Notice(); n.ViolationAt = x.Booking.EndDate.AddHours(3);
        var d = await x.Create(n); var f = await x.Case(d.Id); f.MatchesRentalPeriod.Should().BeFalse();
        await FluentActions.Invoking(() => x.Verify(d.Id, f.Version)).Should().ThrowAsync<ValidationException>();
        await x.Fine.RejectAsync(d.Id, 9, "Staff", new() { ExpectedVersion = f.Version, Note = "Vi phạm xảy ra sau giờ trả xe thực tế; sai người thuê." }, default);
        f.Status.Should().Be("Rejected"); f.PaymentProofs.Should().BeEmpty(); f.RejectionReason.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task PermissionsAmountAndVersion_PreventWrongActorAndStalePayment()
    {
        using var x = new Fixture(); var f = await x.AwaitPayment();
        await FluentActions.Invoking(() => x.Submit(f, 8)).Should().ThrowAsync<AppException>();
        await FluentActions.Invoking(() => x.Submit(f, amount: 1)).Should().ThrowAsync<ValidationException>();
        await FluentActions.Invoking(() => x.Fine.RespondAsync(f.DisputeId, 40, new() { ExpectedVersion = 1, AcceptResponsibility = true }, default)).Should().ThrowAsync<ValidationException>();
        f.Status.Should().Be("AwaitingPayment"); f.PaymentProofs.Should().BeEmpty();
    }

    [Fact]
    public async Task ConcurrentReaders_SecondWriterCannotReplaceCustomerResponse()
    {
        using var x = new Fixture(); var d = await x.Create(); var f = await x.Case(d.Id); await x.Verify(d.Id, f.Version);
        using var second = x.Open(); var repo = new DisputeRepository(second);
        var service = new TrafficFineService(new TrafficFineRepository(second), repo, new BookingRepository(second), DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>(), NullLogger<TrafficFineService>.Instance);
        await second.Set<TrafficFineCase>().SingleAsync(); await second.Disputes.SingleAsync();
        var version = f.Version;
        await x.Fine.RespondAsync(d.Id, 40, new() { ExpectedVersion = version, AcceptResponsibility = true }, default);
        await FluentActions.Invoking(() => service.RespondAsync(d.Id, 40, new() { ExpectedVersion = version, AcceptResponsibility = false, Note = "Phản hồi từ phiên dữ liệu cũ" }, default)).Should().ThrowAsync<ValidationException>();
        using var read = x.Open(); (await read.Set<TrafficFineCase>().SingleAsync()).Status.Should().Be("AwaitingPayment");
    }

    [Fact]
    public async Task Reminder_OnlyVerifiedUnpaidCases_UsesStableDailyDeduplicationKey()
    {
        using var x = new Fixture(); var d = await x.Create();
        x.Notifications.Requests.Clear(); await x.Fine.SendRemindersAsync(default); x.Notifications.Requests.Should().BeEmpty();
        var f = await x.Case(d.Id); await x.Verify(d.Id, f.Version); x.Notifications.Requests.Clear();
        await x.Fine.SendRemindersAsync(default); var keys = x.Notifications.Requests.Select(n => n.DeduplicationKey).ToList(); keys.Should().HaveCount(2);
        x.Notifications.Requests.Clear(); await x.Fine.SendRemindersAsync(default); x.Notifications.Requests.Select(n => n.DeduplicationKey).Should().Equal(keys);
        await x.Fine.RejectAsync(d.Id, 9, "Staff", new() { ExpectedVersion = f.Version, Note = "Thông báo không hợp lệ sau khi kiểm tra chứng từ." }, default);
        x.Notifications.Requests.Clear(); await x.Fine.SendRemindersAsync(default); x.Notifications.Requests.Should().BeEmpty();
    }

    [Fact]
    public void DatabaseModel_EnforcesNoticeUniqueness_AndSeparatesTrafficFinesFromActiveMonetaryDisputes()
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=127.0.0.1;Port=1;Database=offline;Username=offline").Options);
        var fine = db.Model.FindEntityType(typeof(TrafficFineCase))!;
        fine.FindProperty("Version")!.IsConcurrencyToken.Should().BeTrue();
        fine.GetIndexes().Single(i => i.GetDatabaseName() == "UX_TrafficFineCases_NoticeKey").IsUnique.Should().BeTrue();
        db.Model.FindEntityType(typeof(Dispute))!.GetIndexes().Single(i => i.Properties.Count == 1 && i.Properties[0].Name == "BookingId").GetFilter().Should().Contain("is_traffic_fine = FALSE");
    }
}
