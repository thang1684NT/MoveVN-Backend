using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Contracts.Interfaces;

public interface IExtensionRequestRepository
{
    Task<ExtensionRequest?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<ExtensionRequest?> GetPendingByBookingAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<ExtensionRequest>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default);
    Task AddAsync(ExtensionRequest request, CancellationToken cancellationToken = default);
    void Update(ExtensionRequest request);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
