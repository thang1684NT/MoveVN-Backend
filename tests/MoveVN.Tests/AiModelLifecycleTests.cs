using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Ai.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class AiModelLifecycleTests
{
    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static async Task Seed(AppDbContext db, string taskCode = "query_parser")
    {
        db.AiProviders.Add(new() { Id = 1, Code = "gemini", Name = "Gemini", IsEnabled = true });
        db.AiModels.AddRange(
            new() { Id = 1, ProviderId = 1, ModelCode = "expired-model", DisplayName = "Expired" },
            new() { Id = 2, ProviderId = 1, ModelCode = "healthy-model", DisplayName = "Healthy" });
        db.AiTasks.Add(new() { Id = 1, Code = taskCode, Name = "Search", IsEnabled = true });
        db.AiProviderKeys.Add(new() { Id = 1, ProviderId = 1, Name = "Key", ApiKeyEncrypted = "test-only" });
        db.AiTaskConfigs.AddRange(
            new() { Id = 1, TaskId = 1, ProviderId = 1, ModelId = 1, Priority = 1 },
            new() { Id = 2, TaskId = 1, ProviderId = 1, ModelId = 2, StepModel = "expired-model", Priority = 2 });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Removing_expired_model_cleans_primary_and_step_references_and_preserves_healthy_backup()
    {
        await using var db = Database();
        await Seed(db);
        var service = new AiSystemService(new AiSystemRepository(db), null!);

        (await service.DeleteModelAsync(1)).Should().BeTrue();
        (await db.AiModels.Select(x => x.Id).ToListAsync()).Should().Equal(2);
        var backup = await db.AiTaskConfigs.SingleAsync();
        backup.Id.Should().Be(2);
        backup.IsActive.Should().BeTrue();
        backup.StepModel.Should().BeNull();
        (await db.AiProviders.CountAsync()).Should().Be(1);
        (await db.AiProviderKeys.CountAsync()).Should().Be(1);
        (await db.AiTasks.CountAsync()).Should().Be(1);
        var runtime = await service.GetRuntimeConfigAsync("query_parser");
        runtime!.TaskConfigId.Should().Be(2);
        runtime.Model.Should().Be("healthy-model");
    }

    [Fact]
    public async Task Removing_model_does_not_clear_an_identically_named_step_model_of_another_provider()
    {
        await using var db = Database();
        await Seed(db);
        db.AiProviders.Add(new() { Id = 2, Code = "other", Name = "Other" });
        db.AiModels.Add(new() { Id = 3, ProviderId = 2, ModelCode = "other-model" });
        db.AiTaskConfigs.Add(new() { Id = 3, TaskId = 1, ProviderId = 2, ModelId = 3, StepModel = "expired-model" });
        await db.SaveChangesAsync();
        var service = new AiSystemService(new AiSystemRepository(db), null!);

        await service.DeleteModelAsync(1);
        (await db.AiTaskConfigs.SingleAsync(x => x.Id == 3)).StepModel.Should().Be("expired-model");
    }

    [Fact]
    public async Task Removing_missing_model_returns_not_found_without_changing_configuration()
    {
        await using var db = Database();
        await Seed(db);
        var service = new AiSystemService(new AiSystemRepository(db), null!);
        (await service.DeleteModelAsync(999)).Should().BeFalse();
        (await db.AiModels.CountAsync()).Should().Be(2);
        (await db.AiTaskConfigs.CountAsync()).Should().Be(2);
    }

    [Theory]
    [InlineData("query_parser")]
    [InlineData("vehicle_reranker")]
    [InlineData("embedding")]
    public async Task Admin_can_test_fallback_for_search_tasks(string taskCode)
    {
        await using var db = Database();
        await Seed(db, taskCode);
        if (taskCode == "embedding") (await db.AiTaskConfigs.SingleAsync(x => x.Id == 2)).ModelId = 1;
        await db.SaveChangesAsync();
        var client = new RecordingClient();
        var service = new AiSystemService(new AiSystemRepository(db), client);

        await service.TestFallbackAsync(1, "health check");
        client.Request!.Purpose.Should().Be(taskCode);
        client.Request.SimulatePrimaryFailure.Should().BeTrue();
        client.Request.RuntimeConfig!.Configs.Select(c => c.TaskConfigId).Should().Equal(1, 2);
    }

    [Fact]
    public async Task Admin_embedding_test_rejects_a_backup_with_an_incompatible_vector_space()
    {
        await using var db = Database();
        await Seed(db, "embedding");
        var client = new RecordingClient();
        var service = new AiSystemService(new AiSystemRepository(db), client);
        var action = () => service.TestFallbackAsync(1, null);
        await action.Should().ThrowAsync<ValidationException>();
        client.Request.Should().BeNull();
    }

    private sealed class RecordingClient : IAiVehicleSearchClient
    {
        public AiModelTestRequest? Request { get; private set; }
        public Task<AiModelTestResponse> TestModelAsync(AiModelTestRequest request, CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(new AiModelTestResponse());
        }
        public Task<AiParsedVehicleQuery> ParseVehicleQueryAsync(string query, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AiVehicleSearchResponse> SearchVehiclesAsync(AiVehicleSearchRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AiVehicleReindexResponse> ReindexVehicleAsync(long vehicleId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AiVehicleBatchReindexResponse> ReindexVehiclesAsync(AiVehicleBatchReindexRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AiVehicleDescriptionSuggestionResponse> GenerateVehicleDescriptionAsync(AiVehicleDescriptionSuggestionRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<AiHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
