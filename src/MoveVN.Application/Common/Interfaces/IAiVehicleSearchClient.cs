using MoveVN.Application.Modules.Ai.DTOs;

namespace MoveVN.Application.Common.Interfaces;

public interface IAiVehicleSearchClient
{
    Task<AiParsedVehicleQuery> ParseVehicleQueryAsync(
        string query,
        CancellationToken cancellationToken = default);

    Task<AiVehicleSearchResponse> SearchVehiclesAsync(
        AiVehicleSearchRequest request,
        CancellationToken cancellationToken = default);

    Task<AiModelTestResponse> TestModelAsync(
        AiModelTestRequest request,
        CancellationToken cancellationToken = default);

    Task<AiVehicleReindexResponse> ReindexVehicleAsync(
        long vehicleId,
        CancellationToken cancellationToken = default);

    Task<AiVehicleBatchReindexResponse> ReindexVehiclesAsync(
        AiVehicleBatchReindexRequest request,
        CancellationToken cancellationToken = default);

    Task<AiVehicleDescriptionSuggestionResponse> GenerateVehicleDescriptionAsync(
        AiVehicleDescriptionSuggestionRequest request,
        CancellationToken cancellationToken = default);

    Task<AiHealthResponse> GetHealthAsync(CancellationToken cancellationToken = default);
}
