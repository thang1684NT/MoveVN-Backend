using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Api.Filters;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.Ai.Interfaces;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[Route("api/admin/ai")]
public class AiController : BaseApiController
{
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;
    private readonly IAiSystemService _aiSystemService;

    public AiController(IAiVehicleSearchClient aiVehicleSearchClient, IAiSystemService aiSystemService)
    {
        _aiVehicleSearchClient = aiVehicleSearchClient;
        _aiSystemService = aiSystemService;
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

    [HttpPost("task-configs/{id:long}/test-fallback")]
    public async Task<ActionResult<ApiResponse<AiModelTestResponse>>> TestFallback(long id, [FromBody] string? prompt, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.TestFallbackAsync(id, prompt, cancellationToken);
        if (response is null) return NotFoundResponse<AiModelTestResponse>("AI task config not found.");
        return Success(response);
    }

    [HttpGet("system-config")]
    public async Task<ActionResult<ApiResponse<AiSystemConfigResponse>>> GetSystemConfig(CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.GetSystemConfigAsync(cancellationToken));
    }

    [AllowAnonymous]
    [InternalApiKey]
    [HttpGet("runtime-config/{taskCode}")]
    public async Task<ActionResult<ApiResponse<AiRuntimeTaskConfigResponse>>> GetRuntimeConfig(
        string taskCode,
        CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.GetRuntimeConfigAsync(taskCode, cancellationToken);
        if (response is null)
            return NotFoundResponse<AiRuntimeTaskConfigResponse>("Active AI runtime config not found.");
        return Success(response);
    }

    [HttpPost("providers")]
    public async Task<ActionResult<ApiResponse<AiProviderDto>>> CreateProvider(UpsertAiProviderRequest request, CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.CreateProviderAsync(request, cancellationToken));
    }

    [HttpPut("providers/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiProviderDto>>> UpdateProvider(long id, UpsertAiProviderRequest request, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.UpdateProviderAsync(id, request, cancellationToken);
        if (response is null) return NotFoundResponse<AiProviderDto>("AI provider not found.");
        return Success(response);
    }

    [HttpPost("provider-keys")]
    public async Task<ActionResult<ApiResponse<AiProviderKeyDto>>> CreateProviderKey(UpsertAiProviderKeyRequest request, CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.CreateProviderKeyAsync(request, cancellationToken));
    }

    [HttpPut("provider-keys/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiProviderKeyDto>>> UpdateProviderKey(long id, UpsertAiProviderKeyRequest request, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.UpdateProviderKeyAsync(id, request, cancellationToken);
        if (response is null) return NotFoundResponse<AiProviderKeyDto>("AI provider key not found.");
        return Success(response);
    }

    [HttpPost("models")]
    public async Task<ActionResult<ApiResponse<AiModelDto>>> CreateModel(UpsertAiModelRequest request, CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.CreateModelAsync(request, cancellationToken));
    }

    [HttpPut("models/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiModelDto>>> UpdateModel(long id, UpsertAiModelRequest request, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.UpdateModelAsync(id, request, cancellationToken);
        if (response is null) return NotFoundResponse<AiModelDto>("AI model not found.");
        return Success(response);
    }

    [HttpDelete("models/{id:long}")]
    public async Task<ActionResult<ApiResponse<bool>>> DeleteModel(long id, CancellationToken cancellationToken)
    {
        if (!await _aiSystemService.DeleteModelAsync(id, cancellationToken))
            return NotFoundResponse<bool>("AI model not found.");
        return Success(true);
    }

    [HttpPost("tasks")]
    public async Task<ActionResult<ApiResponse<AiTaskDto>>> CreateTask(UpsertAiTaskRequest request, CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.CreateTaskAsync(request, cancellationToken));
    }

    [HttpPut("tasks/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiTaskDto>>> UpdateTask(long id, UpsertAiTaskRequest request, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.UpdateTaskAsync(id, request, cancellationToken);
        if (response is null) return NotFoundResponse<AiTaskDto>("AI task not found.");
        return Success(response);
    }

    [HttpPost("prompt-templates")]
    public async Task<ActionResult<ApiResponse<AiPromptTemplateDto>>> CreatePromptTemplate(UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.CreatePromptTemplateAsync(request, cancellationToken));
    }

    [HttpPut("prompt-templates/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiPromptTemplateDto>>> UpdatePromptTemplate(long id, UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.UpdatePromptTemplateAsync(id, request, cancellationToken);
        if (response is null) return NotFoundResponse<AiPromptTemplateDto>("AI prompt template not found.");
        return Success(response);
    }

    [HttpPost("task-configs")]
    public async Task<ActionResult<ApiResponse<AiTaskConfigDto>>> CreateTaskConfig(UpsertAiTaskConfigRequest request, CancellationToken cancellationToken)
    {
        return Success(await _aiSystemService.CreateTaskConfigAsync(request, cancellationToken));
    }

    [HttpPut("task-configs/{id:long}")]
    public async Task<ActionResult<ApiResponse<AiTaskConfigDto>>> UpdateTaskConfig(long id, UpsertAiTaskConfigRequest request, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.UpdateTaskConfigAsync(id, request, cancellationToken);
        if (response is null) return NotFoundResponse<AiTaskConfigDto>("AI task config not found.");
        return Success(response);
    }

    [HttpPost("task-configs/{id:long}/test")]
    public async Task<ActionResult<ApiResponse<AiModelTestResponse>>> TestTaskConfig(long id, [FromBody] string? prompt, CancellationToken cancellationToken)
    {
        var response = await _aiSystemService.TestTaskConfigAsync(id, prompt, cancellationToken);
        if (response is null) return NotFoundResponse<AiModelTestResponse>("AI task config not found.");
        return Success(response);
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
}
