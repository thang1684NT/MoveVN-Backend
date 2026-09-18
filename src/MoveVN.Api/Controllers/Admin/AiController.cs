using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[Route("api/admin/ai")]
public class AiController : BaseApiController
{
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;
    private readonly AppDbContext _dbContext;
    private readonly IConfiguration _configuration;

    public AiController(IAiVehicleSearchClient aiVehicleSearchClient, AppDbContext dbContext, IConfiguration configuration)
    {
        _aiVehicleSearchClient = aiVehicleSearchClient;
        _dbContext = dbContext;
        _configuration = configuration;
    }

    [HttpGet("health")]
    public async Task<ActionResult<ApiResponse<AiHealthResponse>>> GetHealth(CancellationToken cancellationToken)
    {
        return Success(await _aiVehicleSearchClient.GetHealthAsync(cancellationToken));
    }

    [HttpPost("models/test")]
    public async Task<ActionResult<ApiResponse<AiModelTestResponse>>> TestModel(
        AiModelTestRequest request,
        CancellationToken cancellationToken)
    {
        return Success(await _aiVehicleSearchClient.TestModelAsync(request, cancellationToken));
    }

    [HttpGet("system-config")]
    public async Task<ActionResult<ApiResponse<AiSystemConfigResponse>>> GetSystemConfig(CancellationToken cancellationToken)
    {
        var response = new AiSystemConfigResponse
        {
            Providers = await _dbContext.AiProviders.AsNoTracking().OrderBy(x => x.Code).Select(x => new AiProviderDto
            {
                Id = x.Id,
                Code = x.Code,
                Name = x.Name,
                BaseUrl = x.BaseUrl,
                IsEnabled = x.IsEnabled
            }).ToListAsync(cancellationToken),
            ProviderKeys = await _dbContext.AiProviderKeys.AsNoTracking().OrderBy(x => x.ProviderId).ThenBy(x => x.Priority).Select(x => new AiProviderKeyDto
            {
                Id = x.Id,
                ProviderId = x.ProviderId,
                Name = x.Name,
                HasKey = x.ApiKeyEncrypted != string.Empty,
                IsActive = x.IsActive,
                Priority = x.Priority,
                DailyLimit = x.DailyLimit,
                MonthlyLimit = x.MonthlyLimit,
                LastTestStatus = x.LastTestStatus,
                LastTestMessage = x.LastTestMessage,
                LastTestedAt = x.LastTestedAt
            }).ToListAsync(cancellationToken),
            Models = await _dbContext.AiModels.AsNoTracking().OrderBy(x => x.ProviderId).ThenBy(x => x.ModelCode).Select(x => new AiModelDto
            {
                Id = x.Id,
                ProviderId = x.ProviderId,
                ModelCode = x.ModelCode,
                DisplayName = x.DisplayName,
                ModelType = x.ModelType,
                ContextWindow = x.ContextWindow,
                MaxOutputTokens = x.MaxOutputTokens,
                SupportsJson = x.SupportsJson,
                SupportsStreaming = x.SupportsStreaming,
                SupportsTools = x.SupportsTools,
                IsEnabled = x.IsEnabled
            }).ToListAsync(cancellationToken),
            Tasks = await _dbContext.AiTasks.AsNoTracking().OrderBy(x => x.Code).Select(x => new AiTaskDto
            {
                Id = x.Id,
                Code = x.Code,
                Name = x.Name,
                Description = x.Description,
                TaskType = x.TaskType,
                IsEnabled = x.IsEnabled
            }).ToListAsync(cancellationToken),
            PromptTemplates = await _dbContext.AiPromptTemplates.AsNoTracking().OrderBy(x => x.TaskId).ThenBy(x => x.Name).ThenByDescending(x => x.Version).Select(x => new AiPromptTemplateDto
            {
                Id = x.Id,
                TaskId = x.TaskId,
                Name = x.Name,
                Version = x.Version,
                SystemPrompt = x.SystemPrompt,
                UserPromptTemplate = x.UserPromptTemplate,
                OutputSchema = x.OutputSchema,
                IsActive = x.IsActive
            }).ToListAsync(cancellationToken),
            TaskConfigs = await _dbContext.AiTaskConfigs.AsNoTracking().OrderBy(x => x.TaskId).ThenBy(x => x.Priority).Select(x => new AiTaskConfigDto
            {
                Id = x.Id,
                TaskId = x.TaskId,
                ProviderId = x.ProviderId,
                ModelId = x.ModelId,
                ProviderKeyId = x.ProviderKeyId,
                PromptTemplateId = x.PromptTemplateId,
                Temperature = x.Temperature,
                TopP = x.TopP,
                TopK = x.TopK,
                MaxTokens = x.MaxTokens,
                StopSequences = x.StopSequences,
                ResponseFormat = x.ResponseFormat,
                IsActive = x.IsActive,
                Priority = x.Priority,
                FallbackOrder = x.FallbackOrder,
                TimeoutSeconds = x.TimeoutSeconds
            }).ToListAsync(cancellationToken)
        };

        return Success(response);
    }

    [AllowAnonymous]
    [HttpGet("runtime-config/{taskCode}")]
    public async Task<ActionResult<ApiResponse<AiRuntimeTaskConfigResponse>>> GetRuntimeConfig(
        string taskCode,
        [FromHeader(Name = "X-API-Key")] string? apiKey,
        CancellationToken cancellationToken)
    {
        var expectedKey = _configuration["AI_SEARCH_API_KEY"] ?? _configuration["AI_VERIFICATION_API_KEY"];
        if (string.IsNullOrWhiteSpace(expectedKey) || apiKey != expectedKey)
            return Unauthorized(ApiResponse<AiRuntimeTaskConfigResponse>.Failed("401", "Invalid internal API key."));

        var config = await _dbContext.AiTaskConfigs
            .Include(x => x.Task)
            .Include(x => x.Provider)
            .Include(x => x.Model)
            .Include(x => x.ProviderKey)
            .Include(x => x.PromptTemplate)
            .Where(x => x.IsActive && x.Task != null && x.Task.Code == taskCode && x.Task.IsEnabled && x.Provider != null && x.Provider.IsEnabled && x.Model != null && x.Model.IsEnabled)
            .OrderBy(x => x.Priority)
            .ThenBy(x => x.FallbackOrder)
            .FirstOrDefaultAsync(cancellationToken);

        if (config is null || config.Task is null || config.Provider is null || config.Model is null)
            return NotFoundResponse<AiRuntimeTaskConfigResponse>("Active AI runtime config not found.");

        var providerKey = config.ProviderKey;
        var providerKeyAutoSelected = false;
        if (providerKey is null)
        {
            providerKeyAutoSelected = true;
            providerKey = await _dbContext.AiProviderKeys
                .AsNoTracking()
                .Where(x => x.ProviderId == config.ProviderId && x.IsActive && x.ApiKeyEncrypted != string.Empty)
                .OrderBy(x => x.Priority)
                .ThenBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        return Success(new AiRuntimeTaskConfigResponse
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
        });
    }

    [HttpPost("providers")]
    public async Task<ActionResult<ApiResponse<AiProviderDto>>> CreateProvider(UpsertAiProviderRequest request, CancellationToken cancellationToken)
    {
        var entity = new AiProvider();
        ApplyProvider(entity, request);
        _dbContext.AiProviders.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPut("providers/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiProviderDto>>> UpdateProvider(long id, UpsertAiProviderRequest request, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.AiProviders.FindAsync([id], cancellationToken);
        if (entity is null) return NotFoundResponse<AiProviderDto>("AI provider not found.");
        ApplyProvider(entity, request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPost("provider-keys")]
    public async Task<ActionResult<ApiResponse<AiProviderKeyDto>>> CreateProviderKey(UpsertAiProviderKeyRequest request, CancellationToken cancellationToken)
    {
        var entity = new AiProviderKey();
        ApplyProviderKey(entity, request);
        _dbContext.AiProviderKeys.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPut("provider-keys/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiProviderKeyDto>>> UpdateProviderKey(long id, UpsertAiProviderKeyRequest request, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.AiProviderKeys.FindAsync([id], cancellationToken);
        if (entity is null) return NotFoundResponse<AiProviderKeyDto>("AI provider key not found.");
        ApplyProviderKey(entity, request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPost("models")]
    public async Task<ActionResult<ApiResponse<AiModelDto>>> CreateModel(UpsertAiModelRequest request, CancellationToken cancellationToken)
    {
        var entity = new AiModel();
        ApplyModel(entity, request);
        _dbContext.AiModels.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPut("models/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiModelDto>>> UpdateModel(long id, UpsertAiModelRequest request, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.AiModels.FindAsync([id], cancellationToken);
        if (entity is null) return NotFoundResponse<AiModelDto>("AI model not found.");
        ApplyModel(entity, request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPost("tasks")]
    public async Task<ActionResult<ApiResponse<AiTaskDto>>> CreateTask(UpsertAiTaskRequest request, CancellationToken cancellationToken)
    {
        var entity = new AiTask();
        ApplyTask(entity, request);
        _dbContext.AiTasks.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPut("tasks/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiTaskDto>>> UpdateTask(long id, UpsertAiTaskRequest request, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.AiTasks.FindAsync([id], cancellationToken);
        if (entity is null) return NotFoundResponse<AiTaskDto>("AI task not found.");
        ApplyTask(entity, request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPost("prompt-templates")]
    public async Task<ActionResult<ApiResponse<AiPromptTemplateDto>>> CreatePromptTemplate(UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken)
    {
        var entity = new AiPromptTemplate();
        ApplyPromptTemplate(entity, request);
        _dbContext.AiPromptTemplates.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPut("prompt-templates/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiPromptTemplateDto>>> UpdatePromptTemplate(long id, UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.AiPromptTemplates.FindAsync([id], cancellationToken);
        if (entity is null) return NotFoundResponse<AiPromptTemplateDto>("AI prompt template not found.");
        ApplyPromptTemplate(entity, request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPost("task-configs")]
    public async Task<ActionResult<ApiResponse<AiTaskConfigDto>>> CreateTaskConfig(UpsertAiTaskConfigRequest request, CancellationToken cancellationToken)
    {
        var entity = new AiTaskConfig();
        ApplyTaskConfig(entity, request);
        _dbContext.AiTaskConfigs.Add(entity);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPut("task-configs/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiTaskConfigDto>>> UpdateTaskConfig(long id, UpsertAiTaskConfigRequest request, CancellationToken cancellationToken)
    {
        var entity = await _dbContext.AiTaskConfigs.FindAsync([id], cancellationToken);
        if (entity is null) return NotFoundResponse<AiTaskConfigDto>("AI task config not found.");
        ApplyTaskConfig(entity, request);
        await _dbContext.SaveChangesAsync(cancellationToken);
        return Success(ToDto(entity));
    }

    [HttpPost("task-configs/{id:long}/test")]
    public async Task<ActionResult<ApiResponse<AiModelTestResponse>>> TestTaskConfig(long id, [FromBody] string? prompt, CancellationToken cancellationToken)
    {
        var config = await _dbContext.AiTaskConfigs
            .Include(x => x.Task)
            .Include(x => x.Provider)
            .Include(x => x.Model)
            .Include(x => x.ProviderKey)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (config is null || config.Task is null || config.Provider is null || config.Model is null)
            return NotFoundResponse<AiModelTestResponse>("AI task config not found.");

        var providerKey = config.ProviderKey;
        if (providerKey is null)
        {
            providerKey = await _dbContext.AiProviderKeys
                .AsNoTracking()
                .Where(x => x.ProviderId == config.ProviderId && x.IsActive && x.ApiKeyEncrypted != string.Empty)
                .OrderBy(x => x.Priority)
                .ThenBy(x => x.Id)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var result = await _aiVehicleSearchClient.TestModelAsync(new AiModelTestRequest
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
        return Success(result);
    }

    [HttpPost("vehicles/{vehicleId:long}/reindex")]
    public async Task<ActionResult<ApiResponse<AiVehicleReindexResponse>>> ReindexVehicle(
        long vehicleId,
        CancellationToken cancellationToken)
    {
        return Success(await _aiVehicleSearchClient.ReindexVehicleAsync(vehicleId, cancellationToken));
    }

    [HttpPost("vehicles/reindex-batch")]
    public async Task<ActionResult<ApiResponse<AiVehicleBatchReindexResponse>>> ReindexVehicles(
        AiVehicleBatchReindexRequest request,
        CancellationToken cancellationToken)
    {
        return Success(await _aiVehicleSearchClient.ReindexVehiclesAsync(request, cancellationToken));
    }

    private ActionResult<ApiResponse<T>> NotFoundResponse<T>(string message)
    {
        return NotFound(ApiResponse<T>.Failed("404", message));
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
