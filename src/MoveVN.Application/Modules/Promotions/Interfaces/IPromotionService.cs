using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Services;

namespace MoveVN.Application.Modules.Promotions.Interfaces;

public interface IPromotionService
{
    Task<PromotionResponse> CreateAsync(CreatePromotionRequest request, long? ownerIdOverride, CancellationToken ct = default);

    /// <summary>Create with the authenticated actor; owner identity comes from the token.</summary>
    Task<PromotionResponse> CreateAsync(CreatePromotionRequest request, PromotionActor actor, CancellationToken ct = default);

    Task<PromotionResponse> UpdateAsync(long id, UpdatePromotionRequest request, CancellationToken ct = default);
    Task<PromotionResponse> UpdateAsync(long id, UpdatePromotionRequest request, PromotionActor actor, CancellationToken ct = default);

    Task<bool> DeleteAsync(long id, CancellationToken ct = default);
    Task<bool> ToggleActiveAsync(long id, CancellationToken ct = default);
    Task<PromotionResponse?> GetByIdAsync(long id, CancellationToken ct = default);
    Task<(List<PromotionResponse> Items, int TotalCount)> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default);
    Task<ApplyPromotionResponse> ValidateAndCalculateAsync(ApplyPromotionRequest request, long customerId, CancellationToken ct = default);
    Task<List<PromotionUsageResponse>> GetUsagesAsync(long promotionId, CancellationToken ct = default);
    Task<SponsorAttributionSummary> GetSponsorAttributionSummaryAsync(long promotionId, CancellationToken ct = default);
    Task<List<PromotionResponse>> GetActiveForCustomerAsync(long? vehicleId, CancellationToken ct = default);
    Task<PromotionResponse> ApproveAsync(long id, long ownerId, CancellationToken ct = default);
    Task<PromotionResponse> RejectAsync(long id, long ownerId, CancellationToken ct = default);
    Task<List<PromotionResponse>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default);
    Task<List<PromotionResponse>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default);
    Task<PromotionResponse> AdminUpdateApprovalAsync(long id, string status, long actorUserId, CancellationToken ct = default);

    // ---- owner opt-in for global campaigns ----
    Task<List<PromotionResponse>> GetInvitationsForOwnerAsync(long ownerId, CancellationToken ct = default);
    Task<PromotionResponse> SetParticipationAsync(long promotionId, long ownerId, bool accept, CancellationToken ct = default);
    Task<PromotionParticipationResponse?> GetParticipationAsync(long promotionId, long ownerId, CancellationToken ct = default);

    // ---- admin owner picker ----
    Task<List<PromotionOwnerOptionResponse>> GetOwnerOptionsAsync(CancellationToken ct = default);
}
