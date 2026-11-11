using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    private sealed class InspectionConfig : ISystemConfigService
    {
        public bool Enabled = true;
        public int Hours = 1;
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken ct = default) => Task.FromResult(Enabled);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken ct = default) => Task.FromResult(Hours);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken ct = default) => Task.FromResult(fallback);
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken ct = default) => Task.FromResult(fallback);
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? actor, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("CheckIn", "DepositPaid", "InProgress")]
    [InlineData("CheckOut", "Returning", "Returned")]
    public async Task InspectionAutoConfirm_AfterDeadline_Once_WithSystemAudit(string type, string initial, string final)
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService(initial, true, true, seedCheckOut: type == "CheckOut", wallet: wallet, systemConfig: new InspectionConfig());
        var report = await db.InspectionReports.SingleAsync(r => r.Type == type);
        report.CreatedAt = DateTime.UtcNow.AddHours(-2);
        if (type == "CheckOut")
            db.BookingSurcharges.Add(new BookingSurcharge { BookingId = BookingId, FeeType = "Cleaning", Status = "PendingConfirmation", Amount = 50000 });
        await db.SaveChangesAsync();
        (await service.AutoConfirmInspectionAsync(BookingId, type, report.Version)).Should().BeTrue();
        (await db.Bookings.SingleAsync()).Status.Should().Be(final);
        (await service.AutoConfirmInspectionAsync(BookingId, type, report.Version)).Should().BeFalse();
        var history = await db.Set<BookingStatusHistory>().SingleAsync(h => h.ToStatus == final);
        history.ChangedBy.Should().BeNull();
        history.Note.Should().Contain("Hệ thống tự duyệt");
        (await db.AuditLogs.SingleAsync()).ActorRole.Should().Be("System");
        wallet.SurchargeCollectionCalls.Should().Be(0);
        if (type == "CheckOut") (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("Unpaid");
    }

    [Theory]
    [InlineData("CheckIn", "disabled")]
    [InlineData("CheckIn", "early")]
    [InlineData("CheckIn", "revision")]
    [InlineData("CheckIn", "stale")]
    [InlineData("CheckIn", "dispute")]
    [InlineData("CheckIn", "contract")]
    [InlineData("CheckIn", "invalid-config")]
    [InlineData("CheckOut", "disabled")]
    [InlineData("CheckOut", "early")]
    [InlineData("CheckOut", "revision")]
    [InlineData("CheckOut", "stale")]
    [InlineData("CheckOut", "dispute")]
    [InlineData("CheckOut", "amended")]
    public async Task InspectionAutoConfirm_DoesNotBypassDeadlineReviewOrDispute(string type, string reason)
    {
        var initial = type == "CheckIn" ? "DepositPaid" : "Returning";
        var config = new InspectionConfig { Enabled = reason != "disabled", Hours = reason == "invalid-config" ? 0 : 1 };
        var (service, db, _) = CreateService(initial, true, reason != "contract", seedCheckOut: type == "CheckOut", systemConfig: config);
        var report = await db.InspectionReports.SingleAsync(r => r.Type == type);
        report.CreatedAt = DateTime.UtcNow.AddHours(reason == "early" ? -.5 : -2);
        report.RequiresRevision = reason == "revision";
        if (reason == "amended") db.Set<InspectionReportRevision>().Add(new InspectionReportRevision {
            InspectionReportId = report.Id, Version = report.Version, CreatedAt = DateTime.UtcNow.AddMinutes(-5)
        });
        if (reason == "dispute") db.Disputes.Add(new Dispute { BookingId = BookingId, Status = "Open" });
        await db.SaveChangesAsync();
        (await service.AutoConfirmInspectionAsync(BookingId, type, reason == "stale" ? report.Version + 1 : report.Version)).Should().BeFalse();
        (await db.Bookings.SingleAsync()).Status.Should().Be(initial);
        (await db.AuditLogs.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task InspectionAutoConfirm_AdminHoursAreUsed_AndLatestRevisionResetsQueueDeadline()
    {
        var config = new InspectionConfig { Hours = 3 };
        var (service, db, _) = CreateService("Returning", true, true, seedCheckOut: true, systemConfig: config);
        var report = await db.InspectionReports.SingleAsync(r => r.Type == "CheckOut");
        report.CreatedAt = DateTime.UtcNow.AddHours(-2);
        await db.SaveChangesAsync();
        (await service.AutoConfirmInspectionAsync(BookingId, "CheckOut", report.Version)).Should().BeFalse();
        config.Hours = 1;
        InspectionAutoConfirmJob.DueReports(db, "CheckOut", DateTime.UtcNow.AddHours(-1)).Should().ContainSingle();
        db.Set<InspectionReportRevision>().Add(new InspectionReportRevision { InspectionReportId = report.Id, CreatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();
        InspectionAutoConfirmJob.DueReports(db, "CheckOut", DateTime.UtcNow.AddHours(-1)).Should().BeEmpty();
        (await service.AutoConfirmInspectionAsync(BookingId, "CheckOut", report.Version)).Should().BeFalse();
    }
}
