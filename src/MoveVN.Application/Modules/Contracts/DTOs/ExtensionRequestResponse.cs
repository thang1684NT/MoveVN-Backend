using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Contracts.DTOs;

public class ExtensionRequestResponse
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public long ContractId { get; set; }
    public long CustomerId { get; set; }
    public int AdditionalDays { get; set; }
    public string? Note { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? RejectReason { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? RespondedAt { get; set; }
    public long? NewContractId { get; set; }

    public static ExtensionRequestResponse From(ExtensionRequest request, long? newContractId = null) => new()
    {
        Id = request.Id,
        BookingId = request.BookingId,
        ContractId = request.ContractId,
        CustomerId = request.CustomerId,
        AdditionalDays = request.AdditionalDays,
        Note = request.Note,
        Status = request.Status,
        RejectReason = request.RejectReason,
        CreatedAt = request.CreatedAt,
        RespondedAt = request.RespondedAt,
        NewContractId = newContractId,
    };
}
