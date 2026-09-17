using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Ai.DTOs;

namespace MoveVN.Api.Controllers.Admin;

[Authorize(Roles = "Admin")]
[Route("api/admin/ai")]
public class AiController : BaseApiController
{
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;

    public AiController(IAiVehicleSearchClient aiVehicleSearchClient)
    {
        _aiVehicleSearchClient = aiVehicleSearchClient;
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
}
