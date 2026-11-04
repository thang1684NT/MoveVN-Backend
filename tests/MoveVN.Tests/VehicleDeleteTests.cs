using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class VehicleDeleteTests
{
    private const long VehicleId = 10;
    private const long OwnerId = 20;

    [Fact]
    public async Task Hidden_vehicle_without_bookings_can_be_deleted()
    {
        await using var fixture = new Fixture();

        await fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId);

        Assert.Empty(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Pending_vehicle_without_bookings_can_be_deleted()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Pending;
        await fixture.Context.SaveChangesAsync();

        await fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId);

        Assert.Empty(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Rejected_vehicle_without_bookings_can_be_deleted()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Rejected;
        await fixture.Context.SaveChangesAsync();

        await fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId);

        Assert.Empty(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Approved_vehicle_must_be_hidden_before_deletion()
    {
        await using var fixture = new Fixture();
        fixture.Vehicle.Status = VehicleStatus.Approved;
        await fixture.Context.SaveChangesAsync();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId));

        Assert.Equal("VEHICLE_9011", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Future_confirmed_booking_prevents_vehicle_deletion()
    {
        await using var fixture = new Fixture();
        await fixture.AddBookingAsync("Confirmed", DateTime.UtcNow.AddDays(2));

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId));

        Assert.Equal("VEHICLE_9010", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Future_cancelled_booking_does_not_block_vehicle_deletion()
    {
        await using var fixture = new Fixture();
        await fixture.AddBookingAsync("Cancelled", DateTime.UtcNow.AddDays(2));

        await fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId);

        Assert.Empty(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Future_rejected_booking_does_not_block_vehicle_deletion()
    {
        await using var fixture = new Fixture();
        await fixture.AddBookingAsync("Rejected", DateTime.UtcNow.AddDays(2));

        await fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId);

        Assert.Empty(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Ended_confirmed_booking_does_not_block_vehicle_deletion()
    {
        await using var fixture = new Fixture();
        await fixture.AddBookingAsync("Confirmed", DateTime.UtcNow.AddDays(-1));

        await fixture.Service.DeleteVehicleAsync(VehicleId, OwnerId);

        Assert.Empty(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Missing_vehicle_cannot_be_deleted()
    {
        await using var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.DeleteVehicleAsync(999, OwnerId));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.Vehicles.ToListAsync());
    }

    [Fact]
    public async Task Another_owner_cannot_delete_vehicle()
    {
        await using var fixture = new Fixture();

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.Service.DeleteVehicleAsync(VehicleId, 21));

        Assert.Equal("VEHICLE_9001", exception.ErrorCode.Code);
        Assert.Single(await fixture.Context.Vehicles.ToListAsync());
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public AppDbContext Context { get; }
        public Vehicle Vehicle { get; }
        public VehicleService Service { get; }

        public Fixture()
        {
            Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
            Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
            Context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Winner X" });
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
                Status = VehicleStatus.Hidden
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
                regionalPriceSync: null!,
                receiptStore: null!,
                unitOfWork: null!,
                aiVehicleSearchClient: null!,
                translatorClient: null!);
        }

        public async Task AddBookingAsync(string status, DateTime endDate)
        {
            Context.Bookings.Add(new Booking
            {
                Id = 30,
                BookingCode = "BOOK-30",
                CustomerId = 40,
                VehicleId = VehicleId,
                OwnerId = OwnerId,
                StartDate = endDate.AddDays(-1),
                EndDate = endDate,
                TotalDays = 1,
                Status = status
            });
            await Context.SaveChangesAsync();
        }

        public ValueTask DisposeAsync() => Context.DisposeAsync();
    }
}
