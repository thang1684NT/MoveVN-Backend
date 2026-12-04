using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class PublicVehicleSearchTests
{
    [Fact]
    public async Task Catalog_and_vector_search_receive_the_same_normalized_constraints()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Area.Add(new() { Id = 1, Province = "Thành phố Hồ Chí Minh", District = "Quận 1" });
        context.VehicleModelVariant.Add(new() { Id = 1, ModelId = 1, SeatCount = 5, FuelType = "Gasoline", Transmission = "CVT", BodyType = "SUV" });
        var car = CreateVehicle(1, 1); car.VariantId = 1;
        context.Vehicles.Add(car);
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();
        var ai = new FakeAiVehicleSearchClient();
        var service = new PublicVehicleService(new VehicleCatalogRepository(context), null!,
            new CapturingDynamicPricingService(), ai, NullLogger<PublicVehicleService>.Instance);
        var response = await service.SearchWithAiAsync(new() { Query = "comfortable family car", FiltersAreAuthoritative = true,
            CurrentFilters = new() { Type = "ô tô", FuelType = "xăng", Transmission = "số tự động", BodyType = "suv", SeatCount = "5 chỗ", Province = "HCM", District = "Quận 1" } });
        response.Result.Items.Should().ContainSingle(x => x.Id == 1);
        response.AppliedFilters.FuelType.Should().Be("Gasoline");
        response.AppliedFilters.Transmission.Should().Be("Automatic,CVT,DCT");
        var ranked = ai.LastSearch!.Parsed!.Filters;
        ranked["fuel_type"].GetString().Should().Be(response.AppliedFilters.FuelType);
        ranked["transmission"].GetString().Should().Be(response.AppliedFilters.Transmission);
        ranked["seat_count"].GetInt32().Should().Be(5);
        ranked["body_type"].GetString().Should().Be("SUV");
        response.RelaxedFilters.Should().BeEmpty();
    }

    [Theory]
    [InlineData("2026-12-03", "2026-12-03T01:00:00Z")]
    [InlineData("2026-12-03T14:30:00+07:00", "2026-12-03T07:30:00Z")]
    public async Task Parsed_dates_respect_Vietnam_wall_time_and_explicit_offsets(string raw, string expected)
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Vehicles.Add(CreateVehicle(1, 1));
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();
        var ai = new FakeAiVehicleSearchClient { Parsed = new() { SemanticQuery = "car", Filters = new() {
            ["startDate"] = System.Text.Json.JsonSerializer.SerializeToElement(raw) } } };
        var service = new PublicVehicleService(new VehicleCatalogRepository(context), null!,
            new CapturingDynamicPricingService(), ai, NullLogger<PublicVehicleService>.Instance);
        var response = await service.SearchWithAiAsync(new() { Query = "car", CurrentFilters = new() { Type = "Car" } });
        response.AppliedFilters.StartDate.Should().Be(DateTimeOffset.Parse(expected).UtcDateTime);
        response.AppliedFilters.EndDate.Should().BeNull();
        response.Result.Items.Should().ContainSingle();
    }

    [Theory]
    [InlineData("electric", "Electric", 1)]
    [InlineData(" ELECTRIC ", "Electric", 1)]
    [InlineData("điện", "Electric", 1)]
    [InlineData("gasoline", "Gasoline", 2)]
    [InlineData("petrol", "Gasoline", 2)]
    [InlineData("xăng", "Gasoline", 2)]
    [InlineData("plug-in hybrid", "Plug-in Hybrid", 4)]
    [InlineData("PHEV", "Plug-in Hybrid", 4)]
    public async Task Authoritative_chat_filters_match_catalog_fuel_values_without_relaxing_seats(
        string requestedFuel, string canonicalFuel, long expectedId)
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.VehicleModelVariant.AddRange(
            new VehicleModelVariant { Id = 1, ModelId = 1, SeatCount = 5, FuelType = "Electric" },
            new VehicleModelVariant { Id = 2, ModelId = 1, SeatCount = 5, FuelType = "Gasoline" },
            new VehicleModelVariant { Id = 3, ModelId = 1, SeatCount = 7, FuelType = "Electric" },
            new VehicleModelVariant { Id = 4, ModelId = 1, SeatCount = 5, FuelType = "Plug-in Hybrid" });
        for (var id = 1; id <= 4; id++)
        {
            var vehicle = CreateVehicle(id, 1);
            vehicle.VariantId = id;
            context.Vehicles.Add(vehicle);
        }
        var hidden = CreateVehicle(5, 1);
        hidden.VariantId = 1;
        hidden.Status = VehicleStatus.Hidden;
        context.Vehicles.Add(hidden);
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();
        var service = new PublicVehicleService(new VehicleCatalogRepository(context), null!,
            new CapturingDynamicPricingService(), new FakeAiVehicleSearchClient(), NullLogger<PublicVehicleService>.Instance);

        var result = await service.SearchWithAiAsync(new() { Query = "5 seats", FiltersAreAuthoritative = true,
            CurrentFilters = new() { Type = "Car", SeatCount = "5", FuelType = requestedFuel } });

        result.AppliedFilters.FuelType.Should().Be(canonicalFuel);
        result.AppliedFilters.SeatCount.Should().Be("5");
        result.Result.Items.Should().ContainSingle().Which.Id.Should().Be(expectedId);
        result.AppliedFilters.StartDate.Should().BeNull();
        result.AppliedFilters.EndDate.Should().BeNull();
        result.RelaxedFilters.Should().BeEmpty();
    }

    [Fact]
    public async Task Chatbot_Da_Nang_and_calendar_Da_Nang_return_identical_cars_for_October_3_to_4()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Area.AddRange(
            new Area { Id = 1, Province = "Thành phố Đà Nẵng", District = "Phường Hải Châu", PricingRegionId = 1 },
            new Area { Id = 2, Province = "Hà Nội", District = "Ba Đình", PricingRegionId = 1 });
        context.Vehicles.AddRange(CreateVehicle(1, 1), CreateVehicle(2, 1), CreateVehicle(3, 2));
        context.Bookings.Add(new() { Id = 1, VehicleId = 2, Status = "Confirmed",
            StartDate = new DateTime(2026, 10, 3, 1, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 10, 3, 7, 0, 0, DateTimeKind.Utc) });
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();
        var service = new PublicVehicleService(new VehicleCatalogRepository(context), null!,
            new CapturingDynamicPricingService(), new FakeAiVehicleSearchClient(), NullLogger<PublicVehicleService>.Instance);
        var localStart = new DateTime(2026, 10, 3, 8, 0, 0, DateTimeKind.Unspecified);
        var localEnd = localStart.AddDays(1);
        var calendar = await service.GetAvailableVehiclesAsync("Car", null, null, 1, 20,
            null, null, null, null, null, null, null, null,
            searchStartDate: localStart, searchEndDate: localEnd, province: "Thành phố Đà Nẵng");
        var chat = await service.SearchWithAiAsync(new() { Query = "", FiltersAreAuthoritative = true,
            CurrentFilters = new() { Type = "Car", Province = "Da Nang",
                StartDate = new DateTimeOffset(localStart, TimeSpan.FromHours(7)).UtcDateTime,
                EndDate = new DateTimeOffset(localEnd, TimeSpan.FromHours(7)).UtcDateTime } });
        calendar.Items.Select(x => x.Id).Should().Equal(1);
        chat.Result.Items.Select(x => x.Id).Should().Equal(calendar.Items.Select(x => x.Id));
    }

    [Fact]
    public async Task Undated_browsing_does_not_apply_an_invented_availability_period()
    {
        await using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        context.Vehicles.Add(CreateVehicle(1, 1));
        context.Bookings.Add(new() { VehicleId = 1, Status = "Confirmed", StartDate = DateTime.UtcNow.AddDays(-1), EndDate = DateTime.UtcNow.AddDays(2) });
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();
        var service = new PublicVehicleService(new VehicleCatalogRepository(context), null!,
            new CapturingDynamicPricingService(), new FakeAiVehicleSearchClient(), NullLogger<PublicVehicleService>.Instance);
        var result = await service.SearchWithAiAsync(new() { Query = "", FiltersAreAuthoritative = true, CurrentFilters = new() { Type = "Car" } });
        result.Result.Items.Should().ContainSingle(x => x.Id == 1);
        result.AppliedFilters.StartDate.Should().BeNull();
        result.AppliedFilters.EndDate.Should().BeNull();
    }

    [Fact]
    public async Task Ai_map_search_allows_more_vehicles_than_the_regular_ai_page()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Area.Add(new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 });
        context.Vehicles.AddRange(Enumerable.Range(1, 75).Select(id => CreateVehicle(id, 1, 16.05m, 108.2m)));
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();

        var service = new PublicVehicleService(
            new VehicleCatalogRepository(context),
            userRepository: null!,
            dynamicPricingService: new CapturingDynamicPricingService(),
            aiVehicleSearchClient: new FakeAiVehicleSearchClient(),
            NullLogger<PublicVehicleService>.Instance);
        var request = new PublicVehicleAiSearchRequest
        {
            Query = "xe tại Đà Nẵng",
            Page = 1,
            PageSize = 300,
            CurrentFilters = new PublicVehicleAiSearchFilters { AreaId = 1 }
        };

        var list = await service.SearchWithAiAsync(request);
        var map = await service.SearchWithAiAsync(request, maxPageSize: 300);

        list.Result.Items.Should().HaveCount(50);
        map.Result.Items.Should().HaveCount(75);
        map.Result.TotalCount.Should().Be(75);
    }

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
            CreateVehicle(1, 1, 16.047079m, 108.206230m),
            CreateVehicle(2, 2));
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();

        var pricing = new CapturingDynamicPricingService();
        var service = new PublicVehicleService(
            new VehicleCatalogRepository(context),
            userRepository: null!,
            dynamicPricingService: pricing,
            aiVehicleSearchClient: new FakeAiVehicleSearchClient(),
            NullLogger<PublicVehicleService>.Instance);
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
        result.Items[0].Latitude.Should().Be(16.047079m);
        result.Items[0].Longitude.Should().Be(108.206230m);
        pricing.QuotedVehicleIds.Should().Equal(1);
        pricing.StartDateTime.Kind.Should().Be(DateTimeKind.Utc);
        pricing.EndDateTime.Kind.Should().Be(DateTimeKind.Utc);
        pricing.StartDateTime.Should().Be(new DateTimeOffset(start, TimeSpan.FromHours(7)).UtcDateTime);
        pricing.EndDateTime.Should().Be(new DateTimeOffset(end, TimeSpan.FromHours(7)).UtcDateTime);
    }

    [Fact]
    public async Task Default_search_prices_only_the_requested_page()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Area.Add(new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 });
        context.Vehicles.AddRange(Enumerable.Range(1, 25).Select(id => CreateVehicle(id, 1)));
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();

        var pricing = new CapturingDynamicPricingService();
        var service = new PublicVehicleService(
            new VehicleCatalogRepository(context),
            userRepository: null!,
            dynamicPricingService: pricing,
            aiVehicleSearchClient: new FakeAiVehicleSearchClient(),
            NullLogger<PublicVehicleService>.Instance);

        var result = await service.GetAvailableVehiclesAsync(
            type: null,
            keyword: null,
            sortBy: null,
            page: 2,
            pageSize: 5,
            brandId: null,
            modelId: null,
            fuelType: null,
            seatCount: null,
            transmission: null,
            bodyType: null,
            bikeType: null,
            engineCapacity: null,
            searchStartDate: new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc),
            searchEndDate: new DateTime(2026, 9, 16, 8, 0, 0, DateTimeKind.Utc),
            areaId: 1);

        result.Items.Should().HaveCount(5);
        result.TotalCount.Should().Be(25);
        result.Page.Should().Be(2);
        pricing.QuotedVehicleIds.Should().HaveCount(5);
        pricing.QuotedVehicleIds.Should().BeEquivalentTo(result.Items.Select(item => item.Id));
    }

    [Fact]
    public async Task Radius_search_filters_orders_and_returns_vehicle_distance()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Area.Add(new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 });
        context.Vehicles.AddRange(
            CreateVehicle(1, 1, 16.047079m, 108.206230m),
            CreateVehicle(2, 1, 16.055000m, 108.206230m),
            CreateVehicle(3, 1, 17.000000m, 108.206230m));
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();

        var pricing = new CapturingDynamicPricingService();
        var service = new PublicVehicleService(
            new VehicleCatalogRepository(context),
            userRepository: null!,
            dynamicPricingService: pricing,
            aiVehicleSearchClient: new FakeAiVehicleSearchClient(),
            NullLogger<PublicVehicleService>.Instance);

        var result = await service.GetAvailableVehiclesAsync(
            type: null,
            keyword: null,
            sortBy: "distance_asc",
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
            priceFrom: 1m,
            searchStartDate: new DateTime(2026, 9, 15, 8, 0, 0, DateTimeKind.Utc),
            searchEndDate: new DateTime(2026, 9, 16, 8, 0, 0, DateTimeKind.Utc),
            areaId: 1,
            customerLatitude: 16.047079,
            customerLongitude: 108.206230,
            radiusKm: 5);

        result.Items.Select(item => item.Id).Should().Equal(1, 2);
        result.Items[0].Latitude.Should().Be(16.047079m);
        result.Items[0].Longitude.Should().Be(108.206230m);
        result.Items.Should().OnlyContain(item => item.DistanceKm.HasValue && item.DistanceKm <= 5);
        result.Items[0].DistanceKm!.Value.Should().BeApproximately(0, 0.001);
        result.Items[1].DistanceKm!.Value.Should().BeGreaterThan(result.Items[0].DistanceKm!.Value);
        result.TotalCount.Should().Be(2);
        pricing.QuotedVehicleIds.Should().Equal(1, 2);
    }

    [Fact]
    public async Task Ai_search_relaxes_price_then_area_instead_of_returning_empty()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        await using var context = new AppDbContext(options);

        context.Area.Add(new Area { Id = 1, Province = "Đà Nẵng", District = "Hải Châu", PricingRegionId = 1 });
        context.Vehicles.Add(CreateVehicle(1, 1));
        context.Users.Add(new User { Id = 1, Status = "Active" });
        await context.SaveChangesAsync();

        var service = new PublicVehicleService(
            new VehicleCatalogRepository(context),
            userRepository: null!,
            dynamicPricingService: new CapturingDynamicPricingService(),
            aiVehicleSearchClient: new FakeAiVehicleSearchClient(),
            NullLogger<PublicVehicleService>.Instance);

        var response = await service.SearchWithAiAsync(
            new MoveVN.Application.Modules.Vehicles.DTOs.PublicVehicleAiSearchRequest
            {
                Query = "oto dien tu dong",
                CurrentFilters = new MoveVN.Application.Modules.Vehicles.DTOs.PublicVehicleAiSearchFilters
                {
                    Type = "Car",
                    Province = "Hà Nội",
                    PriceTo = 100m,
                    StartDate = new DateTime(2026, 10, 6, 8, 0, 0, DateTimeKind.Utc),
                    EndDate = new DateTime(2026, 10, 10, 8, 0, 0, DateTimeKind.Utc),
                },
                Page = 1,
                PageSize = 5,
            });

        response.Result.Items.Should().ContainSingle(item => item.Id == 1);
        response.RelaxedFilters.Should().Equal("giá", "khu vực");
        response.FallbackReason.Should().Contain("nới");
    }

    private static Vehicle CreateVehicle(
        long id,
        int areaId,
        decimal? latitude = null,
        decimal? longitude = null) => new()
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
        Latitude = latitude,
        Longitude = longitude,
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
            return Task.FromResult(CreateQuote(vehicleId, startDateTime, endDateTime));
        }

        public Task<IReadOnlyDictionary<long, PricingQuoteResponse>> CreateQuotesBulkAsync(
            IReadOnlyCollection<long> vehicleIds,
            DateTime startDateTime,
            DateTime endDateTime,
            CancellationToken cancellationToken = default)
        {
            QuotedVehicleIds.AddRange(vehicleIds);
            StartDateTime = startDateTime;
            EndDateTime = endDateTime;
            return Task.FromResult<IReadOnlyDictionary<long, PricingQuoteResponse>>(
                vehicleIds.ToDictionary(id => id, id => CreateQuote(id, startDateTime, endDateTime)));
        }

        private static PricingQuoteResponse CreateQuote(long vehicleId, DateTime startDateTime, DateTime endDateTime)
            => new()
            {
                VehicleId = vehicleId,
                StartDateTime = startDateTime,
                EndDateTime = endDateTime,
                TotalDynamicPrice = 500_000m,
                RentalDays = 1,
                AverageDailyPrice = 500_000m,
            };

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

    private sealed class FakeAiVehicleSearchClient : IAiVehicleSearchClient
    {
        public AiVehicleSearchRequest? LastSearch { get; private set; }
        public AiParsedVehicleQuery? Parsed { get; init; }
        public Task<AiParsedVehicleQuery> ParseVehicleQueryAsync(string query, CancellationToken cancellationToken = default)
            => Task.FromResult(Parsed ?? new AiParsedVehicleQuery { SemanticQuery = query });

        public Task<AiVehicleSearchResponse> SearchVehiclesAsync(AiVehicleSearchRequest request, CancellationToken cancellationToken = default)
        {
            LastSearch = request;
            return Task.FromResult(new AiVehicleSearchResponse());
        }

        public Task<AiModelTestResponse> TestModelAsync(AiModelTestRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<AiVehicleReindexResponse> ReindexVehicleAsync(long vehicleId, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<AiVehicleBatchReindexResponse> ReindexVehiclesAsync(AiVehicleBatchReindexRequest request, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<AiVehicleDescriptionSuggestionResponse> GenerateVehicleDescriptionAsync(
            AiVehicleDescriptionSuggestionRequest request,
            CancellationToken cancellationToken = default)
            => throw new NotImplementedException();

        public Task<AiHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }
}
