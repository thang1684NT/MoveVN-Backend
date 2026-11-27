using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public class AssistantSearchReuseTests
{
    [Theory]
    [InlineData("{}", 1)]
    [InlineData("{\"province\":\"Đà Nẵng\",\"seatsMin\":7}", 1)]
    [InlineData("{\"keyword\":\"Toyota\"}", 2)]
    [InlineData("{\"priceTo\":500000}", 2)]
    [InlineData("{\"keyword\":\"Toyota\",\"priceTo\":500000,\"transmission\":\"Automatic\"}", 4)]
    public async Task Search_runs_each_distinct_filter_set_once_and_still_discloses_relaxation(string json, int expected)
    {
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var searches = new List<string>();
        var vehicles = DispatchProxy.Create<IPublicVehicleService, VehicleProxy>();
        ((VehicleProxy)(object)vehicles).Handler = args =>
        {
            var request = (PublicVehicleAiSearchRequest)args![0]!;
            searches.Add(JsonSerializer.Serialize(new { request.Query, request.CurrentFilters }));
            return Task.FromResult(new PublicVehicleAiSearchResponse { Result = new() { Items = [], Page = 1, PageSize = 5 } });
        };
        var registry = new ToolRegistry(db, null!, vehicles, null!, null!, null!, null!);
        var call = new AgentCall("search", "vehicles.search", JsonDocument.Parse(json).RootElement.Clone());
        var result = await registry.ExecuteAsync(call, Guid.NewGuid(), 1, "Customer", new(), default);
        Assert.True(result.Ok);
        Assert.Equal("empty", result.Status);
        Assert.Equal(expected, searches.Count);
        Assert.Equal(searches.Count, searches.Distinct().Count());
        if (expected > 1) Assert.NotEmpty(result.Relaxations);
        // A later turn must recheck live catalog/availability, even for the same filters.
        await registry.ExecuteAsync(call, Guid.NewGuid(), 1, "Customer", new(), default);
        Assert.Equal(expected * 2, searches.Count);
    }

    public class VehicleProxy : DispatchProxy
    {
        public Func<object?[]?, object?> Handler { get; set; } = null!;
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == "SearchWithAiAsync" ? Handler(args) : throw new InvalidOperationException("Unexpected catalog call");
    }
}
