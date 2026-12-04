using System.Reflection;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantToolsTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Search_uses_ai_pipeline_preserves_filters_and_authoritative_prices(bool dated)
    {
        await using var db = Db();
        db.VehicleFeature.Add(new() { Id = 1, Name = "ABS", NameEn = "ABS", VehicleType = "Car" });
        db.VehicleFeatureMapping.Add(new() { VehicleId = 42, FeatureId = 1 });
        await db.SaveChangesAsync();
        var start = dated ? (DateTime?)new DateTime(2026, 10, 1, 1, 0, 0, DateTimeKind.Utc) : null;
        var end = start?.AddDays(2);
        var vehicles = Proxy<IPublicVehicleService>((method, args) =>
        {
            if (method.Name == "GetVehicleDetailAsync") return Task.FromResult(new PublicVehicleDetailResponse { Id = 42, Features = [new() { Name = "ABS" }] });
            method.Name.Should().Be("SearchWithAiAsync");
            var request = (PublicVehicleAiSearchRequest)args![0]!;
            request.Page.Should().Be(2);
            request.PageSize.Should().Be(5);
            request.CurrentFilters.Type.Should().Be("Car");
            request.FiltersAreAuthoritative.Should().BeTrue();
            request.CurrentFilters.SeatCount.Should().Be("7");
            request.CurrentFilters.StartDate.Should().Be(start);
            request.CurrentFilters.PriceTo.Should().Be(dated ? 1400000 : 700000);
            request.CurrentFilters.FuelType.Should().Be("Electric");
            return Task.FromResult(new PublicVehicleAiSearchResponse { AiMatched = true, AppliedFilters = request.CurrentFilters,
                Result = new() { Items = [new() { Id = 42, BrandName = "Toyota", ModelName = "Innova", PricePerDay = 750000,
                    TotalDynamicPrice = 1700000, RentalDays = 2 }], TotalCount = 11 } });
        });
        var args = new Dictionary<string, object> { ["page"] = 2, ["seatCount"] = "7", ["dailyPriceTo"] = 700000, ["fuelType"] = "Electric" };
        if (dated) { args["startDate"] = start; args["endDate"] = end; }
        var result = await new AssistantTools(db, Proxy<IBookingService>(), vehicles).ExecuteAsync(1,
            new("vehicles.search", JsonSerializer.SerializeToElement(args)), default);
        result.Data.GetProperty("availabilityChecked").GetBoolean().Should().Be(dated);
        result.Data.GetProperty("hasMore").GetBoolean().Should().BeTrue();
        var card = result.Data.GetProperty("items")[0];
        card.GetProperty("pricePerDay").GetDecimal().Should().Be(750000);
        if (dated) card.GetProperty("totalDynamicPrice").GetDecimal().Should().Be(1700000);
        else card.GetProperty("totalDynamicPrice").ValueKind.Should().Be(JsonValueKind.Null);
        card.GetProperty("features")[0].GetString().Should().Be("ABS");
    }

    [Theory]
    [InlineData("bookings.cancel", "{\"id\":1}")]
    [InlineData("sql", "{\"query\":\"select * from users\"}")]
    [InlineData("bookings.detail", "{\"id\":1,\"userId\":999}")]
    [InlineData("bookings.detail", "{\"id\":-1}")]
    [InlineData("bookings.detail", "{\"id\":1,\"id\":2}")]
    [InlineData("vehicles.search", "{\"priceFrom\":200,\"priceTo\":100}")]
    [InlineData("vehicles.search", "{\"startDate\":\"2026-10-01T00:00:00Z\"}")]
    [InlineData("vehicles.search", "{\"priceTo\":-1}")]
    [InlineData("vehicles.search", "{\"dailyPriceTo\":-1}")]
    [InlineData("vehicles.search", "{\"type\":\"Boat\"}")]
    [InlineData("bookings.mine", "{\"page\":0}")]
    public async Task Untrusted_tool_names_arguments_and_boundaries_are_rejected(string name, string json)
    {
        await using var db = Db();
        var service = new AssistantTools(db, Proxy<IBookingService>(), Proxy<IPublicVehicleService>());
        var action = () => service.ExecuteAsync(1, new(name, JsonDocument.Parse(json).RootElement), default);
        (await action.Should().ThrowAsync<AssistantProviderException>()).Which.Code.Should().Be("AI_INVALID_TOOL");
    }

    [Theory]
    [InlineData("bookings.detail")]
    [InlineData("bookings.cancellationQuote")]
    public async Task Other_customers_booking_is_rejected_before_business_service_is_called(string tool)
    {
        await using var db = Db();
        db.Bookings.Add(new Booking { Id = 100, CustomerId = 2 });
        await db.SaveChangesAsync();
        var service = new AssistantTools(db, Proxy<IBookingService>(), Proxy<IPublicVehicleService>());
        var action = () => service.ExecuteAsync(1, new(tool, JsonSerializer.SerializeToElement(new { id = 100 })), default);
        (await action.Should().ThrowAsync<AppException>()).Which.ErrorCode.Should().Be(ErrorCode.NOT_FOUND);
    }

    [Fact]
    public async Task Own_booking_uses_business_service_and_strips_sensitive_fields()
    {
        await using var db = Db();
        db.Bookings.Add(new Booking { Id = 100, CustomerId = 1 });
        await db.SaveChangesAsync();
        var called = false;
        var bookings = Proxy<IBookingService>((method, args) =>
        {
            method.Name.Should().Be("GetByIdAsync");
            args![0].Should().Be(100L);
            called = true;
            return Task.FromResult(new BookingResponse { Id = 100, CustomerId = 1, Status = "Confirmed", TotalAmount = 123,
                PickupAddress = "private", CustomerNote = "private", RiskScore = 88 });
        });
        var result = await new AssistantTools(db, bookings, Proxy<IPublicVehicleService>()).ExecuteAsync(1,
            new("bookings.detail", JsonSerializer.SerializeToElement(new { id = 100 })), default);
        called.Should().BeTrue();
        result.Data.GetProperty("totalAmount").GetDecimal().Should().Be(123);
        result.Data.TryGetProperty("pickupAddress", out _).Should().BeFalse();
        result.Data.TryGetProperty("riskScore", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Vehicle_detail_uses_public_service_and_does_not_send_documents_to_model()
    {
        await using var db = Db();
        var vehicles = Proxy<IPublicVehicleService>((method, args) =>
        {
            method.Name.Should().Be("GetVehicleDetailAsync");
            return Task.FromResult(new PublicVehicleDetailResponse { Id = 42, BrandName = "Example", LicensePlate = "private",
                SeatCount = 5, Transmission = "CVT", FuelType = "Gasoline", BodyType = "Sedan",
                EngineCapacity = "1.5L", Description = "Public vehicle description", Features = [new() { Name = "ABS" }],
                Documents = [new VehicleDocumentResponse { FileUrl = "private" }] });
        });
        var result = await new AssistantTools(db, Proxy<IBookingService>(), vehicles).ExecuteAsync(1,
            new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 42 })), default);
        result.Data.GetProperty("id").GetInt64().Should().Be(42);
        result.Data.GetProperty("seatCount").GetInt32().Should().Be(5);
        result.Data.GetProperty("transmission").GetString().Should().Be("CVT");
        result.Data.GetProperty("bodyType").GetString().Should().Be("Sedan");
        result.Data.GetProperty("engineCapacity").GetString().Should().Be("1.5L");
        result.Data.GetProperty("description").GetString().Should().Be("Public vehicle description");
        result.Data.GetProperty("features")[0].GetString().Should().Be("ABS");
        result.Data.TryGetProperty("documents", out _).Should().BeFalse();
        result.Data.TryGetProperty("licensePlate", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Cancellation_quote_uses_current_customer_and_authoritative_amounts()
    {
        await using var db = Db();
        db.Bookings.Add(new Booking { Id = 100, CustomerId = 1 });
        await db.SaveChangesAsync();
        var bookings = Proxy<IBookingService>((method, args) =>
        {
            method.Name.Should().Be("GetCancellationQuoteAsync");
            args![1].Should().Be(1L);
            return Task.FromResult(new BookingCancellationQuote { BookingId = 100, CanCancel = true, RefundAmount = 450000 });
        });
        var result = await new AssistantTools(db, bookings, Proxy<IPublicVehicleService>()).ExecuteAsync(1,
            new("bookings.cancellationQuote", JsonSerializer.SerializeToElement(new { id = 100 })), default);
        result.Data.GetProperty("quote").GetProperty("refundAmount").GetDecimal().Should().Be(450000);
    }

    [Fact]
    public async Task Next_page_sends_original_semantic_query_to_the_actual_search_service()
    {
        await using var db = Db();
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 3,
            DateTime.UtcNow, DateTime.UtcNow.AddSeconds(60), 1, null, 0) {
            LatestMessage = "Xem thêm xe theo các điều kiện vừa tìm",
            StateContext = new ConversationState { SearchQuery = "xe tiết kiệm nhiên liệu" } };
        var vehicles = Proxy<IPublicVehicleService>((method, args) => {
            method.Name.Should().Be("SearchWithAiAsync");
            var request = (PublicVehicleAiSearchRequest)args![0]!;
            request.SemanticQuery.Should().Be("xe tiết kiệm nhiên liệu");
            request.Page.Should().Be(2);
            return Task.FromResult(new PublicVehicleAiSearchResponse { Result = new() { Items = [], TotalCount = 0 }, AppliedFilters = request.CurrentFilters });
        });
        await new AssistantTools(db, Proxy<IBookingService>(), vehicles).ExecuteAsync(1,
            new("vehicles.search", JsonSerializer.SerializeToElement(new { page = 2 })), default);
    }

    [Theory]
    [InlineData("A1")]
    [InlineData("B")]
    public async Task Vehicle_detail_passes_configured_licence_class_without_inference_from_seats(string code)
    {
        await using var db = Db();
        db.DriverLicenseClasses.Add(new() { Id = 11, Code = code });
        db.VehicleModelVariant.Add(new() { Id = 12, RequiredLicenseClassId = 11, SeatCount = 4 });
        await db.SaveChangesAsync();
        var vehicles = Proxy<IPublicVehicleService>((_, _) => Task.FromResult(new PublicVehicleDetailResponse { Id = 42, VariantId = 12 }));
        var result = await new AssistantTools(db, Proxy<IBookingService>(), vehicles).ExecuteAsync(1,
            new("vehicles.detail", JsonSerializer.SerializeToElement(new { id = 42 })), default);
        result.Data.GetProperty("requiredLicenseClassCode").GetString().Should().Be(code);
    }

    private static AppDbContext Db() => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?>? invoke = null) where T : class
    {
        var proxy = DispatchProxy.Create<T, AssistantToolProxy>();
        ((AssistantToolProxy)(object)proxy).Handler = invoke ?? ((method, _) => throw new InvalidOperationException("Unexpected call: " + method.Name));
        return proxy;
    }
}

public class AssistantToolProxy : DispatchProxy
{
    public Func<MethodInfo, object?[]?, object?> Handler { get; set; } = null!;
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => Handler(targetMethod!, args);
}
