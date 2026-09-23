using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Contracts.Interfaces;

public interface IContractRepository
{
    Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<Contract?> GetByIdAsNoTrackingAsync(long id, CancellationToken cancellationToken = default);
    Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<Contract?> GetLatestByBookingAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<bool> HasLiveContractAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<Contract>> GetActiveByBookingAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<ContractSnapshotSource> GetSnapshotSourceAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<string?> GetUserEmailByIdAsync(long userId, CancellationToken cancellationToken = default);
    Task AddAsync(Contract contract, CancellationToken cancellationToken = default);
    void Update(Contract contract);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}