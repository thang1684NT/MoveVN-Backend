using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Ai.Interfaces;
using MoveVN.Domain.Entities;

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
        var config = await _repository.GetActiveTaskConfigAsync(taskCode, cancellationToken);
        if (config is null || config.Task is null || config.Provider is null || config.Model is null)
            return null;

        var providerKey = config.ProviderKey ?? await _repository.FindActiveProviderKeyAsync(config.ProviderId, cancellationToken);
        var providerKeyAutoSelected = config.ProviderKey is null;

        return new AiRuntimeTaskConfigResponse
        {
            TaskConfigId = config.Id,
            TaskCode = config.Task.Code,
            TaskType = config.Task.TaskType,
            Provider = config.Provider.Code,
            BaseUrl = config.Provider.BaseUrl,
            Model = config.Model.ModelCode,
            ProviderKeyId = providerKey?.Id,
            ProviderKeyName = providerKey?.Name,
            ProviderKeyAutoSelected = providerKeyAutoSelected,
            ApiKey = providerKey?.ApiKeyEncrypted,
            Temperature = config.Temperature,
            TopP = config.TopP,
            TopK = config.TopK,
            MaxTokens = config.MaxTokens,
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
        _repository.AddTaskConfig(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<AiTaskConfigDto?> UpdateTaskConfigAsync(long id, UpsertAiTaskConfigRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetTaskConfigByIdAsync(id, cancellationToken);
        if (entity is null) return null;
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

        return await _aiVehicleSearchClient.TestModelAsync(new AiModelTestRequest
        {
            Purpose = config.Task.Code,
            Provider = config.Provider.Code,
            Model = config.Model.ModelCode,
            Prompt = string.IsNullOrWhiteSpace(prompt) ? null : prompt,
            Temperature = (double)config.Temperature,
            TopP = (double)config.TopP,
            TopK = config.TopK,
            MaxTokens = config.MaxTokens,
            StopSequences = config.StopSequences,
            ApiKey = providerKey?.ApiKeyEncrypted,
            BaseUrl = config.Provider.BaseUrl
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
