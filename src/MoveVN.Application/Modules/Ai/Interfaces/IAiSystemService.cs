using MoveVN.Application.Modules.Ai.DTOs;

namespace MoveVN.Application.Modules.Ai.Interfaces;

public interface IAiSystemService
{
    Task<AiSystemConfigResponse> GetSystemConfigAsync(CancellationToken cancellationToken = default);
    Task<AiRuntimeTaskConfigResponse?> GetRuntimeConfigAsync(string taskCode, CancellationToken cancellationToken = default);

    Task<AiProviderDto> CreateProviderAsync(UpsertAiProviderRequest request, CancellationToken cancellationToken = default);
    Task<AiProviderDto?> UpdateProviderAsync(long id, UpsertAiProviderRequest request, CancellationToken cancellationToken = default);

    Task<AiProviderKeyDto> CreateProviderKeyAsync(UpsertAiProviderKeyRequest request, CancellationToken cancellationToken = default);
    Task<AiProviderKeyDto?> UpdateProviderKeyAsync(long id, UpsertAiProviderKeyRequest request, CancellationToken cancellationToken = default);

    Task<AiModelDto> CreateModelAsync(UpsertAiModelRequest request, CancellationToken cancellationToken = default);
    Task<AiModelDto?> UpdateModelAsync(long id, UpsertAiModelRequest request, CancellationToken cancellationToken = default);
    Task<bool> DeleteModelAsync(long id, CancellationToken cancellationToken = default);

    Task<AiTaskDto> CreateTaskAsync(UpsertAiTaskRequest request, CancellationToken cancellationToken = default);
    Task<AiTaskDto?> UpdateTaskAsync(long id, UpsertAiTaskRequest request, CancellationToken cancellationToken = default);

    Task<AiPromptTemplateDto> CreatePromptTemplateAsync(UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken = default);
    Task<AiPromptTemplateDto?> UpdatePromptTemplateAsync(long id, UpsertAiPromptTemplateRequest request, CancellationToken cancellationToken = default);

    Task<AiTaskConfigDto> CreateTaskConfigAsync(UpsertAiTaskConfigRequest request, CancellationToken cancellationToken = default);
    Task<AiTaskConfigDto?> UpdateTaskConfigAsync(long id, UpsertAiTaskConfigRequest request, CancellationToken cancellationToken = default);

    Task<AiModelTestResponse?> TestTaskConfigAsync(long id, string? prompt, CancellationToken cancellationToken = default);
    Task<AiModelTestResponse?> TestFallbackAsync(long id, string? prompt, CancellationToken cancellationToken = default);
}
