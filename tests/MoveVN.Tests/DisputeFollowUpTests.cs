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
    [InlineData("NeedMoreEvidence", "NeedMoreEvidence")]
    [InlineData("AwaitingExternalSettlement", "AwaitingExternalSettlement")]
    [InlineData("DecisionIssued", "Escalated")]
    public async Task Overdue_EscalatesWithoutAcceptingOrMovingMoney_AndPreservesActionableStages(string status, string expected)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        var now = DateTime.UtcNow;
        db.Bookings.Add(new Booking { Id = 1, BookingCode = "BK-OVERDUE", CustomerId = 10, OwnerId = 20 });
        var dispute = new Dispute { Id = 1, BookingId = 1, Status = status,
            UpdatedAt = now.AddDays(-4), DecisionIssuedAt = now.AddDays(-4), EvidenceRequestedAt = now.AddDays(-4),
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
        ((CheckoutReminderTests.NotificationProxy)notifications).Requests.Select(r => r.UserId).Should().BeEquivalentTo(new long[] { 10, 20 });
        await worker.ProcessAsync(db, notifications, now.AddMinutes(5), 72, 72, default);
        db.AuditLogs.Should().HaveCount(1);
    }
}
