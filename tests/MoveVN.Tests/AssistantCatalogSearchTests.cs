using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class AssistantCatalogSearchTests
{
    [Theory]
    [InlineData("Mazda 3")]
    [InlineData("MAZDA 3")]
    public async Task Full_car_name_matches_separate_brand_and_model_without_relaxing_visibility_or_type(string keyword)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        db.Users.Add(new User { Id = 10, Status = "Active" });
        db.VehicleBrand.Add(new() { Id = 1, Name = "Mazda", VehicleType = "Car" });
        db.VehicleModel.Add(new() { Id = 1, BrandId = 1, Name = "3" });
        db.Vehicles.AddRange(
            new Vehicle { OwnerId = 10, Id = 1, BrandId = 1, ModelId = 1, VehicleType = "Car", Status = VehicleStatus.Approved },
            new Vehicle { OwnerId = 10, Id = 2, BrandId = 1, ModelId = 1, VehicleType = "Car", Status = VehicleStatus.Hidden },
            new Vehicle { OwnerId = 10, Id = 3, BrandId = 1, ModelId = 1, VehicleType = "Motorbike", Status = VehicleStatus.Approved });
        await db.SaveChangesAsync();
        var result = await new VehicleCatalogRepository(db).GetAvailableVehiclesAsync(
            type: "Car", keyword: keyword, sortBy: null, page: 1, pageSize: 5,
            brandId: null, modelId: null, fuelType: null, seatCount: null, transmission: null,
            bodyType: null, bikeType: null, engineCapacity: null, priceFrom: null, priceTo: null, featureIds: null);
        result.TotalCount.Should().Be(1);
        result.Items.Should().ContainSingle().Which.Id.Should().Be(1);
    }
}
