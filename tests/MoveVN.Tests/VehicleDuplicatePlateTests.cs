using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Services;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleDuplicatePlateTests
{
    private const long OwnerId = 20;

    [Fact]
    public async Task Create_vehicle_rejects_plate_that_differs_only_by_separator()
    {
        await using var fixture = new Fixture();
        await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        var request = Fixture.ValidRequest();
        request.LicensePlate = "59X1-123.45";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("VEHICLE_9021", exception.ErrorCode.Code);
        Assert.Single(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_rejects_plate_that_differs_only_by_case()
    {
        await using var fixture = new Fixture();
        await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        var request = Fixture.ValidRequest();
        request.LicensePlate = "59x1-12345";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(OwnerId, request));

        Assert.Equal("VEHICLE_9021", exception.ErrorCode.Code);
        Assert.Single(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Create_vehicle_rejects_plate_registered_by_another_owner()
    {
        await using var fixture = new Fixture();
        await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        var request = Fixture.ValidRequest();
        request.LicensePlate = "59X112345";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.CreateAsync(21, request));

        Assert.Equal("VEHICLE_9021", exception.ErrorCode.Code);
        Assert.Single(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Rejected_vehicle_does_not_block_its_plate()
    {
        await using var fixture = new Fixture();
        var created = await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());
        var vehicle = await fixture.Context.Vehicles.SingleAsync(v => v.Id == created.Id);
        vehicle.Status = VehicleStatus.Rejected;
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.Equal(2, await fixture.Context.Vehicles.CountAsync());
    }

    [Fact]
    public async Task Deleted_vehicle_frees_its_plate()
    {
        await using var fixture = new Fixture();
        var created = await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());
        var vehicle = await fixture.Context.Vehicles.SingleAsync(v => v.Id == created.Id);
        fixture.Context.Vehicles.Remove(vehicle);
        await fixture.Context.SaveChangesAsync();

        var response = await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.Equal(1, await fixture.Context.Vehicles.CountAsync());
    }

    [Fact]
    public async Task Different_plate_is_not_blocked()
    {
        await using var fixture = new Fixture();
        await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        var request = Fixture.ValidRequest();
        request.LicensePlate = "59X1-67890";

        var response = await fixture.Service.CreateAsync(OwnerId, request);

        Assert.Equal(VehicleStatus.Pending, response.Status);
        Assert.Equal(2, await fixture.Context.Vehicles.CountAsync());
    }

    [Fact]
    public async Task Admin_create_vehicle_rejects_duplicated_plate()
    {
        await using var fixture = new Fixture();
        await fixture.Service.CreateAsync(OwnerId, Fixture.ValidRequest());

        var request = Fixture.ValidAdminRequest();
        request.LicensePlate = "59X1-123.45";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.AdminService.CreateVehicleAsync(request, 1));

        Assert.Equal("VEHICLE_9021", exception.ErrorCode.Code);
        Assert.Single(fixture.Context.Vehicles);
    }

    [Fact]
    public async Task Admin_create_vehicle_rejects_plate_owned_by_another_owner()
    {
        await using var fixture = new Fixture();
        await fixture.Service.CreateAsync(20, Fixture.ValidRequest());

        // Make owner 21 exist so the admin flow reaches the duplicate check.
        var otherOwnerRequest = Fixture.ValidRequest();
        otherOwnerRequest.LicensePlate = "59X1-67890";
        await fixture.Service.CreateAsync(21, otherOwnerRequest);

        var request = Fixture.ValidAdminRequest();
        request.OwnerId = 21;
        request.LicensePlate = "59X112345";

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.AdminService.CreateVehicleAsync(request, 1));

        Assert.Equal("VEHICLE_9021", exception.ErrorCode.Code);
        Assert.Equal(2, await fixture.Context.Vehicles.CountAsync());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Context { get; }
        public VehicleService Service { get; }
        public AdminPostManagementService AdminService { get; }

        public Fixture()
        {
            Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning)).Options);

            Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
            Context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
            Context.SaveChanges();

            Service = new VehicleService(
                new VehicleCatalogRepository(Context),
                new FakePricing(),
                cloudinaryService: null!,
                vehicleRegistrationVerificationService: null!,
                vehicleVerificationLogService: null!,
                uploadAttemptLimiter: null!,
                regionalPriceSync: null!,
                receiptStore: null!,
                unitOfWork: new UnitOfWork(Context),
                aiVehicleSearchClient: null!,
                translatorClient: null!);

            AdminService = new AdminPostManagementService(
                new VehicleCatalogRepository(Context),
                new FakePricing(),
                vehicleRegistrationVerificationService: null!,
                vehicleVerificationLogService: null!,
                embeddingScheduler: null!);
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

        public static CreateAdminVehicleRequest ValidAdminRequest() => new()
        {
            OwnerId = OwnerId,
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
            ImageUrls = []
        };

        public ValueTask DisposeAsync() => Context.DisposeAsync();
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
            => Task.FromResult(new PricingSuggestionResponse
            {
                HasSuggestion = true,
                ModelId = modelId,
                AreaId = areaId,
                BasePrice = 100_000m,
                SuggestedMinPrice = 50_000m,
                SuggestedMaxPrice = 200_000m
            });

        public Task ValidatePricingAsync(Vehicle vehicle, UpdateVehiclePricingRequest request, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<decimal> CalculateCurrentPriceAsync(
            Vehicle vehicle,
            UpdateVehiclePricingRequest request,
            DateOnly date,
            CancellationToken cancellationToken = default)
            => Task.FromResult(request.FixedPricePerDay ?? 100_000m);
    }
}
