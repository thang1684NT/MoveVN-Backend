using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Ai.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class ChatbotConfigurationTests
{
    private static AiTaskConfig Config() => new()
    {
        Id = 1, TaskId = 1, ProviderId = 1, ModelId = 1, ProviderKeyId = 1,
        Task = new AiTask { Id = 1, Code = "vehicle_chatbot", Name = "Chatbot", TaskType = "chat", IsEnabled = true },
        Provider = new AiProvider { Id = 1, Code = "groq", Name = "Groq", IsEnabled = true },
        Model = new AiModel { Id = 1, ProviderId = 1, ModelCode = "openai/gpt-oss-120b", DisplayName = "GPT OSS", ModelType = "chat", SupportsJson = true, IsEnabled = true, MaxOutputTokens = 4096 },
        ProviderKey = new AiProviderKey { Id = 1, ProviderId = 1, Name = "Test", ApiKeyEncrypted = "admin-test-secret", IsActive = true },
        IsActive = true, ResponseFormat = "json_object", Temperature = 0.2m, TopP = 0.8m, MaxTokens = 4096, TimeoutSeconds = 30
    };

    [Fact]
    public void Valid_config_matches_the_python_contract() => ChatbotConfiguration.Errors(Config(), Config().ProviderKey).Should().BeEmpty();

    [Theory]
    [InlineData("disabled task")]
    [InlineData("disabled provider")]
    [InlineData("wrong provider")]
    [InlineData("disabled model")]
    [InlineData("model from other provider")]
    [InlineData("embedding model")]
    [InlineData("no json")]
    [InlineData("inactive key")]
    [InlineData("empty key")]
    [InlineData("key from other provider")]
    [InlineData("timeout")]
    [InlineData("tokens")]
    [InlineData("format")]
    [InlineData("temperature")]
    [InlineData("top p")]
    [InlineData("prompt from other task")]
    public void Invalid_admin_combinations_are_rejected(string problem)
    {
        var config = Config();
        switch (problem)
        {
            case "disabled task": config.Task!.IsEnabled = false; break;
            case "disabled provider": config.Provider!.IsEnabled = false; break;
            case "wrong provider": config.Provider!.Code = "rule_based"; break;
            case "disabled model": config.Model!.IsEnabled = false; break;
            case "model from other provider": config.Model!.ProviderId = 2; break;
            case "embedding model": config.Model!.ModelType = "embedding"; break;
            case "no json": config.Model!.SupportsJson = false; break;
            case "inactive key": config.ProviderKey!.IsActive = false; break;
            case "empty key": config.ProviderKey!.ApiKeyEncrypted = " "; break;
            case "key from other provider": config.ProviderKey!.ProviderId = 2; break;
            case "timeout": config.TimeoutSeconds = 31; break;
            case "tokens": config.MaxTokens = 4097; break;
            case "format": config.ResponseFormat = "text"; break;
            case "temperature": config.Temperature = -1; break;
            case "top p": config.TopP = 0; break;
            case "prompt from other task": config.PromptTemplateId = 2; config.PromptTemplate = new() { TaskId = 2, IsActive = true }; break;
        }
        ChatbotConfiguration.Errors(config, config.ProviderKey).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Runtime_reads_selected_admin_key_and_model_but_admin_list_never_returns_key()
    {
        await using var db = Database();
        db.AiTaskConfigs.Add(Config());
        await db.SaveChangesAsync();
        var service = new AiSystemService(new AiSystemRepository(db), null!);
        var runtime = await service.GetRuntimeConfigAsync("vehicle_chatbot");
        runtime!.Model.Should().Be("openai/gpt-oss-120b");
        runtime.ApiKey.Should().Be("admin-test-secret");
        runtime.MaxTokens.Should().Be(4096);
        runtime.Temperature.Should().Be(0.2m);
        JsonSerializer.Serialize(await service.GetSystemConfigAsync()).Should().NotContain("admin-test-secret");
        (await db.AiModels.SingleAsync()).ModelCode = "openai/gpt-oss-20b";
        await db.SaveChangesAsync();
        (await service.GetRuntimeConfigAsync("vehicle_chatbot"))!.Model.Should().Be("openai/gpt-oss-20b");
        (await db.AiProviderKeys.SingleAsync()).IsActive = false;
        await db.SaveChangesAsync();
        (await service.GetRuntimeConfigAsync("vehicle_chatbot")).Should().BeNull();
    }

    [Fact]
    public async Task Automatic_key_selection_uses_active_keys_in_priority_order()
    {
        await using var db = Database();
        var config = Config();
        config.ProviderKeyId = null;
        config.ProviderKey = null;
        db.AiTaskConfigs.Add(config);
        db.AiProviderKeys.AddRange(
            new() { Id = 1, ProviderId = 1, Name = "Inactive", ApiKeyEncrypted = "disabled", IsActive = false, Priority = 0 },
            new() { Id = 2, ProviderId = 1, Name = "Primary", ApiKeyEncrypted = "selected", IsActive = true, Priority = 1 },
            new() { Id = 3, ProviderId = 1, Name = "Secondary", ApiKeyEncrypted = "secondary", IsActive = true, Priority = 2 });
        await db.SaveChangesAsync();
        var service = new AiSystemService(new AiSystemRepository(db), null!);
        var result = await service.GetRuntimeConfigAsync("vehicle_chatbot");
        result!.ApiKey.Should().Be("selected");
        result.ProviderKeyAutoSelected.Should().BeTrue();
    }

    [Fact]
    public async Task Invalid_update_is_rejected_before_mutating_the_saved_config()
    {
        await using var db = Database();
        db.AiTaskConfigs.Add(Config());
        await db.SaveChangesAsync();
        var service = new AiSystemService(new AiSystemRepository(db), null!);
        var act = () => service.UpdateTaskConfigAsync(1, new UpsertAiTaskConfigRequest
        { TaskId = 1, ProviderId = 1, ModelId = 1, ProviderKeyId = 1, TimeoutSeconds = 100, IsActive = true });
        await act.Should().ThrowAsync<ValidationException>();
        (await db.AiTaskConfigs.SingleAsync()).TimeoutSeconds.Should().Be(30);
    }

    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task Runtime_returns_all_active_configs_with_deterministic_ties_and_key_rotation()
    {
        await using var db = Database();
        var primary = Config();
        primary.Priority = 1;
        primary.ProviderKeyId = null;
        primary.ProviderKey = null;
        primary.PromptTemplateId = 1;
        primary.PromptTemplate = new AiPromptTemplate
        { Id = 1, TaskId = 1, Name = "Rental", SystemPrompt = "Be concise", OutputSchema = "{}", IsActive = true };
        db.AiTaskConfigs.Add(primary);
        db.AiProviderKeys.AddRange(
            new() { Id = 1, ProviderId = 1, Name = "Second", ApiKeyEncrypted = "second-secret", Priority = 2 },
            new() { Id = 2, ProviderId = 1, Name = "First", ApiKeyEncrypted = "first-secret", Priority = 1 },
            new() { Id = 3, ProviderId = 1, Name = "Inactive", ApiKeyEncrypted = "inactive-secret", IsActive = false, Priority = 0 });
        db.AiTaskConfigs.AddRange(
            new() { Id = 2, TaskId = 1, ProviderId = 1, ModelId = 1, ProviderKeyId = 1, Priority = 2, FallbackOrder = 1 },
            new() { Id = 3, TaskId = 1, ProviderId = 1, ModelId = 1, Priority = 2, FallbackOrder = 1 },
            new() { Id = 4, TaskId = 1, ProviderId = 1, ModelId = 1, Priority = 0, IsActive = false });
        await db.SaveChangesAsync();
        var repository = new AiSystemRepository(db);
        var service = new AiSystemService(repository, null!);
        var result = (await service.GetRuntimeConfigAsync("vehicle_chatbot"))!;
        result.Configs.Select(c => c.TaskConfigId).Should().Equal(1, 2, 3);
        result.ApiKeys.Select(k => k.Id).Should().Equal(2, 1);
        result.Configs[1].ApiKeys.Select(k => k.Id).Should().Equal(1, 2);
        result.Configs[0].SystemPrompt.Should().Be("Be concise");
        (await repository.GetTaskConfigWithDetailsAsync(1))!.PromptTemplate!.SystemPrompt.Should().Be("Be concise");
        var adminJson = JsonSerializer.Serialize(await service.GetSystemConfigAsync());
        adminJson.Should().NotContain("first-secret").And.NotContain("second-secret").And.NotContain("inactive-secret");
    }
}
