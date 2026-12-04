using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Tests;
public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("CheckIn", false)]
    [InlineData("CheckIn", true)]
    [InlineData("CheckOut", false)]
    [InlineData("CheckOut", true)]
    public async Task InspectionLibraryUpload_RejectsMissingOrStaleCapture(string type, bool oldTimestamp)
    {
        var (service, db, _) = CreateService(type == "CheckIn" ? "DepositPaid" : "InProgress", type != "CheckIn", true);
        using var content = new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jLnoAAAAASUVORK5CYII="));
        var request = new CreateInspectionReportRequest {
            OdometerKm = 1200, ActualReturnAt = type == "CheckOut" ? DateTime.UtcNow : null,
            Images = [new() { FileName = "library.png", Content = content, CapturedAt = oldTimestamp ? DateTime.UtcNow.AddDays(-10) : null }]
        };
        Func<Task> create = async () => {
            if (type == "CheckIn") await service.CreateCheckInReportAsync(BookingId, OwnerId, request);
            else await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        };
        await create.Should().ThrowAsync<MoveVN.Application.Common.Exceptions.ValidationException>();
        (await db.CheckInOutImages.CountAsync()).Should().Be(0);
    }

    [Theory]
    [InlineData("CheckIn")]
    [InlineData("CheckOut")]
    public async Task InspectionCameraCapture_AcceptsRecentWatermarkedPhoto(string type)
    {
        var (service, db, _) = CreateService(type == "CheckIn" ? "DepositPaid" : "InProgress", type != "CheckIn", true);
        using var content = new MemoryStream(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jLnoAAAAASUVORK5CYII="));
        var request = new CreateInspectionReportRequest {
            OdometerKm = 1200, ActualReturnAt = type == "CheckOut" ? DateTime.UtcNow : null,
            Images = [new() { FileName = "camera.png", Content = content, CapturedAt = DateTime.UtcNow, PhotoCategory = "Front" }]
        };
        var report = type == "CheckIn" ? await service.CreateCheckInReportAsync(BookingId, OwnerId, request)
            : await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        report.Type.Should().Be(type);
        report.Images.Single().PhotoCategory.Should().Be("Front");
        (await db.CheckInOutImages.CountAsync()).Should().Be(1);
    }
}
