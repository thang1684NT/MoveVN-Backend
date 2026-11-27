using MoveVN.Application.Modules.Promotions.DTOs;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

/// <summary>Admin-only read models; no mutation of voucher, booking or ledger state.</summary>
public interface IPromotionReportReader
{
    Task<PromotionManagementResponse> GetManagementAsync(PromotionManagementFilter filter, CancellationToken ct);
    Task<PromotionReportResponse> GetReportAsync(long? promotionId, PromotionReportFilter filter, CancellationToken ct);
    Task<PromotionPage<PromotionReportUsage>> GetUsagesAsync(long promotionId, int page, int pageSize, string? category, CancellationToken ct);
    Task<PromotionPage<PromotionReportOwner>> GetOwnersAsync(long promotionId, int page, int pageSize, CancellationToken ct);
}
