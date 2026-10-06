using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.VehicleBrands.Services;
using MoveVN.Application.Modules.VehicleModels.Services;
using MoveVN.Application.Modules.VehicleModelVariants.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

internal sealed class VehicleCatalogFixture : IAsyncDisposable
{
    public AppDbContext Context { get; }
    public VehicleBrandService Brands { get; }
    public VehicleModelService Models { get; }
    public VehicleModelVariantService Variants { get; }
    public List<long> EnqueuedVehicleIds { get; } = [];

    public VehicleCatalogFixture()
    {
        Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        Context.VehicleBrand.AddRange(
            new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" },
            new VehicleBrand { Id = 2, Name = "Toyota", VehicleType = "Car" });
        Context.VehicleModel.AddRange(
            new VehicleModel { Id = 10, BrandId = 1, Name = "Winner X" },
            new VehicleModel { Id = 11, BrandId = 2, Name = "Vios" });
        Context.VehicleModelVariant.Add(new VehicleModelVariant
        {
            Id = 20,
            ModelId = 10,
            Name = "ABS",
            VehicleType = "Motorbike"
        });
        Context.DriverLicenseClasses.Add(new DriverLicenseClass
        {
            Id = 7,
            Code = "A1",
            DisplayName = "A1",
            SystemVersion = "2025"
        });
        Context.SaveChanges();

        var repository = new VehicleCatalogRepository(Context);
        Brands = new VehicleBrandService(repository);
        Models = new VehicleModelService(repository);
        Variants = new VehicleModelVariantService(repository, new RecordingEmbeddingScheduler(EnqueuedVehicleIds));
    }

    public ValueTask DisposeAsync() => Context.DisposeAsync();

    private sealed class RecordingEmbeddingScheduler(List<long> vehicleIds) : IVehicleEmbeddingScheduler
    {
        public void Enqueue(long vehicleId) => vehicleIds.Add(vehicleId);
    }
}
