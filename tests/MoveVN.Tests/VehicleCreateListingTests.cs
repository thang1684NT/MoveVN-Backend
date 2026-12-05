using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleCreateListingTests
{
    private const long OwnerId = 20;

    [Fact]
    public async Task Create_notifies_active_moderators_once_with_their_review_path_after_commit()
    {
        await using var fixture = new Fixture();
        fixture.Notifications.BeforeSend = () => Assert.Null(fixture.Context.Database.CurrentTransaction);

        var vehicle = await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        Assert.Equal(new long[] { 1, 2, 3 }, fixture.Notifications.Sent.Select(n => n.UserId).Order());
        foreach (var notification in fixture.Notifications.Sent)
        {
            Assert.Equal("InApp", notification.Channel);
            Assert.Equal("VehicleListingModeration", notification.Type);
            using var data = System.Text.Json.JsonDocument.Parse(notification.DataJson!);
            Assert.Equal(vehicle.Id, data.RootElement.GetProperty("vehicleId").GetInt64());
            Assert.Equal("ListingSubmitted", data.RootElement.GetProperty("action").GetString());
            var role = notification.UserId == 2 ? "staff" : "admin";
            Assert.Equal($"/{role}/vehicle-listings/{vehicle.Id}", data.RootElement.GetProperty("targetPath").GetString());
        }
    }

    [Fact]
    public async Task Create_vehicle_listing_with_valid_fixed_price_creates_pending_listing_and_pricing()
    {
        await using var fixture = new Fixture();

        var response = await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.Equal(100_000m, response.PricePerDay);
        var vehicle = await fixture.Context.Vehicles.SingleAsync();
        Assert.Equal(OwnerId, vehicle.OwnerId);
        Assert.Equal(VehicleStatus.Pending, vehicle.Status);
        var pricing = await fixture.Context.VehiclePricing.SingleAsync();
        Assert.Equal(PricingModes.Fixed, pricing.PricingMode);
        Assert.Equal(100_000m, pricing.FixedPricePerDay);
        Assert.Equal(100_000m, pricing.CurrentPricePerDay);
    }

    [Fact]
    public async Task Create_vehicle_listing_with_optional_data_persists_images_features_area_variant_and_surcharges()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.VariantId = 3;
        request.AreaId = 5;
        request.FeatureIds = [4];
        request.ImageUrls = ["https://example.com/front.jpg", "https://example.com/back.jpg"];
        request.FeaturedImageIndex = 1;
        request.SecurityRequiresDeposit = true;
        request.SecurityDepositAmount = 1_000_000m;
        request.SurchargePolicies =
        [
            new VehicleSurchargePolicyRequest
            {
                FeeType = "Cleaning",
                Name = "Cleaning fee",
                CalculationMethod = "Fixed",
                UnitPrice = 50_000m
            }
        ];

        var response = await fixture.Service.CreateAsync(OwnerId, request);

        Assert.Equal(3, response.VariantId);
        Assert.Equal(5, response.AreaId);
        Assert.Equal(1_000_000m, response.SecurityDepositAmount);
        Assert.Equal("https://example.com/back.jpg", response.FeaturedImage);
        Assert.Single(response.Features);
        Assert.Single(response.SurchargePolicies);
        var images = await fixture.Context.VehicleImages.OrderBy(image => image.SortOrder).ToListAsync();
        Assert.False(images[0].IsPrimary);
        Assert.True(images[1].IsPrimary);
    }

    [Fact]
    public async Task Create_vehicle_listing_with_auto_pricing_stores_auto_range_and_current_price()
    {
        await using var fixture = new Fixture();
        fixture.Pricing.CurrentPrice = 123_456m;
        var request = Fixture.ValidRequest();
        request.PricingMode = PricingModes.Auto;
        request.FixedPricePerDay = null;
        request.AutoMinPrice = 90_000m;
        request.AutoMaxPrice = 150_000m;

        var response = await fixture.Service.CreateAsync(OwnerId, request);

        Assert.Equal(123_456m, response.PricePerDay);
        var pricing = await fixture.Context.VehiclePricing.SingleAsync();
        Assert.Equal(PricingModes.Auto, pricing.PricingMode);
        Assert.Null(pricing.FixedPricePerDay);
        Assert.Equal(90_000m, pricing.AutoMinPrice);
        Assert.Equal(150_000m, pricing.AutoMaxPrice);
        Assert.Equal(123_456m, pricing.CurrentPricePerDay);
        Assert.NotNull(pricing.LastCalculatedAt);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_legacy_document_url()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.DocumentFileUrl = "https://example.com/cavet.jpg";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("VEHICLE_9014", exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_missing_brand()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.BrandId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("BRAND_8001", exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_inactive_model()
    {
        await using var fixture = new Fixture();
        var model = await fixture.Context.VehicleModel.SingleAsync(model => model.Id == 2);
        model.IsActive = false;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest()));

        Assert.Equal("MODEL_8102", exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_vehicle_type_that_does_not_match_brand()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.VehicleType = "Car";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_missing_or_inactive_area()
    {
        await using var missingAreaFixture = new Fixture();
        var missingArea = Fixture.ValidRequest();
        missingArea.AreaId = 999;

        var missingAreaException = await Assert.ThrowsAsync<AppException>(() => missingAreaFixture.Service.CreateAsync(OwnerId, missingArea));

        await using var inactiveAreaFixture = new Fixture();
        var inactive = await inactiveAreaFixture.Context.Area.SingleAsync(area => area.Id == 5);
        inactive.IsActive = false;
        await inactiveAreaFixture.Context.SaveChangesAsync();
        var inactiveArea = Fixture.ValidRequest();
        inactiveArea.AreaId = 5;

        var inactiveAreaException = await Assert.ThrowsAsync<AppException>(() => inactiveAreaFixture.Service.CreateAsync(OwnerId, inactiveArea));

        Assert.Equal("PRICE_8502", missingAreaException.ErrorCode.Code);
        Assert.Equal("PRICE_8502", inactiveAreaException.ErrorCode.Code);
        Assert.Empty(missingAreaFixture.Context.Vehicles);
        Assert.Empty(inactiveAreaFixture.Context.Vehicles);
    }

    [Theory]
    [InlineData(999, "FEATURE_8401")]
    [InlineData(4, "FEATURE_8401")]
    public async Task Create_vehicle_listing_rejects_invalid_or_duplicated_features(int featureId, string expectedCode)
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.FeatureIds = featureId == 4 ? [4, 4] : [featureId];

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal(expectedCode, exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Theory]
    [InlineData(19, false, 0, "422")]
    [InlineData(51, false, 0, "422")]
    [InlineData(20, true, 0, "422")]
    public async Task Create_vehicle_listing_rejects_invalid_deposit_rules(
        int depositPercent,
        bool securityRequiresDeposit,
        decimal securityDepositAmount,
        string expectedCode)
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.DepositPercent = depositPercent;
        request.SecurityRequiresDeposit = securityRequiresDeposit;
        request.SecurityDepositAmount = securityDepositAmount;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal(expectedCode, exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_invalid_pricing_from_calculator()
    {
        await using var fixture = new Fixture();
        fixture.Pricing.ValidationError = ErrorCode.PRICING_INVALID_RANGE;
        var request = Fixture.ValidRequest();
        request.FixedPricePerDay = 0;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("PRICE_8507", exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_listing_rejects_invalid_surcharge_policy()
    {
        await using var fixture = new Fixture();
        var request = Fixture.ValidRequest();
        request.SurchargePolicies =
        [
            new VehicleSurchargePolicyRequest
            {
                FeeType = "Unknown",
                Name = "Invalid fee",
                CalculationMethod = "Fixed",
                UnitPrice = 10_000m
            }
        ];

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("422", exception.ErrorCode.Code);
        Assert.Empty(fixture.Context.VehicleSurchargePolicies);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Context { get; }
        public FakePricing Pricing { get; } = new();
        public VehicleService Service { get; }
        public VehicleSubmissionNotifications Notifications { get; } = new();

        public Fixture()
        {
            Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options, VehicleSubmissionTestData.AuditContext());

            VehicleSubmissionTestData.SeedRecipients(Context);
            Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
            Context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
            Context.VehicleModelVariant.Add(new VehicleModelVariant
            {
                Id = 3,
                ModelId = 2,
                Name = "ABS",
                VehicleType = "Motorbike"
            });
            Context.VehicleFeature.Add(new VehicleFeature
            {
                Id = 4,
                Name = "ABS brake",
                VehicleType = "Motorbike"
            });
            Context.Area.Add(new Area
            {
                Id = 5,
                Province = "Ho Chi Minh",
                District = "District 7",
                PricingRegionId = 6
            });
            Context.SaveChanges();

            Service = new VehicleService(
                new VehicleCatalogRepository(Context),
                Pricing,
                cloudinaryService: null!,
                vehicleRegistrationVerificationService: null!,
                vehicleVerificationLogService: null!,
                uploadAttemptLimiter: null!,
                regionalPriceSync: null!,
                receiptStore: null!,
                unitOfWork: new UnitOfWork(Context),
                aiVehicleSearchClient: null!,
                translatorClient: null!,
                notifications: Notifications,
                users: new UserRepository(Context, null!),
                auditLog: new MoveVN.Infrastructure.Services.MongoAuditLogService(Context, null!, VehicleSubmissionTestData.AuditContext()));
        }

        public static CreateVehicleRequest ValidRequest() => new()
        {
            BrandId = 1,
            ModelId = 2,
            VehicleType = "Motorbike",
            Year = 2025,
            LicensePlate = "59X1-12345",
            OdometerKm = 1_000,
            Description = "Well maintained vehicle",
            Address = "504 Nguyen Van Linh",
            PricePerDay = 100_000m,
            DepositPercent = 20,
            SecurityRequiresDeposit = false,
            SecurityDepositAmount = 0,
            PricingMode = PricingModes.Fixed,
            FixedPricePerDay = 100_000m,
            FeatureIds = [],
            ImageUrls = [],
            SurchargePolicies = []
        };

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }

    private sealed class FakePricing : IPricingCalculatorService
    {
        public decimal CurrentPrice { get; set; } = 100_000m;
        public ErrorCode? ValidationError { get; set; }

        public Task<PricingSuggestionResponse> GetSuggestionAsync(
            int modelId,
            int areaId,
            DateOnly? date = null,
            decimal? vacantRate = null,
            CancellationToken cancellationToken = default,
            bool includeDynamic = false)
            => Task.FromResult(new PricingSuggestionResponse
            {
                HasSuggestion = true,
                ModelId = modelId,
                AreaId = areaId,
                BasePrice = CurrentPrice,
                SuggestedMinPrice = 50_000m,
                SuggestedMaxPrice = 200_000m
            });

        public Task ValidatePricingAsync(Vehicle vehicle, UpdateVehiclePricingRequest request, CancellationToken cancellationToken = default)
        {
            if (ValidationError is not null)
                throw new AppException(ValidationError);

            return Task.CompletedTask;
        }

        public Task<decimal> CalculateCurrentPriceAsync(
            Vehicle vehicle,
            UpdateVehiclePricingRequest request,
            DateOnly date,
            CancellationToken cancellationToken = default)
            => Task.FromResult(CurrentPrice);
    }
}
