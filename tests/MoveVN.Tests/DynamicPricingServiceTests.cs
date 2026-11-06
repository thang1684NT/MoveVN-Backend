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
    public async Task Commit_quote_avoids_shared_daily_and_demand_cache_but_persists_quote()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        SeedPricingData(context);
        context.ChangeTracker.Entries<VehiclePricing>().Single().Entity.PricingMode = PricingModes.Auto;
        await context.SaveChangesAsync();
        var cache = new TrackingCache();
        var service = new DynamicPricingService(new VehicleCatalogRepository(context), cache,
            new TrackingAuditSink(), NullLogger<DynamicPricingService>.Instance);
        await service.CreateCommitQuoteAsync(1, DateTime.UtcNow.AddDays(3), DateTime.UtcNow.AddDays(4));
        cache.GetKeys.Should().NotContain(k => k.StartsWith("pricing:v1:daily:") || k.StartsWith("pricing:v1:demand:"));
        cache.SetKeys.Should().Contain(k => k.StartsWith("pricing:v1:quote:"));
    }

    [Fact]
    public async Task Browser_local_time_and_chat_offset_time_use_the_same_Vietnam_pricing_date()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        SeedPricingData(context);
        await context.SaveChangesAsync();
        var service = new DynamicPricingService(new VehicleCatalogRepository(context), new TrackingCache(),
            new TrackingAuditSink(), NullLogger<DynamicPricingService>.Instance);
        var local = new DateTime(2026, 9, 15, 1, 0, 0, DateTimeKind.Unspecified);
        var utc = new DateTimeOffset(local, TimeSpan.FromHours(7)).UtcDateTime;
        var browser = await service.CreateQuoteAsync(1, local, local.AddDays(1), persistQuote: false);
        var chat = await service.CreateQuoteAsync(1, utc, utc.AddDays(1), persistQuote: false);
        browser.StartDateTime.Should().Be(utc);
        browser.TotalDynamicPrice.Should().Be(chat.TotalDynamicPrice);
        browser.DailyPrices.Select(d => d.RentalDate).Should().Equal(new DateOnly(2026, 9, 15));
        chat.DailyPrices.Select(d => d.RentalDate).Should().Equal(browser.DailyPrices.Select(d => d.RentalDate));
    }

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

    [Fact]
    public async Task Fixed_pricing_ignores_rules_demand_and_idle_adjustments()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);
        SeedFixedPricingAdjustmentData(context);
        await context.SaveChangesAsync();

        var service = new DynamicPricingService(
            new VehicleCatalogRepository(context),
            new TrackingCache(),
            new TrackingAuditSink(),
            NullLogger<DynamicPricingService>.Instance);

        var quote = await service.CreateQuoteAsync(
            1,
            new DateTime(2026, 9, 19, 8, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 9, 21, 8, 0, 0, DateTimeKind.Utc),
            persistQuote: false);

        quote.RentalDays.Should().Be(2);
        quote.AverageDailyPrice.Should().Be(500_000m);
        quote.TotalDynamicPrice.Should().Be(1_000_000m);
        quote.DailyPrices.Should().OnlyContain(day =>
            day.FinalDailyPrice == 500_000m
            && day.FinalMultiplier == 1m
            && day.TotalAdjustment == 0m);
    }

    [Fact]
    public async Task Bulk_quotes_match_single_quotes_cent_by_cent()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);
        SeedBulkData(context);
        await context.SaveChangesAsync();

        var start = new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc);
        var end = new DateTime(2026, 9, 17, 8, 0, 0, DateTimeKind.Utc);
        var ids = new List<long> { 1, 2, 3 };

        var bulkService = new DynamicPricingService(
            new VehicleCatalogRepository(context),
            new TrackingCache(),
            new TrackingAuditSink(),
            NullLogger<DynamicPricingService>.Instance);
        var bulk = await bulkService.CreateQuotesBulkAsync(ids, start, end);

        bulk.Keys.Should().BeEquivalentTo(ids);
        foreach (var id in ids)
        {
            var singleService = new DynamicPricingService(
                new VehicleCatalogRepository(context),
                new TrackingCache(),
                new TrackingAuditSink(),
                NullLogger<DynamicPricingService>.Instance);
            var single = await singleService.CreateQuoteAsync(id, start, end, persistQuote: false);
            var combined = bulk[id];
            combined.VehicleId.Should().Be(single.VehicleId);
            combined.TotalDynamicPrice.Should().Be(single.TotalDynamicPrice);
            combined.RentalDays.Should().Be(single.RentalDays);
            combined.AverageDailyPrice.Should().Be(single.AverageDailyPrice);
            combined.StartDateTime.Should().Be(single.StartDateTime);
            combined.EndDateTime.Should().Be(single.EndDateTime);
            combined.DailyPrices.Should().BeEquivalentTo(single.DailyPrices);
        }
    }

    private static void SeedBulkData(AppDbContext context)
    {
        context.Users.Add(new User { Id = 1, Email = "owner@example.com", FullName = "Owner", Status = "Active" });
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Test Brand", VehicleType = "Car" });
        context.VehicleModel.Add(new VehicleModel { Id = 1, BrandId = 1, Name = "Test Model" });
        context.VehicleModel.Add(new VehicleModel { Id = 2, BrandId = 1, Name = "Other Model" });
        context.PricingRegion.Add(new PricingRegion { Id = 1, Code = "TEST", Coefficient = 1m });
        context.Area.Add(new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 });
        context.Area.Add(new Area { Id = 2, Province = "Hà Nội", District = "Ba Đình", PricingRegionId = 1 });
        context.Vehicles.AddRange(
            new Vehicle
            {
                Id = 1, OwnerId = 1, BrandId = 1, ModelId = 1, VehicleType = "Car",
                Year = 2025, LicensePlate = "TEST-1", Address = "Test address", AreaId = 1,
                PricePerDay = 500_000m, Status = VehicleStatus.Approved,
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            },
            new Vehicle
            {
                Id = 2, OwnerId = 1, BrandId = 1, ModelId = 1, VehicleType = "Car",
                Year = 2024, LicensePlate = "TEST-2", Address = "Test address", AreaId = 1,
                PricePerDay = 600_000m, Status = VehicleStatus.Approved,
                CreatedAt = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc),
            },
            new Vehicle
            {
                Id = 3, OwnerId = 1, BrandId = 1, ModelId = 2, VehicleType = "Motorbike",
                Year = 2023, LicensePlate = "TEST-3", Address = "Test address", AreaId = 2,
                PricePerDay = 700_000m, Status = VehicleStatus.Approved,
                CreatedAt = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
            });
        context.VehiclePricing.AddRange(
            new VehiclePricing { Id = 1, VehicleId = 1, PricingMode = PricingModes.Fixed, FixedPricePerDay = 500_000m, CurrentPricePerDay = 500_000m },
            new VehiclePricing { Id = 3, VehicleId = 3, PricingMode = PricingModes.Fixed, FixedPricePerDay = 700_000m, CurrentPricePerDay = 700_000m });
        context.VehicleModelPricing.AddRange(
            new VehicleModelPricing { Id = 1, ModelId = 1, BasePrice = 500_000m, SuggestedMinPrice = 400_000m, SuggestedMaxPrice = 700_000m },
            new VehicleModelPricing { Id = 2, ModelId = 2, BasePrice = 650_000m, SuggestedMinPrice = 500_000m, SuggestedMaxPrice = 800_000m });
        context.PricingRules.Add(new PricingRule
        {
            Id = 1, Name = "September", AdjustmentPercent = 10m,
            StartDate = new DateOnly(2026, 9, 1), EndDate = new DateOnly(2026, 9, 30),
        });
        context.Bookings.AddRange(
            new Booking
            {
                Id = 1, VehicleId = 1,
                StartDate = new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 9, 10, 8, 0, 0, DateTimeKind.Utc),
                Status = "Approved",
            },
            new Booking
            {
                Id = 2, VehicleId = 2,
                StartDate = new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 9, 16, 8, 0, 0, DateTimeKind.Utc),
                Status = "Approved",
            });
    }

    private static void SeedFixedPricingAdjustmentData(AppDbContext context)
    {
        context.Users.Add(new User { Id = 1, Email = "owner@example.com", FullName = "Owner", Status = "Active" });
        context.VehicleBrand.Add(new VehicleBrand { Id = 1, Name = "Test Brand", VehicleType = "Car" });
        context.VehicleModel.Add(new VehicleModel { Id = 1, BrandId = 1, Name = "Test Model" });
        context.PricingRegion.Add(new PricingRegion { Id = 1, Code = "TEST", Coefficient = 1m });
        context.Area.Add(new Area { Id = 1, Province = "Da Nang", District = "Hai Chau", PricingRegionId = 1 });
        context.Vehicles.AddRange(
            new Vehicle
            {
                Id = 1, OwnerId = 1, BrandId = 1, ModelId = 1, VehicleType = "Car",
                Year = 2025, LicensePlate = "FIXED-1", Address = "Test address", AreaId = 1,
                PricePerDay = 500_000m, Status = VehicleStatus.Approved,
                CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            },
            new Vehicle
            {
                Id = 2, OwnerId = 1, BrandId = 1, ModelId = 1, VehicleType = "Car",
                Year = 2025, LicensePlate = "DEMAND-1", Address = "Test address", AreaId = 1,
                PricePerDay = 500_000m, Status = VehicleStatus.Approved,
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
        context.PricingRules.Add(new PricingRule
        {
            Id = 1,
            Name = "Peak rule",
            AdjustmentPercent = 20m,
            StartDate = new DateOnly(2026, 9, 1),
            EndDate = new DateOnly(2026, 9, 30),
        });
        context.Bookings.Add(new Booking
        {
            Id = 1,
            VehicleId = 2,
            StartDate = new DateTime(2026, 9, 19, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 9, 20, 8, 0, 0, DateTimeKind.Utc),
            Status = "Approved",
        });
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
