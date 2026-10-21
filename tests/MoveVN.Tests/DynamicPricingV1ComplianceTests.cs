using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Services;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class DynamicPricingV1ComplianceTests
{
    [Fact]
    public async Task Regional_price_sync_recomputes_auto_min_max_from_model_and_region_coefficient()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        SeedAutoVehicle(context, coefficient: 1.2m, suggestedMin: 100_000m, basePrice: 200_000m, suggestedMax: 300_000m);
        await context.SaveChangesAsync();

        var cache = new RecordingCache();
        var service = new RegionalPriceSyncService(new VehicleCatalogRepository(context), cache);

        await service.SyncModelAsync(1);

        var pricing = await context.VehiclePricing.SingleAsync();
        pricing.AutoMinPrice.Should().Be(120_000m);
        pricing.AutoMaxPrice.Should().Be(360_000m);
        pricing.CurrentPricePerDay.Should().Be(240_000m);
        cache.RemovedPrefixes.Should().Contain("pricing:v1:daily:");
        cache.RemovedPrefixes.Should().Contain("pricing:v1:quote:");
    }

    [Fact]
    public async Task Holiday_rule_applies_configured_date_adjustment()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        SeedAutoVehicle(context, coefficient: 1m, suggestedMin: 400_000m, basePrice: 500_000m, suggestedMax: 700_000m);
        context.PricingRules.Add(new PricingRule
        {
            Id = 1,
            Name = "Holiday",
            Category = PricingRuleCategories.Holiday,
            AdjustmentPercent = 10m,
            StartDate = new DateOnly(2026, 9, 15),
            EndDate = new DateOnly(2026, 9, 15),
            IsActive = true
        });
        await context.SaveChangesAsync();

        var service = new DynamicPricingService(
            new VehicleCatalogRepository(context),
            new NullCache(),
            new NullAuditSink(),
            NullLogger<DynamicPricingService>.Instance);

        var quote = await service.CreateQuoteAsync(
            1,
            new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 16, 8, 0, 0, DateTimeKind.Utc),
            persistQuote: false);

        quote.DailyPrices.Should().ContainSingle();
        quote.DailyPrices[0].DateAdjustment.Should().Be(0.10m);
    }

    [Fact]
    public async Task Weekend_without_rule_applies_five_percent_date_adjustment()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        SeedAutoVehicle(context, coefficient: 1m, suggestedMin: 400_000m, basePrice: 500_000m, suggestedMax: 700_000m);
        await context.SaveChangesAsync();

        var service = new DynamicPricingService(
            new VehicleCatalogRepository(context),
            new NullCache(),
            new NullAuditSink(),
            NullLogger<DynamicPricingService>.Instance);

        // 2026-09-19 is a Saturday.
        var quote = await service.CreateQuoteAsync(
            1,
            new DateTime(2026, 9, 19, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 20, 8, 0, 0, DateTimeKind.Utc),
            persistQuote: false);

        quote.DailyPrices[0].DateAdjustment.Should().Be(0.05m);
    }

    [Fact]
    public async Task Auto_pricing_validation_requires_min_max_inside_regional_range()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        SeedAutoVehicle(context, coefficient: 1m, suggestedMin: 400_000m, basePrice: 500_000m, suggestedMax: 700_000m);
        await context.SaveChangesAsync();

        var vehicle = await context.Vehicles.Include(v => v.Pricing).FirstAsync();
        var calculator = new PricingCalculatorService(new VehicleCatalogRepository(context));

        var invalidMin = new UpdateVehiclePricingRequest
        {
            PricingMode = PricingModes.Auto,
            AutoMinPrice = 300_000m,
            AutoMaxPrice = 600_000m
        };

        await FluentActions.Awaiting(() => calculator.ValidatePricingAsync(vehicle, invalidMin))
            .Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task Fixed_pricing_validation_requires_price_inside_regional_range()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        SeedAutoVehicle(context, coefficient: 1m, suggestedMin: 400_000m, basePrice: 500_000m, suggestedMax: 700_000m);
        await context.SaveChangesAsync();

        var vehicle = await context.Vehicles.Include(v => v.Pricing).FirstAsync();
        var calculator = new PricingCalculatorService(new VehicleCatalogRepository(context));

        var invalidFixed = new UpdateVehiclePricingRequest
        {
            PricingMode = PricingModes.Fixed,
            FixedPricePerDay = 900_000m
        };

        await FluentActions.Awaiting(() => calculator.ValidatePricingAsync(vehicle, invalidFixed))
            .Should().ThrowAsync<AppException>();
    }

    private static void SeedAutoVehicle(
        AppDbContext context,
        decimal coefficient,
        decimal suggestedMin,
        decimal basePrice,
        decimal suggestedMax)
    {
        context.Users.Add(new User { Id = 1, Email = "owner@example.com", FullName = "Owner", Status = "Active" });
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Test Brand", VehicleType = "Car" });
        context.VehicleModel.Add(new VehicleModel { Id = 1, BrandId = 1, Name = "Test Model" });
        context.PricingRegion.Add(new PricingRegion { Id = 1, Code = "TEST", Coefficient = coefficient });
        context.Area.Add(new Area { Id = 1, Province = "Test", District = "Test", PricingRegionId = 1 });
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
            PricePerDay = basePrice,
            Status = VehicleStatus.Approved,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        context.VehiclePricing.Add(new VehiclePricing
        {
            Id = 1,
            VehicleId = 1,
            PricingMode = PricingModes.Auto,
            AutoMinPrice = suggestedMin,
            AutoMaxPrice = suggestedMax,
            CurrentPricePerDay = basePrice
        });
        context.VehicleModelPricing.Add(new VehicleModelPricing
        {
            Id = 1,
            ModelId = 1,
            BasePrice = basePrice,
            SuggestedMinPrice = suggestedMin,
            SuggestedMaxPrice = suggestedMax
        });
    }

    private sealed class NullCache : IDynamicPricingCache
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken cancellationToken = default) where T : class
            => Task.FromResult<T?>(null);

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken cancellationToken = default) where T : class
            => Task.CompletedTask;

        public Task RemoveAsync(IEnumerable<string> keys, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task RemoveByPrefixAsync(string prefix, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class NullAuditSink : IDynamicPricingAuditSink
    {
        public Task WriteDemandSnapshotAsync(int areaId, string vehicleType, DateOnly rentalDate, int bookedVehicleCount, int totalEligibleVehicleCount, decimal demandRate, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task WriteCalculationLogAsync(PricingQuoteResponse quote, int areaId, string vehicleType, long? bookingId = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }

    private sealed class RecordingCache : IDynamicPricingCache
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
}
