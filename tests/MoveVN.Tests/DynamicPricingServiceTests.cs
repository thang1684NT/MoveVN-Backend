using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Services;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class DynamicPricingServiceTests
{
    [Fact]
    public async Task Search_preview_avoids_daily_cache_and_calculation_audit_io()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);
        SeedPricingData(context);
        await context.SaveChangesAsync();

        var cache = new TrackingCache();
        var audit = new TrackingAuditSink();
        var service = new DynamicPricingService(
            new VehicleCatalogRepository(context),
            cache,
            audit,
            NullLogger<DynamicPricingService>.Instance);

        var quote = await service.CreateQuoteAsync(
            1,
            new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 16, 8, 0, 0, DateTimeKind.Utc),
            persistQuote: false);

        quote.VehicleId.Should().Be(1);
        quote.TotalDynamicPrice.Should().BeGreaterThan(0);
        cache.GetKeys.Should().NotContain(key => key.StartsWith("pricing:v1:daily:", StringComparison.Ordinal));
        cache.SetKeys.Should().NotContain(key => key.StartsWith("pricing:v1:daily:", StringComparison.Ordinal));
        cache.SetKeys.Should().NotContain(key => key.StartsWith("pricing:v1:quote:", StringComparison.Ordinal));
        audit.CalculationLogWrites.Should().Be(0);
    }

    private static void SeedPricingData(AppDbContext context)
    {
        context.Users.Add(new User { Id = 1, Email = "owner@example.com", FullName = "Owner", Status = "Active" });
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Test Brand", VehicleType = "Car" });
        context.VehicleModel.Add(new VehicleModel { Id = 1, BrandId = 1, Name = "Test Model" });
        context.PricingRegion.Add(new PricingRegion { Id = 1, Code = "TEST", Coefficient = 1m });
        context.Area.Add(new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 });
        context.Vehicles.Add(new Vehicle
        {
            Id = 1,
            OwnerId = 1,
            BrandId = 1,
            ModelId = 1,
            VehicleType = "Car",
            Year = 2025,
            LicensePlate = "TEST-1",
            Address = "Test address",
            AreaId = 1,
            PricePerDay = 500_000m,
            Status = VehicleStatus.Approved,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        context.VehiclePricing.Add(new VehiclePricing
        {
            Id = 1,
            VehicleId = 1,
            PricingMode = PricingModes.Fixed,
            FixedPricePerDay = 500_000m,
            CurrentPricePerDay = 500_000m,
        });
        context.VehicleModelPricing.Add(new VehicleModelPricing
        {
            Id = 1,
            ModelId = 1,
            BasePrice = 500_000m,
            SuggestedMinPrice = 400_000m,
            SuggestedMaxPrice = 700_000m,
        });
    }

    private sealed class TrackingCache : IDynamicPricingCache
    {
        public List<string> GetKeys { get; } = [];
        public List<string> SetKeys { get; } = [];

        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class
        {
            GetKeys.Add(key);
            return Task.FromResult<T?>(null);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default) where T : class
        {
            SetKeys.Add(key);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class TrackingAuditSink : IDynamicPricingAuditSink
    {
        public int CalculationLogWrites { get; private set; }

        public Task WriteDemandSnapshotAsync(
            int areaId,
            string vehicleType,
            DateOnly rentalDate,
            int bookedVehicleCount,
            int totalEligibleVehicleCount,
            decimal demandRate,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task WriteCalculationLogAsync(
            PricingQuoteResponse quote,
            int areaId,
            string vehicleType,
            long? bookingId = null,
            CancellationToken cancellationToken = default)
        {
            CalculationLogWrites++;
            return Task.CompletedTask;
        }
    }
}
