using MoveVN.Application.Modules.Disputes.DTOs;

namespace MoveVN.Application.Modules.Disputes.Interfaces;

public interface IDisputePdfGenerator
{
    byte[] Generate(DisputeDetailResponse dispute);
    byte[] Generate(DisputeDetailResponse dispute, IReadOnlyDictionary<string, byte[]>? embeddedImages)
        => Generate(dispute);
}
