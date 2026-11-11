using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Contracts.Interfaces;

public interface IContractService
{
    Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default);
    Task<Contract> CreateExtensionAsync(long previousContractId, int additionalDays, long createdBy, CancellationToken cancellationToken = default);
    Task<bool> CancelPendingExtensionAsync(long contractId, string? reason, CancellationToken cancellationToken = default);
    Task<bool> CancelPendingExtensionForBookingAsync(long bookingId, string? reason, CancellationToken cancellationToken = default);
    Task SendForSigningAsync(long contractId, long senderId, CancellationToken cancellationToken = default);
    Task SendViewOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default);
    Task<ContractContentDto> VerifyViewOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default);
    Task<ContractContentDto> VerifyViewPinAsync(long contractId, long userId, string pinCode, CancellationToken cancellationToken = default);
    Task<ContractContentDto> GetContentWithGrantAsync(long contractId, long userId, CancellationToken cancellationToken = default);
    Task EnsureViewGrantedAsync(long contractId, long userId, CancellationToken cancellationToken = default);
    Task SendSignOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default);
    Task VerifySignOtpAsync(long contractId, long userId, string otp, string? ipAddress = null, CancellationToken cancellationToken = default);
    Task<ContractContentDto> GetContentAsync(long contractId, CancellationToken cancellationToken = default);
    Task<byte[]> ExportPdfAsync(long contractId, CancellationToken cancellationToken = default);
    Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default);
    Task CancelLiveForBookingAsync(long bookingId, string reason, long? cancelledBy, CancellationToken cancellationToken = default);
    Task CompleteLiveForBookingAsync(long bookingId, long? completedBy, CancellationToken cancellationToken = default);
    Task CancelContractAsync(long contractId, long cancelledBy, string reason, CancellationToken cancellationToken = default);
}