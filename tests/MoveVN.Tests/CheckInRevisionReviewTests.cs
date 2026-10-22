using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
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
        (await db.Bookings.SingleAsync()).Status.Should().Be("DepositPaid");
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInAsync(BookingId, CustomerId));
        using var image = new MemoryStream([1, 2, 3]);
        var updated = await service.CreateCheckInReportAsync(BookingId, OwnerId, new() {
            ExpectedVersion = 2, OdometerKm = 1400, FuelLevel = "75%",
            Images = [new() { FileName = "new.jpg", Content = image }]
        });
        updated.Id.Should().Be(original.Id);
        updated.Version.Should().Be(3);
        updated.RequiresRevision.Should().BeFalse();
        updated.OdometerKm.Should().Be(1400);
        updated.Images.Should().HaveCount(1);
        updated.Images.Should().NotContain(i => i.ImageUrl == "https://example.com/original.jpg");
        (await db.Set<InspectionReportRevision>().SingleAsync()).SnapshotJson.Should().Contain("original.jpg");
        (await db.InspectionReports.CountAsync()).Should().Be(1);
        await Assert.ThrowsAsync<ValidationException>(() => service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 1));
        (await service.ConfirmCheckInVersionAsync(BookingId, CustomerId, 3)).Status.Should().Be("InProgress");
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
