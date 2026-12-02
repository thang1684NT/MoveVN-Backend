using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Ai.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Application.Modules.Ai.Services;

public class AiSystemService : IAiSystemService
{
    private readonly IAiSystemRepository _repository;
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;

    public AiSystemService(IAiSystemRepository repository, IAiVehicleSearchClient aiVehicleSearchClient)
    {
        _repository = repository;
        _aiVehicleSearchClient = aiVehicleSearchClient;
    }

    public async Task<AiSystemConfigResponse> GetSystemConfigAsync(CancellationToken cancellationToken = default)
    {
        var providers = await _repository.GetProvidersAsync(cancellationToken);
        var providerKeys = await _repository.GetProviderKeysAsync(cancellationToken);
        var models = await _repository.GetModelsAsync(cancellationToken);
        var tasks = await _repository.GetTasksAsync(cancellationToken);
        var promptTemplates = await _repository.GetPromptTemplatesAsync(cancellationToken);
        var taskConfigs = await _repository.GetTaskConfigsAsync(cancellationToken);

        return new AiSystemConfigResponse
        {
            Providers = providers.Select(ToDto).ToList(),
            ProviderKeys = providerKeys.Select(ToDto).ToList(),
            Models = models.Select(ToDto).ToList(),
            Tasks = tasks.Select(ToDto).ToList(),
            PromptTemplates = promptTemplates.Select(ToDto).ToList(),
            TaskConfigs = taskConfigs.Select(ToDto).ToList()
        };
    }

    public async Task<AiRuntimeTaskConfigResponse?> GetRuntimeConfigAsync(string taskCode, CancellationToken cancellationToken = default)
    {
        var configs = await _repository.GetActiveTaskConfigsAsync(taskCode, cancellationToken);
        var keys = await _repository.GetProviderKeysAsync(cancellationToken);
        var chain = new List<AiRuntimeTaskConfigResponse>();
        foreach (var config in configs)
        {
            var candidates = keys.Where(k => k.ProviderId == config.ProviderId && k.IsActive
                    && !string.IsNullOrWhiteSpace(k.ApiKeyEncrypted))
                .OrderBy(k => k.Id == config.ProviderKeyId ? 0 : 1)
                .ThenBy(k => k.Priority).ThenBy(k => k.Id).ToList();
            var runtime = ToRuntime(config, candidates.FirstOrDefault());
            runtime.ApiKeys = candidates.Select(k => new AiRuntimeProviderKey
                { Id = k.Id, ApiKey = k.ApiKeyEncrypted, Priority = k.Priority }).ToList();
            chain.Add(runtime);
        }
        if (chain.Count == 0 || chain.All(c => c.ApiKeys.Count == 0 || !c.IsAvailable)) return null;
        // Preserve the original single-config contract for existing consumers.
        var primary = ToRuntime(configs[0], keys.FirstOrDefault(k => k.Id == chain[0].ProviderKeyId));
        primary.ApiKeys = chain[0].ApiKeys;
        primary.Configs = chain;
        return primary;
    }

    private static AiRuntimeTaskConfigResponse ToRuntime(AiTaskConfig config, AiProviderKey? providerKey)
    {
        var taskCode = config.Task!.Code;
        var providerKeyAutoSelected = config.ProviderKeyId is null;
        return new AiRuntimeTaskConfigResponse
        {
            IsAvailable = taskCode != "vehicle_chatbot" || ChatbotConfiguration.Errors(config, providerKey).Count == 0,
            TaskConfigId = config.Id,
            TaskCode = config.Task.Code,
            TaskType = config.Task.TaskType,
            Provider = config.Provider!.Code,
            BaseUrl = config.Provider.BaseUrl,
            Model = config.Model!.ModelCode,
            StepModel = config.StepModel,
            SupportsTools = config.Model.SupportsTools,
            ProviderKeyId = providerKey?.Id,
            ProviderKeyName = providerKey?.Name,
            ProviderKeyAutoSelected = providerKeyAutoSelected,
            ApiKey = providerKey?.ApiKeyEncrypted,
            Temperature = config.Temperature,
            TopP = config.TopP,
            TopK = config.TopK,
            MaxTokens = config.MaxTokens ?? (taskCode == "vehicle_chatbot" ? Math.Min(config.Model.MaxOutputTokens ?? 2500, 2500) : null),
            StopSequences = config.StopSequences,
            ResponseFormat = config.ResponseFormat,
            Priority = config.Priority,
            FallbackOrder = config.FallbackOrder,
            TimeoutSeconds = config.TimeoutSeconds,
            SystemPrompt = config.PromptTemplate?.SystemPrompt,
            UserPromptTemplate = config.PromptTemplate?.UserPromptTemplate,
            OutputSchema = config.PromptTemplate?.OutputSchema
        };
    }

    public async Task<AiProviderDto> CreateProviderAsync(UpsertAiProviderRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AiProvider();
        ApplyProvider(entity, request);
        _repository.AddProvider(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiProviderDto?> UpdateProviderAsync(long id, UpsertAiProviderRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetProviderByIdAsync(id, cancellationToken);
        if (entity is null) return null;
        ApplyProvider(entity, request);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiProviderKeyDto> CreateProviderKeyAsync(UpsertAiProviderKeyRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AiProviderKey();
        ApplyProviderKey(entity, request);
        _repository.AddProviderKey(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiProviderKeyDto?> UpdateProviderKeyAsync(long id, UpsertAiProviderKeyRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetProviderKeyByIdAsync(id, cancellationToken);
        if (entity is null) return null;
        ApplyProviderKey(entity, request);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiModelDto> CreateModelAsync(UpsertAiModelRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AiModel();
        ApplyModel(entity, request);
        _repository.AddModel(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiModelDto?> UpdateModelAsync(long id, UpsertAiModelRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetModelByIdAsync(id, cancellationToken);
        if (entity is null) return null;
        ApplyModel(entity, request);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<bool> DeleteModelAsync(long id, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetModelByIdAsync(id, cancellationToken);
        if (entity is null) return false;
        await _repository.RemoveModelAsync(entity, cancellationToken);
        // Delete references and the model atomically in one SaveChanges transaction.
        await _repository.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<AiTaskDto> CreateTaskAsync(UpsertAiTaskRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AiTask();
        ApplyTask(entity, request);
        _repository.AddTask(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiTaskDto?> UpdateTaskAsync(long id, UpsertAiTaskRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetTaskByIdAsync(id, cancellationToken);
        if (entity is null) return null;
        ApplyTask(entity, request);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiPromptTemplateDto> CreatePromptTemplateAsync(UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AiPromptTemplate();
        ApplyPromptTemplate(entity, request);
        _repository.AddPromptTemplate(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiPromptTemplateDto?> UpdatePromptTemplateAsync(long id, UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetPromptTemplateByIdAsync(id, cancellationToken);
        if (entity is null) return null;
        ApplyPromptTemplate(entity, request);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiTaskConfigDto> CreateTaskConfigAsync(UpsertAiTaskConfigRequest request, CancellationToken cancellationToken = default)
    {
        var entity = new AiTaskConfig();
        ApplyTaskConfig(entity, request);
        await ValidateChatbotAsync(entity, request.IsActive, cancellationToken);
        _repository.AddTaskConfig(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiTaskConfigDto?> UpdateTaskConfigAsync(long id, UpsertAiTaskConfigRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetTaskConfigByIdAsync(id, cancellationToken);
        if (entity is null) return null;
        var candidate = new AiTaskConfig();
        ApplyTaskConfig(candidate, request);
        await ValidateChatbotAsync(candidate, request.IsActive, cancellationToken);
        ApplyTaskConfig(entity, request);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiModelTestResponse?> TestTaskConfigAsync(long id, string? prompt, CancellationToken cancellationToken = default)
    {
        var config = await _repository.GetTaskConfigWithDetailsAsync(id, cancellationToken);
        if (config is null || config.Task is null || config.Provider is null || config.Model is null)
            return null;

        var providerKey = config.ProviderKey ?? await _repository.FindActiveProviderKeyAsync(config.ProviderId, cancellationToken);

        if (config.Task.Code == "vehicle_chatbot")
        {
            await ValidateChatbotAsync(config, true, cancellationToken);
        }

        return await _aiVehicleSearchClient.TestModelAsync(new AiModelTestRequest
        {
            Purpose = config.Task.Code,
            Provider = config.Provider.Code,
            Model = config.Model.ModelCode,
            Prompt = string.IsNullOrWhiteSpace(prompt) ? null : prompt,
            Temperature = (double)config.Temperature,
            TopP = (double)config.TopP,
            TopK = config.TopK,
            MaxTokens = config.MaxTokens ?? (config.Task.Code == "vehicle_chatbot" ? Math.Min(config.Model.MaxOutputTokens ?? 2500, 2500) : null),
            StopSequences = config.StopSequences,
            ApiKey = providerKey?.ApiKeyEncrypted,
            BaseUrl = config.Provider.BaseUrl,
            TimeoutSeconds = config.TimeoutSeconds,
            SystemPrompt = config.PromptTemplate?.SystemPrompt,
            UserPromptTemplate = config.PromptTemplate?.UserPromptTemplate,
            OutputSchema = config.PromptTemplate?.OutputSchema
        }, cancellationToken);
    }

    public async Task<AiModelTestResponse?> TestFallbackAsync(long id, string? prompt, CancellationToken cancellationToken = default)
    {
        var config = await _repository.GetTaskConfigWithDetailsAsync(id, cancellationToken);
        if (config?.Task is null) return null;
        if (config.Task.Code is not ("vehicle_chatbot" or "query_parser" or "vehicle_reranker" or "embedding"))
            throw new ValidationException(["Fallback test is not available for this AI task."]);
        var runtime = await GetRuntimeConfigAsync(config.Task.Code, cancellationToken);
        if (runtime is null || runtime.TaskConfigId != id || runtime.Configs.Count < 2)
            throw new ValidationException(["Select the primary config and add at least one active backup config."]);
        if (config.Task.Code == "embedding" && !runtime.Configs.Skip(1).Any(c =>
                c.Provider == runtime.Provider && c.Model == runtime.Model && c.ApiKeys.Count > 0 && c.IsAvailable))
            throw new ValidationException(["Embedding fallback requires a backup using the same provider and model to preserve the vector space."]);
        return await _aiVehicleSearchClient.TestModelAsync(new AiModelTestRequest
        {
            Purpose = config.Task.Code, Provider = runtime.Provider, Model = runtime.Model,
            Prompt = prompt, RuntimeConfig = runtime, SimulatePrimaryFailure = true
        }, cancellationToken);
    }

    private static void ApplyProvider(AiProvider entity, UpsertAiProviderRequest request)
    {
        entity.Code = request.Code.Trim();
        entity.Name = request.Name.Trim();
        entity.BaseUrl = request.BaseUrl?.Trim();
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private async Task ValidateChatbotAsync(AiTaskConfig config, bool requireKey, CancellationToken ct)
    {
        config.Task = await _repository.GetTaskByIdAsync(config.TaskId, ct);
        if (config.Task?.Code != "vehicle_chatbot") return;
        config.Provider = await _repository.GetProviderByIdAsync(config.ProviderId, ct);
        config.Model = await _repository.GetModelByIdAsync(config.ModelId, ct);
        config.ProviderKey = config.ProviderKeyId.HasValue ? await _repository.GetProviderKeyByIdAsync(config.ProviderKeyId.Value, ct) : null;
        config.PromptTemplate = config.PromptTemplateId.HasValue ? await _repository.GetPromptTemplateByIdAsync(config.PromptTemplateId.Value, ct) : null;
        var key = config.ProviderKeyId.HasValue ? config.ProviderKey : await _repository.FindActiveProviderKeyAsync(config.ProviderId, ct);
        var errors = ChatbotConfiguration.Errors(config, key, requireKey);
        if (errors.Count > 0) throw new ValidationException(errors);
        if (config.StepModel != null)
        {
            var models = await _repository.GetModelsAsync(ct);
            if (!models.Any(x => x.ProviderId == config.ProviderId && x.ModelCode == config.StepModel && x.IsEnabled && x.ModelType == "chat" && x.SupportsTools))
                throw new ValidationException(["Model lập bước phải hỗ trợ tools, được bật và thuộc cùng provider."]);
            if (config.Model?.SupportsTools != true)
                throw new ValidationException(["Model hoàn tất phải hỗ trợ tools khi cấu hình agent."]);
        }
    }

    private static void ApplyProviderKey(AiProviderKey entity, UpsertAiProviderKeyRequest request)
    {
        entity.ProviderId = request.ProviderId;
        entity.Name = request.Name.Trim();
        if (!string.IsNullOrWhiteSpace(request.ApiKey))
            entity.ApiKeyEncrypted = request.ApiKey.Trim();
        entity.IsActive = request.IsActive;
        entity.Priority = request.Priority;
        entity.DailyLimit = request.DailyLimit;
        entity.MonthlyLimit = request.MonthlyLimit;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private static void ApplyModel(AiModel entity, UpsertAiModelRequest request)
    {
        entity.ProviderId = request.ProviderId;
        entity.ModelCode = request.ModelCode.Trim();
        entity.DisplayName = request.DisplayName.Trim();
        entity.ModelType = request.ModelType.Trim();
        entity.ContextWindow = request.ContextWindow;
        entity.MaxOutputTokens = request.MaxOutputTokens;
        entity.SupportsJson = request.SupportsJson;
        entity.SupportsStreaming = request.SupportsStreaming;
        entity.SupportsTools = request.SupportsTools;
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private static void ApplyTask(AiTask entity, UpsertAiTaskRequest request)
    {
        entity.Code = request.Code.Trim();
        entity.Name = request.Name.Trim();
        entity.Description = request.Description?.Trim();
        entity.TaskType = request.TaskType.Trim();
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private static void ApplyPromptTemplate(AiPromptTemplate entity, UpsertAiPromptTemplateRequest request)
    {
        entity.TaskId = request.TaskId;
        entity.Name = request.Name.Trim();
        entity.Version = request.Version;
        entity.SystemPrompt = request.SystemPrompt;
        entity.UserPromptTemplate = request.UserPromptTemplate;
        entity.OutputSchema = request.OutputSchema;
        entity.IsActive = request.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private static void ApplyTaskConfig(AiTaskConfig entity, UpsertAiTaskConfigRequest request)
    {
        entity.StepModel = string.IsNullOrWhiteSpace(request.StepModel) ? null : request.StepModel.Trim();
        entity.TaskId = request.TaskId;
        entity.ProviderId = request.ProviderId;
        entity.ModelId = request.ModelId;
        entity.ProviderKeyId = request.ProviderKeyId;
        entity.PromptTemplateId = request.PromptTemplateId;
        entity.Temperature = request.Temperature;
        entity.TopP = request.TopP;
        entity.TopK = request.TopK;
        entity.MaxTokens = request.MaxTokens;
        entity.StopSequences = request.StopSequences;
        entity.ResponseFormat = request.ResponseFormat;
        entity.IsActive = request.IsActive;
        entity.Priority = request.Priority;
        entity.FallbackOrder = request.FallbackOrder;
        entity.TimeoutSeconds = request.TimeoutSeconds;
        entity.UpdatedAt = DateTime.UtcNow;
    }

    private static AiProviderDto ToDto(AiProvider entity) => new()
    {
        Id = entity.Id,
        Code = entity.Code,
        Name = entity.Name,
        BaseUrl = entity.BaseUrl,
        IsEnabled = entity.IsEnabled
    };

    private static AiProviderKeyDto ToDto(AiProviderKey entity) => new()
    {
        Id = entity.Id,
        ProviderId = entity.ProviderId,
        Name = entity.Name,
        HasKey = entity.ApiKeyEncrypted != string.Empty,
        IsActive = entity.IsActive,
        Priority = entity.Priority,
        DailyLimit = entity.DailyLimit,
        MonthlyLimit = entity.MonthlyLimit,
        LastTestStatus = entity.LastTestStatus,
        LastTestMessage = entity.LastTestMessage,
        LastTestedAt = entity.LastTestedAt
    };

    private static AiModelDto ToDto(AiModel entity) => new()
    {
        Id = entity.Id,
        ProviderId = entity.ProviderId,
        ModelCode = entity.ModelCode,
        DisplayName = entity.DisplayName,
        ModelType = entity.ModelType,
        ContextWindow = entity.ContextWindow,
        MaxOutputTokens = entity.MaxOutputTokens,
        SupportsJson = entity.SupportsJson,
        SupportsStreaming = entity.SupportsStreaming,
        SupportsTools = entity.SupportsTools,
        IsEnabled = entity.IsEnabled
    };

    private static AiTaskDto ToDto(AiTask entity) => new()
    {
        Id = entity.Id,
        Code = entity.Code,
        Name = entity.Name,
        Description = entity.Description,
        TaskType = entity.TaskType,
        IsEnabled = entity.IsEnabled
    };

    private static AiPromptTemplateDto ToDto(AiPromptTemplate entity) => new()
    {
        Id = entity.Id,
        TaskId = entity.TaskId,
        Name = entity.Name,
        Version = entity.Version,
        SystemPrompt = entity.SystemPrompt,
        UserPromptTemplate = entity.UserPromptTemplate,
        OutputSchema = entity.OutputSchema,
        IsActive = entity.IsActive
    };

    private static AiTaskConfigDto ToDto(AiTaskConfig entity) => new()
    {
        StepModel = entity.StepModel,
        Id = entity.Id,
        TaskId = entity.TaskId,
        ProviderId = entity.ProviderId,
        ModelId = entity.ModelId,
        ProviderKeyId = entity.ProviderKeyId,
        PromptTemplateId = entity.PromptTemplateId,
        Temperature = entity.Temperature,
        TopP = entity.TopP,
        TopK = entity.TopK,
        MaxTokens = entity.MaxTokens,
        StopSequences = entity.StopSequences,
        ResponseFormat = entity.ResponseFormat,
        IsActive = entity.IsActive,
        Priority = entity.Priority,
        FallbackOrder = entity.FallbackOrder,
        TimeoutSeconds = entity.TimeoutSeconds
    };
}
