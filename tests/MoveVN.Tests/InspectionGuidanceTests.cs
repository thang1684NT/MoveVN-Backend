using FluentAssertions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Theory]
    [InlineData("CheckIn", 1)]
    [InlineData("CheckIn", 20)]
    [InlineData("CheckOut", 1)]
    [InlineData("CheckOut", 20)]
    public async Task InspectionGuidance_AllowsSkippedAnglesAndPreservesCategories(string type, int count)
    {
        var (service, db, _) = CreateService(type == "CheckIn" ? "DepositPaid" : "InProgress", type != "CheckIn", true);
        var request = new CreateInspectionReportRequest
        {
            OdometerKm = 1200, ActualReturnAt = type == "CheckOut" ? DateTime.UtcNow : null,
            Images = Enumerable.Range(0, count).Select(i => new InspectionImageUpload
            {
                FileName = $"photo-{i}.png", Content = new MemoryStream([1, 2, 3]), CapturedAt = DateTime.UtcNow,
                PhotoCategory = i == 0 ? "Front" : "Damage"
            }).ToList()
        };
        var report = type == "CheckIn"
            ? await service.CreateCheckInReportAsync(BookingId, OwnerId, request)
            : await service.CreateCheckOutReportAsync(BookingId, OwnerId, request);
        report.Images.Should().HaveCount(count);
        report.Images.Count(image => image.PhotoCategory == "Front").Should().Be(1);
        db.CheckInOutImages.Count(image => image.PhotoCategory == "Front").Should().Be(1);
    }

    [Theory]
    [InlineData("CheckIn")]
    [InlineData("CheckOut")]
    public async Task InspectionGuidance_RejectsMoreThanTwentyPhotos(string type)
    {
        var (service, _, _) = CreateService(type == "CheckIn" ? "DepositPaid" : "InProgress", type != "CheckIn", true);
        var request = new CreateInspectionReportRequest
        {
            OdometerKm = 1200, ActualReturnAt = type == "CheckOut" ? DateTime.UtcNow : null,
            Images = Enumerable.Range(0, 21).Select(_ => new InspectionImageUpload { FileName = "photo.png", Content = new MemoryStream([1]) }).ToList()
        };
        Func<Task> act = async () => { if (type == "CheckIn") await service.CreateCheckInReportAsync(BookingId, OwnerId, request); else await service.CreateCheckOutReportAsync(BookingId, OwnerId, request); };
        await act.Should().ThrowAsync<ValidationException>();
    }
}

public class InspectionCategoryTests
{
    [Fact]
    public void Categories_AreOptionalAndDoNotRequireUniqueOrCompleteAngles()
    {
        InspectionPhotoRules.ValidateCategories([new() { PhotoCategory = "Front" }, new() { PhotoCategory = "Front" }, new()]).Should().BeNull();
        InspectionPhotoRules.ValidateCategories([new() { PhotoCategory = "Invalid" }]).Should().NotBeNull();
    }
}
