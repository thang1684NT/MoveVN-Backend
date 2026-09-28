namespace MoveVN.Application.Modules.Contracts.Interfaces;

public interface IContractViewGrantService
{
    Task GrantAsync(long userId, long contractId, CancellationToken cancellationToken = default);
    Task<bool> HasAsync(long userId, long contractId, CancellationToken cancellationToken = default);
}