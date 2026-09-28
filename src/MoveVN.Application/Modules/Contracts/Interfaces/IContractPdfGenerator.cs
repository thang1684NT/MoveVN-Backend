using MoveVN.Application.Modules.Contracts.DTOs;

namespace MoveVN.Application.Modules.Contracts.Interfaces;

public interface IContractPdfGenerator
{
    byte[] GeneratePdf(ContractContentDto content);
}