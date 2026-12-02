using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Ai.Interfaces;

public interface IAiSystemRepository
{
    Task<IReadOnlyList<AiProvider>> GetProvidersAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiProviderKey>> GetProviderKeysAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiModel>> GetModelsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiTask>> GetTasksAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiPromptTemplate>> GetPromptTemplatesAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiTaskConfig>> GetTaskConfigsAsync(CancellationToken cancellationToken = default);

    Task<AiProvider?> GetProviderByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<AiProviderKey?> GetProviderKeyByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<AiModel?> GetModelByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<AiTask?> GetTaskByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<AiPromptTemplate?> GetPromptTemplateByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<AiTaskConfig?> GetTaskConfigByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<AiTaskConfig?> GetTaskConfigWithDetailsAsync(long id, CancellationToken cancellationToken = default);
    Task<AiTaskConfig?> GetActiveTaskConfigAsync(string taskCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AiTaskConfig>> GetActiveTaskConfigsAsync(string taskCode, CancellationToken cancellationToken = default);
    Task<AiProviderKey?> FindActiveProviderKeyAsync(long providerId, CancellationToken cancellationToken = default);

    void AddProvider(AiProvider entity);
    void AddProviderKey(AiProviderKey entity);
    void AddModel(AiModel entity);
    Task RemoveModelAsync(AiModel entity, CancellationToken cancellationToken = default);
    void AddTask(AiTask entity);
    void AddPromptTemplate(AiPromptTemplate entity);
    void AddTaskConfig(AiTaskConfig entity);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
