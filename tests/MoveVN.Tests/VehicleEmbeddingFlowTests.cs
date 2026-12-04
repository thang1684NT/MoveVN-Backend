using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Services;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleEmbeddingFlowTests
{
    [Fact]
    public async Task Approving_listing_enqueues_embedding_after_status_is_saved()
    {
        await using var context = CreateContext();
        SeedPricing(context);
        context.Vehicles.Add(new Vehicle
        {
            Id = 10,
            OwnerId = 20,
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            LicensePlate = "59X1-12345",
            AreaId = 1,
            Status = VehicleStatus.Pending
        });
        await context.SaveChangesAsync();
        var scheduler = new RecordingScheduler(id =>
        {
            Assert.Equal(VehicleStatus.Approved, context.Vehicles.Single(vehicle => vehicle.Id == id).Status);
        });
        var notifications = new RecordingNotificationService();
        var imageDownloader = new FakeImageDownloader();

        var service = new VehicleModerationService(
            new VehicleCatalogRepository(context),
            null!,
            null!,
            null!,
            null!,
            new CurrentUser(99),
            scheduler,
            notifications,
            imageDownloader,
            null!,
            NullLogger<VehicleModerationService>.Instance);

        await service.ApproveListingAsync(10, allowOverride: true);

        Assert.Equal([10], scheduler.VehicleIds);
        var vehicle = await context.Vehicles.SingleAsync(item => item.Id == 10);
        Assert.Equal(VehicleStatus.Approved, vehicle.Status);
        Assert.Equal(99, vehicle.ApprovedBy);
        var notification = Assert.Single(notifications.Requests);
        Assert.Equal(20, notification.UserId);
        Assert.Equal("VehicleListingModeration", notification.Type);
        Assert.Equal("Both", notification.Channel);
        Assert.StartsWith("vehicle:10:listing:Approved:", notification.DeduplicationKey);
        Assert.Contains("/owner/vehicles/10", notification.DataJson);
    }

    [Fact]
    public async Task Reapproving_after_owner_changes_creates_a_new_notification_cycle()
    {
        await using var context = CreateContext();
        SeedPricing(context);
        context.Vehicles.Add(new Vehicle
        {
            Id = 10,
            OwnerId = 20,
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            LicensePlate = "59X1-12345",
            AreaId = 1,
            Status = VehicleStatus.Pending
        });
        await context.SaveChangesAsync();
        var notifications = new RecordingNotificationService();
        var scheduler = new RecordingScheduler();
        var imageDownloader = new FakeImageDownloader();

        var service = new VehicleModerationService(
            new VehicleCatalogRepository(context),
            null!,
            null!,
            null!,
            null!,
            new CurrentUser(99),
            scheduler,
            notifications,
            imageDownloader,
            null!,
            NullLogger<VehicleModerationService>.Instance);

        await service.ApproveListingAsync(10, allowOverride: true);
        await service.ApproveListingAsync(10, allowOverride: true);
        var vehicle = await context.Vehicles.SingleAsync(item => item.Id == 10);
        vehicle.Status = VehicleStatus.Pending;
        vehicle.ApprovedAt = null;
        vehicle.ApprovedBy = null;
        await context.SaveChangesAsync();
        await service.ApproveListingAsync(10, allowOverride: true);

        Assert.Equal(3, notifications.Requests.Count);
        Assert.Equal(notifications.Requests[0].DeduplicationKey, notifications.Requests[1].DeduplicationKey);
        Assert.NotEqual(notifications.Requests[1].DeduplicationKey, notifications.Requests[2].DeduplicationKey);
        Assert.All(notifications.Requests,
            request => Assert.StartsWith("vehicle:10:listing:Approved:", request.DeduplicationKey));
        Assert.Equal([10, 10], scheduler.VehicleIds);
    }

    [Fact]
    public async Task Rejecting_listing_immediately_notifies_paid_customer()
    {
        await using var context = CreateContext();
        context.Vehicles.Add(new Vehicle { Id = 10, OwnerId = 20, Status = VehicleStatus.Pending });
        context.Bookings.AddRange(
            new Booking { Id = 11, VehicleId = 10, CustomerId = 21, OwnerId = 20, Status = "DepositPaid", BookingCode = "BK-PAID" },
            new Booking { Id = 12, VehicleId = 10, CustomerId = 22, OwnerId = 20, Status = "Completed" });
        await context.SaveChangesAsync();
        var notifications = new RecordingNotificationService();
        var service = new VehicleModerationService(new VehicleCatalogRepository(context), null!, null!, null!, null!,
            new CurrentUser(99), new RecordingScheduler(), notifications, new FakeImageDownloader(), null!,
            NullLogger<VehicleModerationService>.Instance);

        await service.RejectListingAsync(10, "Không đủ điều kiện cho thuê");

        var notice = Assert.Single(notifications.Requests, request => request.Type == "Booking");
        Assert.Equal(21, notice.UserId);
        Assert.Equal("InApp", notice.Channel);
        Assert.Contains("BK-PAID", notice.Body);
        Assert.Contains("hủy miễn phí", notice.Body);
        Assert.Contains("/customer/bookings/11", notice.DataJson);
        Assert.Equal("DepositPaid", (await context.Bookings.SingleAsync(b => b.Id == 11)).Status);
    }

    [Fact]
    public async Task Reviewing_vehicle_document_notifies_owner_for_each_decision()
    {
        await using var context = CreateContext();
        context.Vehicles.Add(new Vehicle
        {
            Id = 10,
            OwnerId = 20,
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            LicensePlate = "59X1-12345",
            Status = VehicleStatus.Pending
        });
        context.VehicleDocuments.Add(new VehicleDocument
        {
            Id = 30,
            VehicleId = 10,
            DocType = "VehicleRegistration",
            FileUrl = "https://example.test/vehicle-registration.jpg"
        });
        await context.SaveChangesAsync();

        var notifications = new RecordingNotificationService();
        var imageDownloader = new FakeImageDownloader();

        var service = new VehicleModerationService(
            new VehicleCatalogRepository(context),
            null!,
            null!,
            new RecordingVerificationLogService(),
            new RecordingUploadAttemptLimiter(),
            new CurrentUser(99),
            new RecordingScheduler(),
            notifications,
            imageDownloader,
            null!,
            NullLogger<VehicleModerationService>.Instance);

        await service.ApproveDocumentAsync(10, 30);
        await service.RejectDocumentAsync(10, 30, "Ảnh bị mờ");
        await service.RequestMoreInfoAsync(10, 30, "Chụp lại mặt trước");

        Assert.Collection(
            notifications.Requests,
            request =>
            {
                Assert.Equal("InApp", request.Channel);
                Assert.Equal("vehicle:10:document:30:Verified", request.DeduplicationKey);
                Assert.Contains("DocumentVerified", request.DataJson);
            },
            request =>
            {
                Assert.Equal("Both", request.Channel);
                Assert.Equal("vehicle:10:document:30:Rejected", request.DeduplicationKey);
                Assert.Contains("Ảnh bị mờ", request.Body);
            },
            request =>
            {
                Assert.Equal("Both", request.Channel);
                Assert.Equal("vehicle:10:document:30:NeedMoreInfo", request.DeduplicationKey);
                Assert.Contains("Chụp lại mặt trước", request.Body);
            });
    }

    [Fact]
    public async Task Admin_create_enqueues_embedding_after_complete_approved_vehicle_is_saved()
    {
        await using var context = CreateContext();
        context.OwnerProfiles.Add(new OwnerProfile { Id = 1, UserId = 20 });
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
        context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
        await context.SaveChangesAsync();
        var scheduler = new RecordingScheduler(id =>
        {
            var vehicle = context.Vehicles.Single(item => item.Id == id);
            Assert.Equal(VehicleStatus.Approved, vehicle.Status);
            Assert.True(context.VehiclePricing.Any(pricing => pricing.VehicleId == id));
        });
        var service = new AdminPostManagementService(
            new VehicleCatalogRepository(context), new FakePricing(), null!, null!, scheduler);

        var result = await service.CreateVehicleAsync(new CreateAdminVehicleRequest
        {
            OwnerId = 20,
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            Year = 2025,
            LicensePlate = "59X1-12345",
            Address = "Test address",
            PricePerDay = 100_000,
            DepositPercent = 20,
            DeliveryFreeRadiusKm = 5,
            DeliveryFeePerKm = 10000,
            DeliveryMaxRadiusKm = 50
        }, adminUserId: 99);

        Assert.Equal(5m, result.DeliveryFreeRadiusKm);
        Assert.Equal(10000m, result.DeliveryFeePerKm);
        Assert.Equal(50m, result.DeliveryMaxRadiusKm);
        Assert.Equal(VehicleStatus.Approved, result.Status);
        Assert.Equal([result.Id], scheduler.VehicleIds);
    }

    [Fact]
    public async Task Admin_update_reindexes_approved_search_content_without_overwriting_document_decision()
    {
        await using var context = CreateContext();
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
        context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
        context.Vehicles.Add(new Vehicle
        {
            Id = 10,
            OwnerId = 20,
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            Year = 2025,
            LicensePlate = "59X1-12345",
            Address = "Test address",
            Description = "Old description",
            Status = VehicleStatus.Approved
        });
        context.VehicleDocuments.Add(new VehicleDocument
        {
            Id = 30,
            VehicleId = 10,
            DocType = "Registration",
            FileUrl = "https://example.test/registration.jpg",
            IsCurrent = true,
            Verified = false,
            VerificationStatus = MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.ManualReview,
            VerificationProvider = "AI_VERIFICATION"
        });
        await context.SaveChangesAsync();
        var scheduler = new RecordingScheduler();
        var service = new AdminPostManagementService(
            new VehicleCatalogRepository(context), new FakePricing(), null!, null!, scheduler);
        var request = new UpdateAdminVehicleRequest
        {
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            Year = 2025,
            LicensePlate = "59X1-12345",
            Address = "Test address",
            Description = "New description",
            DeliveryFreeRadiusKm = 5,
            DeliveryFeePerKm = 10000,
            DeliveryMaxRadiusKm = 50,
            DepositPercent = 20,
            PricingMode = "Fixed",
            FixedPricePerDay = 100_000,
            FeatureIds = [],
            SurchargePolicies = []
        };

        await service.UpdateVehicleAsync(10, request);

        Assert.Equal([10], scheduler.VehicleIds);
        var updatedVehicle = await context.Vehicles.SingleAsync(item => item.Id == 10);
        Assert.Equal(5m, updatedVehicle.DeliveryFreeRadiusKm);
        Assert.Equal(10000m, updatedVehicle.DeliveryFeePerKm);
        Assert.Equal(50m, updatedVehicle.DeliveryMaxRadiusKm);
        var document = await context.VehicleDocuments.SingleAsync(item => item.Id == 30);
        Assert.False(document.Verified);
        Assert.Equal(MoveVN.Domain.Enums.VehicleDocumentVerificationStatus.ManualReview, document.VerificationStatus);
        Assert.Equal("AI_VERIFICATION", document.VerificationProvider);

        request.DeliveryFreeRadiusKm = null;
        request.DeliveryFeePerKm = null;
        request.DeliveryMaxRadiusKm = null;
        request.DepositPercent = 30;
        await service.UpdateVehicleAsync(10, request);
        Assert.Equal([10], scheduler.VehicleIds);
        Assert.Null(updatedVehicle.DeliveryFreeRadiusKm);
        Assert.Null(updatedVehicle.DeliveryFeePerKm);
        Assert.Null(updatedVehicle.DeliveryMaxRadiusKm);
    }

    [Fact]
    public async Task Admin_update_persists_vehicle_images_and_preserves_them_when_omitted()
    {
        await using var context = CreateContext();
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
        context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
        context.Vehicles.Add(new Vehicle
        {
            Id = 10, OwnerId = 20, BrandId = 1, ModelId = 2,
            VehicleType = "Motorbike", Year = 2025, LicensePlate = "59X1-12345",
            Address = "Test address", Status = VehicleStatus.Approved
        });
        context.VehicleImages.Add(new VehicleImage
        {
            VehicleId = 10, ImageUrl = "https://example.test/old.jpg",
            IsPrimary = true, SortOrder = 0
        });
        await context.SaveChangesAsync();
        var service = new AdminPostManagementService(
            new VehicleCatalogRepository(context), new FakePricing(), null!, null!, new RecordingScheduler());
        var request = new UpdateAdminVehicleRequest
        {
            BrandId = 1, ModelId = 2, VehicleType = "Motorbike", Year = 2025,
            LicensePlate = "59X1-12345", Address = "Test address",
            DepositPercent = 20, PricingMode = "Fixed", FixedPricePerDay = 100_000,
            ImageUrls = ["https://example.test/new-1.jpg", "https://example.test/new-2.jpg"],
            FeaturedImageIndex = 1
        };

        await service.UpdateVehicleAsync(10, request);
        context.ChangeTracker.Clear();
        var images = await context.VehicleImages.OrderBy(image => image.SortOrder).ToListAsync();
        Assert.Equal(new[] { "https://example.test/new-1.jpg", "https://example.test/new-2.jpg" },
            images.Select(image => image.ImageUrl).ToArray());
        Assert.Equal(new[] { false, true }, images.Select(image => image.IsPrimary).ToArray());

        request.ImageUrls = null;
        await service.UpdateVehicleAsync(10, request);
        context.ChangeTracker.Clear();
        Assert.Equal(2, await context.VehicleImages.CountAsync());
        Assert.Equal("https://example.test/new-2.jpg",
            (await context.VehicleImages.SingleAsync(image => image.IsPrimary)).ImageUrl);
    }

    [Fact]
    public async Task Embedding_job_calls_python_reindex_for_vehicle()
    {
        var client = new FakeAiVehicleSearchClient(new AiVehicleReindexResponse
        {
            Ok = true,
            VehicleId = 10,
            EmbeddingModel = "test-model",
            ContentHash = "hash"
        });
        var job = new VehicleEmbeddingJob(client, NullLogger<VehicleEmbeddingJob>.Instance);

        await job.RunAsync(10, CancellationToken.None);

        Assert.Equal([10], client.ReindexedVehicleIds);
    }

    [Fact]
    public async Task Embedding_job_throws_when_python_does_not_index_so_Hangfire_can_retry()
    {
        var client = new FakeAiVehicleSearchClient(new AiVehicleReindexResponse
        {
            Ok = false,
            VehicleId = 10,
            Message = "Database unavailable"
        });
        var job = new VehicleEmbeddingJob(client, NullLogger<VehicleEmbeddingJob>.Instance);

        await Assert.ThrowsAsync<InvalidOperationException>(() => job.RunAsync(10, CancellationToken.None));
    }

    private static AppDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"vehicle-embedding-flow-{Guid.NewGuid()}")
            .Options;
        return new AppDbContext(options);
    }

    private static void SeedPricing(AppDbContext context)
    {
        context.PricingRegion.Add(new PricingRegion { Id = 1, Code = "SG", Coefficient = 1m, IsActive = true });
        context.Area.Add(new Area { Id = 1, Province = "HCM", District = "Q1", PricingRegionId = 1, IsActive = true });
        context.VehicleModelPricing.Add(new VehicleModelPricing
        {
            Id = 1, ModelId = 2, BasePrice = 100_000,
            SuggestedMinPrice = 80_000, SuggestedMaxPrice = 150_000, IsActive = true
        });
    }

    private sealed class RecordingScheduler(Action<long>? onEnqueue = null) : IVehicleEmbeddingScheduler
    {
        public List<long> VehicleIds { get; } = [];

        public void Enqueue(long vehicleId)
        {
            onEnqueue?.Invoke(vehicleId);
            VehicleIds.Add(vehicleId);
        }
    }

    private sealed class CurrentUser(long userId) : ICurrentUserContext
    {
        public long? UserId { get; } = userId;
    }

    private sealed class FakeImageDownloader : IImageDownloader
    {
        public Task<byte[]> DownloadAsync(
            string url,
            CancellationToken cancellationToken = default)
            => Task.FromResult<byte[]>([1, 2, 3]);
    }

    internal sealed class RecordingNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Requests { get; } = [];

        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            return Task.FromResult(new NotificationResponse
            {
                Id = Requests.Count,
                Type = request.Type,
                Title = request.Title,
                Body = request.Body,
                DataJson = request.DataJson,
                Channel = request.Channel
            });
        }

        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null)
            => throw new NotImplementedException();

        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null)
            => throw new NotImplementedException();

        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    private sealed class RecordingVerificationLogService : IVehicleVerificationLogService
    {
        public Task LogAsync(VehicleVerificationLogEntry entry, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class RecordingUploadAttemptLimiter : IVehicleDocumentUploadAttemptLimiter
    {
        public Task<VehicleDocumentUploadAttemptState> GetStateAsync(long ownerId, CancellationToken cancellationToken = default)
            => Task.FromResult(new VehicleDocumentUploadAttemptState());

        public Task RegisterFailureAsync(long ownerId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task RegisterAcceptedAsync(long ownerId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class FakePricing : IPricingCalculatorService
    {
        public Task<PricingSuggestionResponse> GetSuggestionAsync(int modelId, int areaId, DateOnly? date = null,
            decimal? vacantRate = null, CancellationToken cancellationToken = default, bool includeDynamic = false)
            => throw new NotImplementedException();

        public Task ValidatePricingAsync(Vehicle vehicle, UpdateVehiclePricingRequest request,
            CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<decimal> CalculateCurrentPriceAsync(Vehicle vehicle, UpdateVehiclePricingRequest request,
            DateOnly date, CancellationToken cancellationToken = default)
            => Task.FromResult(request.FixedPricePerDay ?? 100_000m);
    }

    private sealed class FakeAiVehicleSearchClient(AiVehicleReindexResponse response) : IAiVehicleSearchClient
    {
        public List<long> ReindexedVehicleIds { get; } = [];

        public Task<AiVehicleReindexResponse> ReindexVehicleAsync(long vehicleId, CancellationToken cancellationToken = default)
        {
            ReindexedVehicleIds.Add(vehicleId);
            return Task.FromResult(response);
        }

        public Task<AiParsedVehicleQuery> ParseVehicleQueryAsync(string query, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiVehicleSearchResponse> SearchVehiclesAsync(AiVehicleSearchRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiModelTestResponse> TestModelAsync(AiModelTestRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiVehicleBatchReindexResponse> ReindexVehiclesAsync(AiVehicleBatchReindexRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiVehicleDescriptionSuggestionResponse> GenerateVehicleDescriptionAsync(
            AiVehicleDescriptionSuggestionRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<AiHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}
