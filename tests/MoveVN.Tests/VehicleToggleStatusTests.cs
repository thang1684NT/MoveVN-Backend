using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleToggleStatusTests
{
    private const long VehicleId = 10;
    private const long OwnerId = 20;

    [Fact]
    public async Task Approved_vehicle_becomes_hidden()
    {
        await using var fixture = new Fixture();

        await fixture.Service.ToggleStatusAsync(VehicleId, OwnerId);

        Assert.Equal(VehicleStatus.Hidden, (await fixture.Context.Vehicles.SingleAsync()).Status);
        Assert.Empty(fixture.Sync.SyncedAreaIds);
    }

    [Fact]
    public async Task Owner_hiding_vehicle_notifies_paid_customer_without_refund_message()
    {
        var notifications = new VehicleEmbeddingFlowTests.RecordingNotificationService();
        await using var fixture = new Fixture(notifications);
        fixture.Context.Bookings.Add(new Booking
        {
            Id = 11, VehicleId = VehicleId, OwnerId = OwnerId, CustomerId = 21, BookingCode = "BK-PAID",
            StartDate = DateTime.UtcNow.AddDays(1), Status = "DepositPaid"
        });
        await fixture.Context.SaveChangesAsync();

        await fixture.Service.ToggleStatusAsync(VehicleId, OwnerId);

        var notice = Assert.Single(notifications.Requests);
        Assert.Equal(21, notice.UserId);
        Assert.Contains("vẫn có thể xem và thực hiện đơn", notice.Body);
        Assert.DoesNotContain("hoàn", notice.Body);
        Assert.Equal("DepositPaid", (await fixture.Context.Bookings.SingleAsync()).Status);
    }

    [Fact]
    public async Task Hidden_vehicle_becomes_approved_and_syncs_its_area()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Hidden;
        fixture.Vehicle.AreaId = 5;
        await fixture.Context.SaveChangesAsync();

        await fixture.Service.ToggleStatusAsync(VehicleId, OwnerId);

        Assert.Equal(VehicleStatus.Approved, (await fixture.Context.Vehicles.SingleAsync()).Status);
        Assert.Equal(new[] { 5 }, fixture.Sync.SyncedAreaIds);
    }

    [Fact]
    public async Task Pending_vehicle_cannot_toggle_status()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Pending;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.ToggleStatusAsync(VehicleId, OwnerId));

        Assert.Equal("VEHICLE_9002", exception.ErrorCode.Code);
        Assert.Equal(VehicleStatus.Pending, fixture.Vehicle.Status);
    }

    [Fact]
    public async Task Rejected_vehicle_cannot_toggle_status()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Rejected;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.ToggleStatusAsync(VehicleId, OwnerId));

        Assert.Equal("VEHICLE_9002", exception.ErrorCode.Code);
        Assert.Equal(VehicleStatus.Rejected, fixture.Vehicle.Status);
    }

    [Fact]
    public async Task Missing_vehicle_cannot_toggle_status()
    {
        await using var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.ToggleStatusAsync(999, OwnerId));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
        Assert.Equal(VehicleStatus.Approved, fixture.Vehicle.Status);
    }

    [Fact]
    public async Task Another_owner_cannot_toggle_vehicle_status()
    {
        await using var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.ToggleStatusAsync(VehicleId, 21));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
        Assert.Equal(VehicleStatus.Approved, fixture.Vehicle.Status);
    }

    [Fact]
    public async Task Owner_cannot_reactivate_vehicle_held_for_a_violation()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Hidden;
        fixture.Vehicle.ModerationHoldReportId = Guid.NewGuid();
        await fixture.Context.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => fixture.Service.ToggleStatusAsync(VehicleId, OwnerId));
        Assert.Equal(VehicleStatus.Hidden, fixture.Vehicle.Status);
        Assert.Empty(fixture.Sync.SyncedAreaIds);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Context { get; }
        public Vehicle Vehicle { get; }
        public FakeRegionalSync Sync { get; } = new();
        public VehicleService Service { get; }

        public Fixture(MoveVN.Application.Modules.Notifications.Interfaces.INotificationService? notifications = null)
        {
            Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
            Context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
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
                Address = "504 Nguyen Van Linh",
                Status = VehicleStatus.Approved
            };
            Context.Vehicles.Add(Vehicle);
            Context.SaveChanges();

            Service = new VehicleService(
                new VehicleCatalogRepository(Context),
                pricingCalculator: null!,
                cloudinaryService: null!,
                vehicleRegistrationVerificationService: null!,
                vehicleVerificationLogService: null!,
                uploadAttemptLimiter: null!,
                regionalPriceSync: Sync,
                receiptStore: null!,
                unitOfWork: null!,
                aiVehicleSearchClient: null!,
                translatorClient: null!, notifications: notifications);
        }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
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
}
