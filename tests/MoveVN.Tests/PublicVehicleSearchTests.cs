using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class PublicVehicleSearchTests
{
    [Fact]
    public async Task Search_normalizes_local_input_and_keeps_the_selected_area_filter()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Area.AddRange(
            new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 },
            new Area { Id = 2, Province = "Hà Nội", District = "Ba Đình", PricingRegionId = 1 });
        context.Vehicles.AddRange(
            CreateVehicle(1, 1),
            CreateVehicle(2, 2));
        await context.SaveChangesAsync();

        var pricing = new CapturingDynamicPricingService();
        var service = new PublicVehicleService(
            new VehicleCatalogRepository(context),
            userRepository: null!,
            pricing);
        var start = new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Unspecified);
        var end = start.AddDays(1);

        var result = await service.GetAvailableVehiclesAsync(
            type: null,
            keyword: null,
            sortBy: null,
            page: 1,
            pageSize: 20,
            brandId: null,
            modelId: null,
            fuelType: null,
            seatCount: null,
            transmission: null,
            bodyType: null,
            bikeType: null,
            engineCapacity: null,
            searchStartDate: start,
            searchEndDate: end,
            province: "Đà Nẵng",
            district: "Hải Châu");

        result.Items.Should().ContainSingle(item => item.Id == 1);
        pricing.QuotedVehicleIds.Should().Equal(1);
        pricing.StartDateTime.Kind.Should().Be(DateTimeKind.Utc);
        pricing.EndDateTime.Kind.Should().Be(DateTimeKind.Utc);
        pricing.StartDateTime.Should().Be(DateTime.SpecifyKind(start, DateTimeKind.Utc));
        pricing.EndDateTime.Should().Be(DateTime.SpecifyKind(end, DateTimeKind.Utc));
    }

    private static Vehicle CreateVehicle(long id, int areaId) => new()
    {
        Id = id,
        OwnerId = 1,
        BrandId = 1,
        ModelId = 1,
        VehicleType = "Car",
        Year = 2025,
        LicensePlate = $"TEST-{id}",
        Address = "Test address",
        AreaId = areaId,
        PricePerDay = 500_000m,
        Status = VehicleStatus.Approved,
        CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    private sealed class CapturingDynamicPricingService : IDynamicPricingService
    {
        public List<long> QuotedVehicleIds { get; } = [];
        public DateTime StartDateTime { get; private set; }
        public DateTime EndDateTime { get; private set; }

        public Task<PricingQuoteResponse> CreateQuoteAsync(
            long vehicleId,
            DateTime startDateTime,
            DateTime endDateTime,
            bool persistQuote = true,
            CancellationToken cancellationToken = default)
        {
            QuotedVehicleIds.Add(vehicleId);
            StartDateTime = startDateTime;
            EndDateTime = endDateTime;
            return Task.FromResult(new PricingQuoteResponse
            {
                VehicleId = vehicleId,
                StartDateTime = startDateTime,
                EndDateTime = endDateTime,
                TotalDynamicPrice = 500_000m,
                RentalDays = 1,
                AverageDailyPrice = 500_000m,
            });
        }

        public Task<PricingQuoteResponse?> GetQuoteAsync(string quoteId, CancellationToken cancellationToken = default)
            => Task.FromResult<PricingQuoteResponse?>(null);

        public Task InvalidateAsync(
            long vehicleId,
            int? areaId,
            string vehicleType,
            DateTime startDateTime,
            DateTime endDateTime,
            CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
