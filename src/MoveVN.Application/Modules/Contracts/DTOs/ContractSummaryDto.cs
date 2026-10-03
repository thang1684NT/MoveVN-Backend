using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Contracts.DTOs;

/// <summary>
/// Safe API projection of a Contract. Intentionally omits DataSnapshotJson,
/// VerificationCode and signer IPs, which must not leave the server.
/// </summary>
public class ContractSummaryDto
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string ContractNumber { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public DateTime? SentAt { get; set; }
    public long OwnerId { get; set; }
    public string OwnerSignStatus { get; set; } = string.Empty;
    public DateTime? OwnerSignedAt { get; set; }
    public long CustomerId { get; set; }
    public string CustomerSignStatus { get; set; } = string.Empty;
    public DateTime? CustomerSignedAt { get; set; }
    public string SignMethod { get; set; } = string.Empty;
    public long? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public long? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public long? CompletedBy { get; set; }
    public DateTime? CompletedAt { get; set; }

    public static ContractSummaryDto From(Contract contract) => new()
    {
        Id = contract.Id,
        BookingId = contract.BookingId,
        ContractNumber = contract.ContractNumber,
        Version = contract.Version,
        Status = contract.Status,
        SentAt = contract.SentAt,
        OwnerId = contract.OwnerId,
        OwnerSignStatus = contract.OwnerSignStatus,
        OwnerSignedAt = contract.OwnerSignedAt,
        CustomerId = contract.CustomerId,
        CustomerSignStatus = contract.CustomerSignStatus,
        CustomerSignedAt = contract.CustomerSignedAt,
        SignMethod = contract.SignMethod,
        CreatedBy = contract.CreatedBy,
        CreatedAt = contract.CreatedAt,
        UpdatedAt = contract.UpdatedAt,
        CancelledBy = contract.CancelledBy,
        CancelReason = contract.CancelReason,
        CancelledAt = contract.CancelledAt,
        CompletedBy = contract.CompletedBy,
        CompletedAt = contract.CompletedAt,
    };

    public static List<ContractSummaryDto> FromRange(IEnumerable<Contract> contracts)
        => contracts.Select(From).ToList();
}