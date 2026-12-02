using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Ai.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class AiSystemRepository : IAiSystemRepository
{
    private readonly AppDbContext _context;

    public AiSystemRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<IReadOnlyList<AiProvider>> GetProvidersAsync(CancellationToken cancellationToken = default)
    {
        return await _context.AiProviders.AsNoTracking().OrderBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiProviderKey>> GetProviderKeysAsync(CancellationToken cancellationToken = default)
    {
        return await _context.AiProviderKeys.AsNoTracking().OrderBy(x => x.ProviderId).ThenBy(x => x.Priority).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiModel>> GetModelsAsync(CancellationToken cancellationToken = default)
    {
        return await _context.AiModels.AsNoTracking().OrderBy(x => x.ProviderId).ThenBy(x => x.ModelCode).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiTask>> GetTasksAsync(CancellationToken cancellationToken = default)
    {
        return await _context.AiTasks.AsNoTracking().OrderBy(x => x.Code).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiPromptTemplate>> GetPromptTemplatesAsync(CancellationToken cancellationToken = default)
    {
        return await _context.AiPromptTemplates.AsNoTracking().OrderBy(x => x.TaskId).ThenBy(x => x.Name).ThenByDescending(x => x.Version).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AiTaskConfig>> GetTaskConfigsAsync(CancellationToken cancellationToken = default)
    {
        return await _context.AiTaskConfigs.AsNoTracking().OrderBy(x => x.TaskId).ThenBy(x => x.Priority).ToListAsync(cancellationToken);
    }

    public async Task<AiProvider?> GetProviderByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiProviders.FindAsync([id], cancellationToken);
    }

    public async Task<AiProviderKey?> GetProviderKeyByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiProviderKeys.FindAsync([id], cancellationToken);
    }

    public async Task<AiModel?> GetModelByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiModels.FindAsync([id], cancellationToken);
    }

    public async Task<AiTask?> GetTaskByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiTasks.FindAsync([id], cancellationToken);
    }

    public async Task<AiPromptTemplate?> GetPromptTemplateByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiPromptTemplates.FindAsync([id], cancellationToken);
    }

    public async Task<AiTaskConfig?> GetTaskConfigByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiTaskConfigs.FindAsync([id], cancellationToken);
    }

    public async Task<AiTaskConfig?> GetTaskConfigWithDetailsAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.AiTaskConfigs
            .Include(x => x.Task)
            .Include(x => x.Provider)
            .Include(x => x.Model)
            .Include(x => x.ProviderKey)
            .Include(x => x.PromptTemplate)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
    }

    public async Task<AiTaskConfig?> GetActiveTaskConfigAsync(string taskCode, CancellationToken cancellationToken = default)
        => (await GetActiveTaskConfigsAsync(taskCode, cancellationToken)).FirstOrDefault();

    public async Task<IReadOnlyList<AiTaskConfig>> GetActiveTaskConfigsAsync(string taskCode, CancellationToken cancellationToken = default)
    {
        return await _context.AiTaskConfigs
            .AsNoTracking()
            .Include(x => x.Task)
            .Include(x => x.Provider)
            .Include(x => x.Model)
            .Include(x => x.ProviderKey)
            .Include(x => x.PromptTemplate)
            .Where(x => x.IsActive && x.Task != null && x.Task.Code == taskCode && x.Task.IsEnabled && x.Provider != null && x.Provider.IsEnabled && x.Model != null && x.Model.IsEnabled)
            .OrderBy(x => x.Priority)
            .ThenBy(x => x.FallbackOrder)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<AiProviderKey?> FindActiveProviderKeyAsync(long providerId, CancellationToken cancellationToken = default)
    {
        return await _context.AiProviderKeys
            .AsNoTracking()
            .Where(x => x.ProviderId == providerId && x.IsActive && x.ApiKeyEncrypted != string.Empty)
            .OrderBy(x => x.Priority)
            .ThenBy(x => x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public void AddProvider(AiProvider entity)
    {
        _context.AiProviders.Add(entity);
    }

    public void AddProviderKey(AiProviderKey entity)
    {
        _context.AiProviderKeys.Add(entity);
    }

    public void AddModel(AiModel entity)
    {
        _context.AiModels.Add(entity);
    }

    public async Task RemoveModelAsync(AiModel entity, CancellationToken cancellationToken = default)
    {
        var configs = await _context.AiTaskConfigs
            .Where(x => x.ModelId == entity.Id || (x.ProviderId == entity.ProviderId && x.StepModel == entity.ModelCode))
            .ToListAsync(cancellationToken);
        foreach (var config in configs)
        {
            if (config.ModelId == entity.Id)
                _context.AiTaskConfigs.Remove(config);
            else
            {
                config.StepModel = null;
                config.UpdatedAt = DateTime.UtcNow;
            }
        }
        _context.AiModels.Remove(entity);
    }

    public void AddTask(AiTask entity)
    {
        _context.AiTasks.Add(entity);
    }

    public void AddPromptTemplate(AiPromptTemplate entity)
    {
        _context.AiPromptTemplates.Add(entity);
    }

    public void AddTaskConfig(AiTaskConfig entity)
    {
        _context.AiTaskConfigs.Add(entity);
    }

    public async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return await _context.SaveChangesAsync(cancellationToken);
    }
}
