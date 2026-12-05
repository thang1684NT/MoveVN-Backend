using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleUpdateInformationTests
{
    private const long VehicleId = 10;
    private const long OwnerId = 20;

    [Fact]
    public async Task Admin_edit_records_actual_admin_and_data_without_creating_a_second_status_log()
    {
        await using var fixture = new Fixture(relational: true, asAdmin: true);
        var request = Fixture.ValidAdminRequest();
        request.Description = "Admin corrected description";
        await fixture.AdminService.UpdateVehicleAsync(VehicleId, request);
        var log = System.Text.Json.JsonSerializer.Deserialize<MoveVN.Domain.Documents.AuditLogDocument>(
            (await fixture.Context.AuditOutboxEvents.SingleAsync()).Payload)!;
        Assert.Equal("Vehicle.Update", log.Action);
        Assert.Equal(1, log.ActorId);
        Assert.Equal("Admin", log.ActorRole);
        Assert.Contains("Original description", log.OldValue);
        Assert.Contains("Admin corrected description", log.NewValue);
        Assert.Contains("Approved", log.NewValue);
    }

    [Fact]
    public async Task Admin_edit_rolls_back_when_audit_fails()
    {
        await using var fixture = new Fixture(relational: true, failAudit: true, asAdmin: true);
        var request = Fixture.ValidAdminRequest();
        request.Description = "Must roll back";
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.AdminService.UpdateVehicleAsync(VehicleId, request));
        fixture.Context.ChangeTracker.Clear();
        Assert.Equal("Original description", (await fixture.Context.Vehicles.SingleAsync()).Description);
        Assert.Empty(fixture.Context.AuditOutboxEvents);
    }

    [Fact]
    public async Task Edit_records_owner_and_before_after_status_in_existing_audit_outbox_and_notifies_moderators()
    {
        await using var fixture = new Fixture();
        fixture.Notifications.BeforeSend = () => Assert.Null(fixture.Context.Database.CurrentTransaction);
        var request = Fixture.ValidRequest();
        request.Description = "New description";

        await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        var log = System.Text.Json.JsonSerializer.Deserialize<MoveVN.Domain.Documents.AuditLogDocument>(
            (await fixture.Context.AuditOutboxEvents.SingleAsync()).Payload)!;
        Assert.Equal("Vehicle.Update", log.Action);
        Assert.Equal("Vehicle", log.EntityType);
        Assert.Equal(VehicleId, log.EntityId);
        Assert.Equal(OwnerId, log.ActorId);
        Assert.Equal("Owner", log.ActorRole);
        Assert.Equal("Vehicle owner", log.ActorName);
        using var before = System.Text.Json.JsonDocument.Parse(log.OldValue!);
        using var after = System.Text.Json.JsonDocument.Parse(log.NewValue!);
        Assert.Equal("Approved", before.RootElement.GetProperty("Status").GetString());
        Assert.Equal("Pending", after.RootElement.GetProperty("Status").GetString());
        Assert.Equal("Original description", before.RootElement.GetProperty("Description").GetString());
        Assert.Equal("New description", after.RootElement.GetProperty("Description").GetString());
        Assert.False(after.RootElement.TryGetProperty("ImageUrls", out _));
        Assert.Equal(3, fixture.Notifications.Sent.Count);
        Assert.All(fixture.Notifications.Sent, n => Assert.Contains("ListingResubmitted", n.DataJson));
    }

    [Fact]
    public async Task Pending_vehicle_edits_are_audited_and_resubmitted_but_identical_retry_is_silent()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Pending;
        await fixture.Context.SaveChangesAsync();
        var initialAuditCount = await fixture.Context.AuditOutboxEvents.CountAsync();
        var request = Fixture.ValidRequest();
        request.Description = "First change";
        await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);
        await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);
        Assert.Equal(3, fixture.Notifications.Sent.Count);
        Assert.Equal(initialAuditCount + 1, await fixture.Context.AuditOutboxEvents.CountAsync());

        request.Description = "Second change";
        await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);
        Assert.Equal(6, fixture.Notifications.Sent.Count);
        Assert.Equal(6, fixture.Notifications.Sent.Select(n => n.DeduplicationKey).Distinct().Count());
        Assert.Equal(initialAuditCount + 2, await fixture.Context.AuditOutboxEvents.CountAsync());
    }

    [Fact]
    public async Task Update_pending_vehicle_odometer_keeps_pending_status()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Pending;
        fixture.Vehicle.ApprovedAt = null;
        fixture.Vehicle.ApprovedBy = null;
        var request = Fixture.ValidRequest();
        request.OdometerKm = 2_000;

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(2_000, response.OdometerKm);
        Assert.Equal(VehicleStatus.Pending, response.Status);
    }

    [Fact]
    public async Task Update_approved_vehicle_deposit_keeps_approval()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.DepositPercent = 30;
        request.SecurityRequiresDeposit = true;
        request.SecurityDepositAmount = 2_000_000m;

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(VehicleStatus.Approved, response.Status);
        Assert.Equal(30, response.DepositPercent);
        Assert.Equal(2_000_000m, response.SecurityDepositAmount);
        Assert.Equal(99, fixture.Vehicle.ApprovedBy);
        Assert.NotNull(fixture.Vehicle.ApprovedAt);
    }

    [Fact]
    public async Task Update_year_reopens_approved_vehicle_for_review()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.Year = 2024;

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(2024, response.Year);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Update_description_reopens_approved_vehicle_for_review()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.Description = "Updated description";

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal("Updated description", response.Description);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Update_address_reopens_approved_vehicle_for_review()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.Address = "100 Le Van Luong";

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal("100 Le Van Luong", response.Address);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Update_area_reopens_approved_vehicle_and_syncs_area()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.AreaId = 5;

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(5, response.AreaId);
        Assert.Equal(new[] { 5 }, fixture.RegionalSync.SyncedAreaIds);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Update_coordinates_reopens_approved_vehicle_for_review()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.Latitude = 10.7m;
        request.Longitude = 106.7m;

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(10.7m, response.Latitude);
        Assert.Equal(106.7m, response.Longitude);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Update_features_reopens_approved_vehicle_for_review()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.FeatureIds = [4];

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Single(response.Features);
        Assert.Equal(4, (await fixture.Context.VehicleFeatureMapping.SingleAsync()).FeatureId);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Update_images_replaces_images_and_reopens_approved_vehicle()
    {
        await using var fixture = new Fixture();
        fixture.Context.VehicleImages.Add(new VehicleImage
        {
            VehicleId = VehicleId, ImageUrl = "https://example.com/old.jpg", IsPrimary = true, SortOrder = 0
        });
        await fixture.Context.SaveChangesAsync();
        var request = Fixture.ValidRequest();
        request.ImageUrls = ["https://example.com/front.jpg", "https://example.com/back.jpg"];
        request.FeaturedImageIndex = 1;

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal("https://example.com/back.jpg", response.FeaturedImage);
        var images = await fixture.Context.VehicleImages.OrderBy(image => image.SortOrder).ToListAsync();
        Assert.Equal(2, images.Count);
        Assert.Equal("https://example.com/front.jpg", images[0].ImageUrl);
        Assert.False(images[0].IsPrimary);
        Assert.True(images[1].IsPrimary);
        AssertReopened(fixture, response);
    }

    [Fact]
    public async Task Omitted_images_keep_existing_images_and_approval()
    {
        await using var fixture = new Fixture();
        fixture.Context.VehicleImages.Add(new VehicleImage
        {
            VehicleId = VehicleId, ImageUrl = "https://example.com/current.jpg", IsPrimary = true, SortOrder = 0
        });
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, Fixture.ValidRequest());

        Assert.Equal(VehicleStatus.Approved, response.Status);
        Assert.Equal("https://example.com/current.jpg", response.FeaturedImage);
        Assert.Single(await fixture.Context.VehicleImages.ToListAsync());
    }

    [Fact]
    public async Task Update_rejected_vehicle_description_keeps_rejection_and_sets_pending()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Rejected;
        fixture.Vehicle.ApprovedAt = null;
        fixture.Vehicle.ApprovedBy = null;
        fixture.Vehicle.RejectionReason = "Poor description";
        var request = Fixture.ValidRequest();
        request.Description = "Updated description";

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.Null(fixture.Vehicle.ApprovedAt);
        Assert.Equal("Poor description", response.RejectionReason);
    }

    [Fact]
    public async Task Update_missing_vehicle_returns_not_found()
    {
        await using var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(999, OwnerId, Fixture.ValidRequest()));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_vehicle_belonging_to_another_owner_returns_not_found()
    {
        await using var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, 21, Fixture.ValidRequest()));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_license_plate_is_rejected()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.LicensePlate = "59X1-99999";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, OwnerId, request));

        Assert.Equal("VEHICLE_9017", exception.ErrorCode.Code);
        Assert.Equal("59X1-12345", fixture.Vehicle.LicensePlate);
    }

    [Fact]
    public async Task Update_surcharge_policy_keeps_approved_status()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.SurchargePolicies =
        [
            new VehicleSurchargePolicyRequest
            {
                FeeType = "Cleaning", Name = "Cleaning fee", CalculationMethod = "Fixed", UnitPrice = 50_000m
            }
        ];

        var response = await fixture.Service.UpdateAsync(VehicleId, OwnerId, request);

        Assert.Equal(VehicleStatus.Approved, response.Status);
        var policy = Assert.Single(response.SurchargePolicies);
        Assert.Equal("Cleaning", policy.FeeType);
        Assert.Equal(50_000m, policy.UnitPrice);
    }

    [Fact]
    public async Task Update_deposit_below_minimum_is_rejected()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.DepositPercent = 19;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, OwnerId, request));

        Assert.Equal("422", exception.ErrorCode.Code);
        Assert.Equal(20, fixture.Vehicle.DepositPercent);
    }

    [Fact]
    public async Task Update_deposit_above_maximum_is_rejected()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.DepositPercent = 51;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, OwnerId, request));

        Assert.Equal("422", exception.ErrorCode.Code);
        Assert.Equal(20, fixture.Vehicle.DepositPercent);
    }

    [Fact]
    public async Task Update_required_security_deposit_with_zero_amount_is_rejected()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.SecurityRequiresDeposit = true;
        request.SecurityDepositAmount = 0;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, OwnerId, request));

        Assert.Equal("422", exception.ErrorCode.Code);
        Assert.False(fixture.Vehicle.SecurityRequiresDeposit);
    }

    [Fact]
    public async Task Update_missing_area_is_rejected()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.AreaId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, OwnerId, request));

        Assert.Equal("PRICE_8502", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Update_missing_feature_is_rejected()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.FeatureIds = [999];

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.UpdateAsync(VehicleId, OwnerId, request));

        Assert.Equal("FEATURE_8401", exception.ErrorCode.Code);
        Assert.Empty(await fixture.Context.VehicleFeatureMapping.ToListAsync());
    }

    private static void AssertReopened(Fixture fixture, VehicleResponse response)
    {
        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.NotNull(fixture.Vehicle.ApprovedAt);
        Assert.Equal(99, fixture.Vehicle.ApprovedBy);
        Assert.Null(fixture.Vehicle.RejectionReason);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly Microsoft.Data.Sqlite.SqliteConnection? _connection;
        public AppDbContext Context { get; }
        public Vehicle Vehicle { get; }
        public FakeRegionalSync RegionalSync { get; } = new();
        public VehicleService Service { get; }
        public MoveVN.Application.Modules.Admin.Services.AdminPostManagementService AdminService { get; }
        public VehicleSubmissionNotifications Notifications { get; } = new();

        public Fixture(bool relational = false, bool failAudit = false, bool asAdmin = false)
        {
            var options = new DbContextOptionsBuilder<AppDbContext>();
            if (relational)
            {
                _connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:;Foreign Keys=True");
                _connection.Open();
                options.UseSqlite(_connection);
            }
            else options.UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning));
            var auditContext = VehicleSubmissionTestData.AuditContext(asAdmin ? "Admin" : "Owner", asAdmin ? 1 : OwnerId);
            Context = new AppDbContext(options.Options, auditContext);
            Context.Database.EnsureCreated();
            VehicleSubmissionTestData.SeedRecipients(Context);
            Context.Set<PricingRegion>().Add(new PricingRegion { Id = 6, Code = "TEST" });
            Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
            Context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
            Context.VehicleFeature.Add(new VehicleFeature { Id = 4, Name = "ABS brake", VehicleType = "Motorbike" });
            Context.Area.Add(new Area { Id = 5, Province = "Ho Chi Minh", District = "District 7", PricingRegionId = 6 });
            Vehicle = new Vehicle
            {
                Id = VehicleId,
                OwnerId = OwnerId,
                BrandId = 1,
                ModelId = 2,
                VehicleType = "Motorbike",
                Year = 2025,
                LicensePlate = "59X1-12345",
                OdometerKm = 1_000,
                Description = "Original description",
                Address = "504 Nguyen Van Linh",
                PricePerDay = 100_000m,
                DepositPercent = 20,
                Status = VehicleStatus.Approved,
                ApprovedAt = DateTime.UtcNow,
                ApprovedBy = 99
            };
            Context.Vehicles.Add(Vehicle);
            Context.VehiclePricing.Add(new VehiclePricing
            {
                VehicleId = VehicleId,
                PricingMode = "Fixed",
                FixedPricePerDay = 100_000m,
                CurrentPricePerDay = 100_000m
            });
            Context.SaveChanges();

            var auditLog = new VehicleSubmissionAudit(new MoveVN.Infrastructure.Services.MongoAuditLogService(Context, null!, auditContext), failAudit);
            AdminService = new MoveVN.Application.Modules.Admin.Services.AdminPostManagementService(
                new VehicleCatalogRepository(Context), new FakePricing(), null!, null!, new NoopEmbedding(),
                auditLog: auditLog, currentUser: new AdminCurrentUser(), unitOfWork: new UnitOfWork(Context));

            Service = new VehicleService(
                new VehicleCatalogRepository(Context),
                new FakePricing(),
                cloudinaryService: null!,
                vehicleRegistrationVerificationService: null!,
                vehicleVerificationLogService: null!,
                uploadAttemptLimiter: null!,
                regionalPriceSync: RegionalSync,
                receiptStore: null!,
                unitOfWork: new UnitOfWork(Context),
                aiVehicleSearchClient: null!,
                translatorClient: null!,
                notifications: Notifications,
                users: new UserRepository(Context, null!),
                auditLog: auditLog);
        }

        public static UpdateVehicleRequest ValidRequest() => new()
        {
            Year = 2025,
            LicensePlate = "59X1-12345",
            OdometerKm = 1_000,
            Description = "Original description",
            Address = "504 Nguyen Van Linh",
            PricePerDay = 100_000m,
            DepositPercent = 20,
            SecurityRequiresDeposit = false,
            SecurityDepositAmount = 0,
            FeatureIds = [],
            ImageUrls = null,
            SurchargePolicies = []
        };

        public static MoveVN.Application.Modules.Admin.DTOs.UpdateAdminVehicleRequest ValidAdminRequest() => new()
        {
            BrandId = 1, ModelId = 2, VehicleType = "Motorbike", Year = 2025,
            LicensePlate = "59X1-12345", OdometerKm = 1_000, Description = "Original description",
            Address = "504 Nguyen Van Linh", PricePerDay = 100_000m, DepositPercent = 20,
            PricingMode = "Fixed", FixedPricePerDay = 100_000m, FeatureIds = [], SurchargePolicies = []
        };

        public async ValueTask DisposeAsync()
        {
            await Context.DisposeAsync();
            if (_connection is not null) await _connection.DisposeAsync();
        }
    }

    private sealed class AdminCurrentUser : MoveVN.Application.Modules.Auth.Interfaces.ICurrentUserContext
    {
        public long? UserId => 1;
    }

    private sealed class NoopEmbedding : MoveVN.Application.Common.Interfaces.IVehicleEmbeddingScheduler
    {
        public void Enqueue(long vehicleId) { }
    }

    private sealed class FakeRegionalSync : IRegionalPriceSyncService
    {
        public List<int> SyncedAreaIds { get; } = [];

        public Task SyncModelAsync(int modelId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SyncRegionAsync(int pricingRegionId, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task SyncAreaAsync(int areaId, CancellationToken cancellationToken = default)
        {
            SyncedAreaIds.Add(areaId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakePricing : IPricingCalculatorService
    {
        public Task<PricingSuggestionResponse> GetSuggestionAsync(
            int modelId,
            int areaId,
            DateOnly? date = null,
            decimal? vacantRate = null,
            CancellationToken cancellationToken = default,
            bool includeDynamic = false)
            => Task.FromResult(new PricingSuggestionResponse { ModelId = modelId, AreaId = areaId, HasSuggestion = false });

        public Task ValidatePricingAsync(
            Vehicle vehicle,
            UpdateVehiclePricingRequest request,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<decimal> CalculateCurrentPriceAsync(
            Vehicle vehicle,
            UpdateVehiclePricingRequest request,
            DateOnly date,
            CancellationToken cancellationToken = default)
            => Task.FromResult(request.FixedPricePerDay ?? 100_000m);
    }
}
