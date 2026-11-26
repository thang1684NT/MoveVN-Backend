using MoveVN.Application.Modules.VoucherClaims.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.VoucherClaims.Interfaces;

public interface IVoucherClaimRepository
{
    Task<List<Promotion>> GetAvailablePromotionsAsync(long customerId, CancellationToken ct = default);
    Task<List<VoucherClaim>> GetClaimsByCustomerAsync(long customerId, CancellationToken ct = default);
    Task<VoucherClaim?> GetClaimAsync(long customerId, long promotionId, CancellationToken ct = default);
    Task<VoucherClaim?> GetClaimByIdAsync(long claimId, CancellationToken ct = default);
    Task<bool> TryMarkUsedAsync(long claimId, long customerId, long bookingId, DateTime usedAt, CancellationToken ct = default);
    Task AddClaimAsync(VoucherClaim claim, CancellationToken ct = default);
    Task<Promotion?> GetPromotionByIdAsync(long id, CancellationToken ct = default);
    Task<List<Promotion>> GetPromotionsByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default);
    Task<int> SaveChangesAsync(CancellationToken ct = default);
    Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default);
}

public interface IVoucherClaimService
{
    Task<List<VoucherHuntItem>> GetAvailableVouchersAsync(long customerId, CancellationToken ct = default);
    Task<List<VoucherClaimResponse>> GetMyWalletAsync(long customerId, CancellationToken ct = default);
    Task<VoucherClaimResponse> ClaimVoucherAsync(long customerId, long promotionId, CancellationToken ct = default);

    /// <summary>
    /// Returns wallet vouchers filtered by eligibility for a specific booking.
    /// Includes discount preview and ineligibility reasons for disabled vouchers.
    /// </summary>
    Task<List<EligibleVoucherForBooking>> GetEligibleForBookingAsync(
        long customerId,
        long vehicleId,
        DateTime startDate,
        DateTime endDate,
        CancellationToken ct = default);
}

public class EligibleVoucherForBooking : VoucherClaimResponse
{
    public decimal PreviewDiscount { get; set; }
    public decimal PreviewFinalAmount { get; set; }
    public bool IsEligible { get; set; }
    public string? IneligibilityReason { get; set; }
    public string? IneligibilityReasonCode { get; set; }
}
