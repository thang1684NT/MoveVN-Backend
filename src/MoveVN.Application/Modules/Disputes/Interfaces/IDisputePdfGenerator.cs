using MoveVN.Application.Modules.Disputes.DTOs;

namespace MoveVN.Application.Modules.Disputes.Interfaces;

public interface IDisputePdfGenerator
{
    byte[] Generate(DisputeDetailResponse dispute);
}
