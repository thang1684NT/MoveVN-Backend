using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task CheckInConfirmation_RetryReturnsCommittedHandoverWithoutAnotherHistoryEntry()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 1)).Status.Should().Be("InProgress");
        var count = await db.Set<BookingStatusHistory>().CountAsync();
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 1)).Status.Should().Be("InProgress");
        (await db.InspectionReports.SingleAsync()).Version.Should().Be(2);
        (await db.Set<BookingStatusHistory>().CountAsync()).Should().Be(count);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInVersionAsync(BookingId, OwnerId, 1));
    }

    [Fact]
    public async Task CheckInConfirmation_LegacyEndpointCannotAcceptARewrittenReport()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var report = await db.InspectionReports.SingleAsync();
        report.Version = 3;
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(BookingId, CustomerId));
        (await db.Bookings.SingleAsync()).Status.Should().Be("DepositPaid");
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 3)).Status.Should().Be("InProgress");
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 3)).Status.Should().Be("InProgress");
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 1));
    }

    [Fact]
    public async Task CheckInReport_DamageWithoutDescriptionIsRejectedBeforeSaving()
    {
        var (service, db, _) = CreateService("DepositPaid", false, true);
        using var image = new MemoryStream([1, 2, 3]);
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(BookingId, OwnerId, new() {
            DamageNoted = true, DamageDescription = " ",
            Images = [new() { FileName = "car.jpg", Content = image }]
        }));
        (await db.InspectionReports.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task CheckInReview_RejectResubmitAndConfirm_PreservesHistoryAndUsesLatestVersion()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        var original = await db.InspectionReports.SingleAsync();
        db.CheckInOutImages.Add(new CheckInOutImage {
            BookingId = BookingId, InspectionId = original.Id, ImageUrl = "https://example.com/original.jpg",
            ImageType = "Before", UploadedBy = OwnerId, CreatedAt = original.CreatedAt
        });
        await db.SaveChangesAsync();
        var rejected = await service.RequestCheckInRevisionAsync(BookingId, CustomerId,
            new() { ExpectedVersion = 1, Reason = "Sửa số km và ảnh xe" });
        rejected.RequiresRevision.Should().BeTrue();
        rejected.Version.Should().Be(2);
        rejected.DisplayVersion.Should().Be(1);
        (await db.Bookings.SingleAsync()).Status.Should().Be("DepositPaid");
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(BookingId, CustomerId));
        using var image = new MemoryStream([1, 2, 3]);
        var updated = await service.CreateCheckInReportAsync(BookingId, OwnerId, new() {
            ExpectedVersion = 2, OdometerKm = 1400, FuelLevel = "75%",
            Images = [new() { FileName = "new.jpg", Content = image, CapturedAt = DateTime.UtcNow }]
        });
        updated.Id.Should().Be(original.Id);
        updated.Version.Should().Be(3);
        updated.DisplayVersion.Should().Be(2);
        updated.PreviousCheckIns.Should().ContainSingle().Which.DisplayVersion.Should().Be(1);
        var reloaded = (await service.GetInspectionReportsAsync(BookingId, CustomerId, false)).Single();
        reloaded.DisplayVersion.Should().Be(2);
        updated.RequiresRevision.Should().BeFalse();
        updated.OdometerKm.Should().Be(1400);
        updated.Images.Should().HaveCount(1);
        updated.Images.Should().NotContain(i => i.ImageUrl == "https://example.com/original.jpg");
        (await db.Set<InspectionReportRevision>().SingleAsync()).SnapshotJson.Should().Contain("original.jpg");
        (await db.InspectionReports.CountAsync()).Should().Be(1);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 1));
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 3)).Status.Should().Be("InProgress");
        var confirmed = (await service.GetInspectionReportsAsync(BookingId, OwnerId, false)).Single();
        confirmed.DisplayVersion.Should().Be(2);
    }

    [Theory]
    [InlineData("DepositPaid", false, 1, "Need correction")]
    [InlineData("InProgress", true, 1, "Need correction")]
    [InlineData("DepositPaid", true, 9, "Need correction")]
    [InlineData("DepositPaid", true, 1, " ")]
    public async Task CheckInReview_BlocksWrongActorStateVersionOrEmptyReason(string status, bool isCustomer, int version, string reason)
    {
        var (service, db, _) = CreateService(status, true, true);
        await Assert.ThrowsAsync<ValidationException>(() => service.RequestCheckInRevisionAsync(BookingId,
            isCustomer ? CustomerId : OwnerId, new() { ExpectedVersion = version, Reason = reason }));
        (await db.InspectionReports.SingleAsync()).RequiresRevision.Should().BeFalse();
    }

    [Fact]
    public async Task CheckInReview_CannotOverwriteWithoutRejectionOrResubmitStaleVersion()
    {
        var (service, db, _) = CreateService("DepositPaid", true, true);
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(BookingId, OwnerId, new()));
        await service.RequestCheckInRevisionAsync(BookingId, CustomerId, new() { ExpectedVersion = 1, Reason = "Correct km" });
        await Assert.ThrowsAsync<ValidationException>(() => service.CreateCheckInReportAsync(BookingId, OwnerId, new() { ExpectedVersion = 1 }));
        (await db.InspectionReports.SingleAsync()).RequiresRevision.Should().BeTrue();
    }
}
