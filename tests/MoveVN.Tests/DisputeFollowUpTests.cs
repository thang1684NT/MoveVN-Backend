using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class DisputeFollowUpTests
{
    [Fact]
    public void Deadline_UsesLatestAcceptanceForSettlement_AndSeparateConfiguredHours()
    {
        var now = DateTime.UtcNow;
        var deadline = DisputeFollowUpRules.Deadline(new DisputeListItem {
            Status = "AwaitingExternalSettlement", DecisionIssuedAt = now.AddDays(-2),
            CustomerAcceptedAt = now.AddHours(-2), OwnerAcceptedAt = now.AddHours(-1), UpdatedAt = now
        }, 72, 24);
        deadline!.Value.Stage.Should().Be("Settlement");
        deadline.Value.DueAt.Should().Be(now.AddHours(23));
    }

    [Theory]
    [InlineData("Resolved", "Damage")]
    [InlineData("Open", "TrafficFine")]
    public void Deadline_ExcludesClosedAndSeparateFineWorkflow(string status, string type)
        => DisputeFollowUpRules.Deadline(new DisputeListItem { Status = status, ReportType = type }).Should().BeNull();

    [Theory]
    [InlineData("AwaitingExternalSettlement", "AwaitingExternalSettlement")]
    [InlineData("DecisionIssued", "Escalated")]
    public async Task Overdue_EscalatesWithoutAcceptingOrMovingMoney_AndPreservesActionableStages(string status, string expected)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var now = DateTime.UtcNow;
        db.Users.AddRange(new User { Id = 501, FullName = "Staff phụ trách", Status = "Active" }, new User { Id = 502, FullName = "Staff khác", Status = "Active" }, new User { Id = 601, FullName = "Admin", Status = "Active" });
        db.Roles.AddRange(new Role { Id = 1001, Name = "Staff" }, new Role { Id = 1002, Name = "Admin" });
        db.UserRoles.AddRange(new UserRole { UserId = 501, RoleId = 1001 }, new UserRole { UserId = 502, RoleId = 1001 }, new UserRole { UserId = 601, RoleId = 1002 });
        db.Bookings.Add(new Booking { Id = 1, BookingCode = "BK-OVERDUE", CustomerId = 10, OwnerId = 20 });
        var dispute = new Dispute { Id = 1, BookingId = 1, Status = status, AssignedStaffId = 501,
            UpdatedAt = now.AddDays(-4), DecisionIssuedAt = now.AddDays(-4), EvidenceRequestedAt = now.AddDays(-4),
            Resolution = "Đã đối chiếu và gửi phương án cho hai bên.",
            ExternalSettlementAmount = 500000, PlatformSettledAmount = 0 };
        db.Disputes.Add(dispute);
        await db.SaveChangesAsync();
        using var provider = new ServiceCollection().BuildServiceProvider();
        var worker = new DisputeFollowUpBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<DisputeFollowUpBackgroundService>.Instance);
        var notifications = System.Reflection.DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();
        await worker.ProcessAsync(db, notifications, now, 72, 72, default);
        dispute.Status.Should().Be(expected);
        dispute.AdminManaged.Should().BeTrue();
        dispute.CustomerAccepted.Should().BeFalse();
        dispute.OwnerAccepted.Should().BeFalse();
        dispute.CustomerExternalConfirmed.Should().BeFalse();
        dispute.OwnerExternalConfirmed.Should().BeFalse();
        dispute.ExternalSettlementAmount.Should().Be(500000);
        dispute.PlatformSettledAmount.Should().Be(0);
        db.WalletTransactions.Should().BeEmpty();
        db.AuditLogs.Should().ContainSingle(a => a.Action == "DisputeResponseOverdue");
        var requests = ((CheckoutReminderTests.NotificationProxy)notifications).Requests;
        requests.Select(r => r.UserId).Should().BeEquivalentTo(new long[] { 10, 20, 501, 601 });
        requests.Single(r => r.UserId == 601).DataJson.Should().Contain("/admin/disputes?disputeId=1");
        requests.Single(r => r.UserId == 501).DataJson.Should().Contain("/staff/disputes?disputeId=1");
        await worker.ProcessAsync(db, notifications, now.AddMinutes(5), 72, 72, default);
        db.AuditLogs.Should().HaveCount(1);
    }

    [Theory]
    [InlineData("Open", false)]
    [InlineData("Investigating", false)]
    [InlineData("NeedMoreEvidence", false)]
    [InlineData("NeedMoreEvidence", true)]
    [InlineData("DecisionIssued", false)]
    [InlineData("AwaitingExternalSettlement", false)]
    public async Task Overdue_BeforeACompleteProposal_OnlyRemindsAndKeepsStaffInControl(string status, bool hasProposal)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var now = DateTime.UtcNow;
        var updatedAt = now.AddDays(-4);
        db.Users.Add(new User { Id = 501, FullName = "Staff phụ trách", Status = "Active" });
        db.Bookings.Add(new Booking { Id = 1, BookingCode = "BK-REMINDER", CustomerId = 10, OwnerId = 20 });
        var dispute = new Dispute { Id = 1, BookingId = 1, Status = status, AssignedStaffId = 501,
            UpdatedAt = updatedAt, DecisionIssuedAt = hasProposal ? updatedAt : null,
            Resolution = hasProposal ? "Phương án cũ đang cần bổ sung bằng chứng." : null,
            EvidenceRequestedAt = updatedAt };
        db.Disputes.Add(dispute);
        await db.SaveChangesAsync();
        using var provider = new ServiceCollection().BuildServiceProvider();
        var worker = new DisputeFollowUpBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<DisputeFollowUpBackgroundService>.Instance);
        var notifications = System.Reflection.DispatchProxy.Create<INotificationService, CheckoutReminderTests.NotificationProxy>();

        await worker.ProcessAsync(db, notifications, now, 72, 72, default);
        await worker.ProcessAsync(db, notifications, now.AddMinutes(5), 72, 72, default);

        dispute.Status.Should().Be(status);
        dispute.AdminManaged.Should().BeFalse();
        dispute.EscalatedAt.Should().BeNull();
        dispute.AssignedStaffId.Should().Be(501);
        dispute.UpdatedAt.Should().Be(updatedAt);
        db.AuditLogs.Should().BeEmpty();
        var requests = ((CheckoutReminderTests.NotificationProxy)notifications).Requests;
        requests.Should().NotBeEmpty().And.OnlyContain(r => r.Body.Contains("chưa được chuyển Admin"));
        requests.Should().Contain(r => r.UserId == 501);
    }
}
