using MoveVN.Application.Modules.Contracts.DTOs;

namespace MoveVN.Application.Modules.Contracts.Interfaces;

public interface IExtensionRequestService
{
    Task<ExtensionRequestResponse> CreateAsync(long bookingId, int additionalDays, string? note, long customerId, CancellationToken cancellationToken = default);
    Task<List<ExtensionRequestResponse>> GetByBookingAsync(long bookingId, long userId, CancellationToken cancellationToken = default);
    Task<ExtensionRequestResponse> ApproveAsync(long id, long ownerId, CancellationToken cancellationToken = default);
    Task<ExtensionRequestResponse> RejectAsync(long id, long ownerId, string reason, CancellationToken cancellationToken = default);
}
