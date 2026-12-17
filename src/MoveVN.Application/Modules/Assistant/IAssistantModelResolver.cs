namespace MoveVN.Application.Modules.Assistant;

public sealed record AssistantModelIdentity(int BrandId, int ModelId);

public interface IAssistantModelResolver
{
    Task<AssistantModelIdentity?> ResolveAsync(string? keyword, string vehicleType, CancellationToken ct);
}
