using AutoMapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Mappings;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.PricingRules.Services;
using MoveVN.Application.Modules.VehiclePricings.Services;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

internal sealed class RentalPricingTestFixture : IAsyncDisposable
{
    public AppDbContext Context { get; }
    public VehiclePricingService VehiclePricing { get; }
    public BlockedDateService BlockedDates { get; }
    public PricingRuleService PricingRules { get; }
    public RecordingPricingCache Cache { get; } = new();
    public RecordingDynamicPricingService DynamicPricing { get; } = new();

    public RentalPricingTestFixture()
    {
        Context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        Context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Honda", VehicleType = "Motorbike" });
        Context.VehicleModel.Add(new VehicleModel { Id = 10, BrandId = 1, Name = "Winner X" });
        Context.PricingRegion.Add(new PricingRegion { Id = 2, Code = "HCM", Coefficient = 1m });
        Context.Area.Add(new Area { Id = 5, Province = "Ho Chi Minh", District = "District 1", PricingRegionId = 2 });
        Context.VehicleModelPricing.Add(new VehicleModelPricing
        {
            Id = 3, ModelId = 10, BasePrice = 150_000m,
            SuggestedMinPrice = 100_000m, SuggestedMaxPrice = 200_000m
        });
        Context.Vehicles.Add(new Vehicle
        {
            Id = 8, OwnerId = 20, BrandId = 1, ModelId = 10,
            VehicleType = "Motorbike", Year = 2025, LicensePlate = "59A1-12345",
            Address = "District 1", AreaId = 5, PricePerDay = 150_000m,
            Status = VehicleStatus.Approved
        });
        Context.SaveChanges();

        var repository = new VehicleCatalogRepository(Context);
        VehiclePricing = new VehiclePricingService(repository, new PricingCalculatorService(repository), Cache);
        var mapper = new MapperConfiguration(
            config => config.AddProfile<MappingProfile>(), NullLoggerFactory.Instance).CreateMapper();
        BlockedDates = new BlockedDateService(repository, mapper, DynamicPricing);
        PricingRules = new PricingRuleService(repository, Cache);
    }

    public ValueTask DisposeAsync() => Context.DisposeAsync();
}

internal sealed class RecordingPricingCache : IDynamicPricingCache
{
    public List<string> RemovedPrefixes { get; } = [];

    public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class
        => Task.FromResult<T?>(null);

    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default) where T : class
        => Task.CompletedTask;

    public Task RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
    {
        RemovedPrefixes.Add(prefix);
        return Task.CompletedTask;
    }
}

internal sealed class RecordingDynamicPricingService : IDynamicPricingService
{
    public List<(long VehicleId, int? AreaId, string VehicleType, DateTime Start, DateTime End)> Invalidations { get; } = [];

    public Task<PricingQuoteResponse> CreateQuoteAsync(
        long vehicleId, DateTime startDateTime, DateTime endDateTime,
        bool persistQuote = true, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(
        IReadOnlyCollection<long> vehicleIds, DateTime startDateTime,
        DateTime endDateTime, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();

    public Task InvalidateAsync(
        long vehicleId, int? areaId, string vehicleType,
        DateTime startDateTime, DateTime endDateTime,
        CancellationToken cancellationToken = default)
    {
        Invalidations.Add((vehicleId, areaId, vehicleType, startDateTime, endDateTime));
        return Task.CompletedTask;
    }
}
