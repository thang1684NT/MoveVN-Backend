using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class AssistantModelSearchTests : IDisposable
{
    private readonly MemoryCache cache = new(new MemoryCacheOptions());
    private readonly IVehicleCatalogService catalog = DispatchProxy.Create<IVehicleCatalogService, Catalog>();
    private readonly IPublicVehicleService vehicles = DispatchProxy.Create<IPublicVehicleService, AssistantSearchReuseTests.VehicleProxy>();
    private readonly List<PublicVehicleAiSearchRequest> requests = [];
    private AssistantModelResolver Resolver => new(catalog, cache);

    public AssistantModelSearchTests()
    {
        ((AssistantSearchReuseTests.VehicleProxy)(object)vehicles).Handler = args =>
        {
            var request = (PublicVehicleAiSearchRequest)args![0]!;
            requests.Add(request);
            return Task.FromResult(new PublicVehicleAiSearchResponse {
                AppliedFilters = request.CurrentFilters, Result = new() { Items = [], Page = request.Page, PageSize = 5 } });
        };
    }

    public void Dispose() => cache.Dispose();

    [Theory]
    [InlineData("VF3", 3)]
    [InlineData("vf-3", 3)]
    [InlineData("VinFast VF 3", 3)]
    [InlineData("Mazda 3", 8)]
    [InlineData("Mazda City", 9)]
    [InlineData("City", null)]
    [InlineData("3", null)]
    [InlineData("VF30", null)]
    [InlineData("VF3 hoặc VF8", null)]
    [InlineData("không lấy VF3", null)]
    [InlineData("xe khoẻ, đi bốc", null)]
    public async Task Only_unique_names_resolve_within_the_requested_type(string keyword, int? expected)
    {
        Assert.Equal(expected, (await Resolver.ResolveAsync(keyword, "Car", default))?.ModelId);
        Assert.Null(await Resolver.ResolveAsync(keyword, "Motorbike", default));
    }

    [Fact]
    public async Task Both_adapters_keep_model_sort_and_budget_on_empty_results_without_caching_availability()
    {
        var args = JsonSerializer.SerializeToElement(new { keyword = "vf3", page = 2, priceTo = 700000,
            district = "Hải Châu", province = "Đà Nẵng", sortBy = "price_asc" });
        var legacy = new AssistantTools(null!, null!, vehicles, Resolver);
        var legacyResult = await legacy.ExecuteAsync(1, new("vehicles.search", args), default);
        Assert.Equal(3, legacyResult.Data.GetProperty("appliedFilters").GetProperty("modelId").GetInt32());
        var agent = new ToolRegistry(null!, null!, vehicles, null!, null!, null!, null!, Resolver);
        var result = await agent.ExecuteAsync(new("id", "vehicles.search", args), Guid.NewGuid(), 1, "Customer", new(), default);
        Assert.True(result.Ok);
        Assert.Empty(result.Relaxations);
        Assert.Equal("empty", result.Status);
        Assert.Equal(2, requests.Count);
        Assert.Equal(2, ((Catalog)(object)catalog).Calls);
        Assert.All(requests, request => {
            Assert.True(request.FiltersAreAuthoritative);
            Assert.Equal(2, request.Page);
            Assert.Equal("price_asc", request.SortBy);
            Assert.Equal("", request.Query);
            Assert.Null(request.SemanticQuery);
            Assert.True(request.CurrentFilters is { BrandId: 1, ModelId: 3, PriceTo: 700000, District: "Hải Châu", Province: "Đà Nẵng" });
        });
    }

    [Fact]
    public async Task Semantic_only_search_avoids_catalog_resolution_and_extra_model_preferences_keep_ranking()
    {
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            DateTime.UtcNow, DateTime.UtcNow.AddMinutes(1), 1, null, 0) { LatestMessage = "Tôi muốn kiếm xe khoẻ, đi bốc" };
        var soft = await AssistantSearchContext.RequestAsync(Resolver, new(), "", 1, null, default);
        Assert.Equal(turn.LatestMessage, soft.SemanticQuery);
        Assert.Null(soft.CurrentFilters.ModelId);
        Assert.Equal(0, ((Catalog)(object)catalog).Calls);
        turn.LatestMessage = "VF3 có camera lùi";
        var mixed = await AssistantSearchContext.RequestAsync(Resolver, new(), "VF3", 1, null, default);
        Assert.Contains("camera lùi", mixed.SemanticQuery);
        Assert.Equal(3, mixed.CurrentFilters.ModelId);
    }

    [Fact]
    public async Task A_model_alone_and_explicit_price_sort_do_not_need_vector_ranking()
    {
        using var turn = new AssistantTurnExecution(Guid.NewGuid(), Guid.NewGuid(), 1, Guid.NewGuid(), 1,
            DateTime.UtcNow, DateTime.UtcNow.AddMinutes(1), 1, null, 0) { LatestMessage = "VF-3" };
        var model = await AssistantSearchContext.RequestAsync(Resolver, new(), "vf3", 1, null, default);
        Assert.Null(model.SemanticQuery);
        turn.LatestMessage = "VF3 giá tăng dần";
        var sorted = await AssistantSearchContext.RequestAsync(Resolver, new(), "VF3", 1, "price_asc", default);
        Assert.Null(sorted.SemanticQuery);
        Assert.Equal(3, sorted.CurrentFilters.ModelId);
        Assert.Equal("price_asc", sorted.SortBy);
    }

    [Fact]
    public async Task Planner_cannot_inject_catalog_ids()
    {
        var args = JsonSerializer.SerializeToElement(new { modelId = 3 });
        var legacy = new AssistantTools(null!, null!, vehicles, Resolver);
        await Assert.ThrowsAsync<AssistantProviderException>(() => legacy.ExecuteAsync(1, new("vehicles.search", args), default));
        var agent = new ToolRegistry(null!, null!, vehicles, null!, null!, null!, null!, Resolver);
        var result = await agent.ExecuteAsync(new("id", "vehicles.search", args), Guid.NewGuid(), 1, "Customer", new(), default);
        Assert.False(result.Ok);
        Assert.Empty(requests);
    }

    public class Catalog : DispatchProxy
    {
        public int Calls { get; private set; }
        protected override object Invoke(MethodInfo? method, object?[]? args)
        {
            Calls++;
            return method?.Name switch {
                nameof(IVehicleCatalogService.GetBrandsAsync) => Task.FromResult(new List<CatalogBrandResponse> {
                    new() { Id = 1, Name = "VinFast", VehicleType = "Car" }, new() { Id = 2, Name = "Mazda", VehicleType = "Car" } }),
                nameof(IVehicleCatalogService.GetModelsAsync) => Task.FromResult(new List<CatalogModelResponse> {
                    new() { Id = 3, BrandId = 1, Name = "VF 3" }, new() { Id = 8, BrandId = 2, Name = "3" },
                    new() { Id = 9, BrandId = 2, Name = "City" }, new() { Id = 10, BrandId = 1, Name = "City" } }),
                _ => throw new InvalidOperationException("Unexpected catalog operation")
            };
        }
    }
}
