using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.VoucherClaims.DTOs;
using MoveVN.Application.Modules.VoucherClaims.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.VoucherClaims.Services;

public class VoucherClaimService : IVoucherClaimService
{
    private const string ReasonCampaignPaused = "CampaignPaused";
    private const string ReasonCampaignNotApproved = "CampaignNotApproved";
    private const string ReasonNoParticipatingOwner = "NoParticipatingOwner";

    private readonly IVoucherClaimRepository _repo;
    private readonly IOwnerPromotionParticipationRepository? _participationRepo;
    private readonly IUserRepository? _userRepo;

    public VoucherClaimService(
        IVoucherClaimRepository repo,
        IOwnerPromotionParticipationRepository? participationRepo = null,
        IUserRepository? userRepo = null)
    {
        _repo = repo;
        _participationRepo = participationRepo;
        _userRepo = userRepo;
    }

    public async Task<List<VoucherHuntItem>> GetAvailableVouchersAsync(long customerId, CancellationToken ct = default)
    {
        var promos = await _repo.GetAvailablePromotionsAsync(customerId, ct);
        return promos.Select(p => new VoucherHuntItem
        {
            PromotionId = p.Id,
            Code = p.Code,
            Name = p.Name,
            Description = p.Description,
            DiscountType = p.DiscountType,
            DiscountValue = p.DiscountValue,
            MaxDiscountAmount = p.MaxDiscountAmount,
            MinOrderAmount = p.MinOrderAmount,
            VehicleType = p.VehicleType,
            EndAt = p.EndAt,
            StartAt = p.StartAt,
            MaxUsageCount = p.MaxUsageCount,
            UsageCount = p.UsageCount,
            IsClaimed = false
        }).ToList();
    }

    /// <summary>
    /// Returns every claim of this customer: still-usable vouchers stay in the
    /// wallet, while used / expired / exhausted claims are kept for the history
    /// page. The API no longer drops expired-unused claims, because the customer
    /// owns them and they belong in "Lịch sử" together with used ones.
    ///
    /// A voucher stays in the wallet when an owner rejects/withdraws from the
    /// campaign: the claim belongs to the customer and the voucher may still be
    /// usable on another owner's vehicle. Per-vehicle eligibility is decided at
    /// checkout by <see cref="PromotionEligibility"/> with the real vehicle.
    /// </summary>
    public async Task<List<VoucherClaimResponse>> GetMyWalletAsync(long customerId, CancellationToken ct = default)
    {
        var claims = await _repo.GetClaimsByCustomerAsync(customerId, ct);
        if (claims.Count == 0) return [];

        var promotionIds = claims.Select(c => c.PromotionId).Distinct().ToList();
        var promotions = (await _repo.GetPromotionsByIdsAsync(promotionIds, ct))
            .ToDictionary(p => p.Id);

        if (promotions.Count == 0) return [];

        // Batch lookups: one query for participation counts, at most two for owner
        // names / owner totals. Never per-voucher (avoids N+1 on the wallet API).
        Dictionary<long, PromotionParticipationCounts> counts = [];
        if (_participationRepo is not null)
            counts = await _participationRepo.GetCountsAsync(promotions.Keys, ct);

        Dictionary<long, string> ownerNames = [];
        var ownerIds = promotions.Values
            .Where(p => p.OwnerId.HasValue)
            .Select(p => p.OwnerId!.Value)
            .Distinct()
            .ToList();
        if (ownerIds.Count > 0 && _userRepo is not null)
        {
            var owners = await _userRepo.GetUsersByIdsAsync(ownerIds, ct);
            ownerNames = owners.ToDictionary(o => o.Id, o => o.FullName);
        }

        var totalOwners = 0;
        if (_userRepo is not null && promotions.Values.Any(PromotionEligibility.RequiresOwnerOptIn))
        {
            var owners = await _userRepo.GetUsersByRoleAsync(["Owner"], ct);
            totalOwners = owners.Count;
        }

        var result = new List<VoucherClaimResponse>(claims.Count);

        foreach (var claim in claims)
        {
            if (!promotions.TryGetValue(claim.PromotionId, out var promo))
                continue;

            counts.TryGetValue(promo.Id, out var promoCounts);
            var acceptedOwnerCount = promoCounts?.Accepted ?? 0;
            var requiresOptIn = PromotionEligibility.RequiresOwnerOptIn(promo);
            var reasonCode = ResolveAvailabilityReasonCode(promo, requiresOptIn, acceptedOwnerCount);

            result.Add(new VoucherClaimResponse
            {
                Id = claim.Id,
                PromotionId = promo.Id,
                Code = promo.Code,
                Name = promo.Name,
                Description = promo.Description,
                DiscountType = promo.DiscountType,
                DiscountValue = promo.DiscountValue,
                MaxDiscountAmount = promo.MaxDiscountAmount,
                MinOrderAmount = promo.MinOrderAmount,
                VehicleType = promo.VehicleType,
                StartAt = promo.StartAt,
                EndAt = promo.EndAt,
                MaxUsageCount = promo.MaxUsageCount,
                UsageCount = promo.UsageCount,
                ClaimedAt = claim.ClaimedAt,
                UsedAt = claim.UsedAt,
                BookingId = claim.BookingId,
                WhoBears = promo.WhoBears,
                OwnerId = promo.OwnerId,
                OwnerName = promo.OwnerId.HasValue && ownerNames.TryGetValue(promo.OwnerId.Value, out var ownerName)
                    ? ownerName
                    : null,
                IsActive = promo.IsActive,
                ApprovalStatus = promo.ApprovalStatus,
                RequiresOwnerOptIn = requiresOptIn,
                AcceptedOwnerCount = promoCounts?.Accepted ?? 0,
                TotalOwnerCount = requiresOptIn ? totalOwners : 0,
                AvailabilityReasonCode = reasonCode,
                AvailabilityReason = reasonCode is null ? null : DescribeReason(reasonCode),
            });
        }

        return result;
    }

    public async Task<VoucherClaimResponse> ClaimVoucherAsync(long customerId, long promotionId, CancellationToken ct = default)
    {
        var existing = await _repo.GetClaimAsync(customerId, promotionId, ct);
        if (existing != null)
            throw new ValidationException(new[] { "Bạn đã nhận voucher này rồi." });

        var promo = await _repo.GetPromotionByIdAsync(promotionId, ct);
        if (promo == null)
            throw new NotFoundException("Voucher không tồn tại.");

        if (!promo.IsActive)
            throw new ValidationException(new[] { "Voucher không còn hoạt động." });

        if (promo.ApprovalStatus != "Approved")
            throw new ValidationException(new[] { "Voucher chưa được duyệt." });

        var now = DateTime.UtcNow;
        // Khách được phép nhận (lưu) voucher trước ngày hiệu lực; chỉ chặn dùng
        // khi đặt xe (PromotionEligibility kiểm tra StartAt). Vì vậy không chặn
        // theo StartAt ở bước claim.
        if (promo.EndAt.HasValue && promo.EndAt < now)
            throw new ValidationException(new[] { "Voucher đã hết hạn." });

        if (promo.UsageCount >= promo.MaxUsageCount)
            throw new ValidationException(new[] { "Voucher đã hết lượt." });

        var claim = new VoucherClaim
        {
            CustomerId = customerId,
            PromotionId = promotionId,
            ClaimedAt = DateTime.UtcNow
        };

        await _repo.AddClaimAsync(claim, ct);
        await _repo.SaveChangesAsync(ct);

        return new VoucherClaimResponse
        {
            Id = claim.Id,
            PromotionId = promo.Id,
            Code = promo.Code,
            Name = promo.Name,
            Description = promo.Description,
            DiscountType = promo.DiscountType,
            DiscountValue = promo.DiscountValue,
            MaxDiscountAmount = promo.MaxDiscountAmount,
            MinOrderAmount = promo.MinOrderAmount,
            VehicleType = promo.VehicleType,
            StartAt = promo.StartAt,
            EndAt = promo.EndAt,
            MaxUsageCount = promo.MaxUsageCount,
            UsageCount = promo.UsageCount,
            ClaimedAt = claim.ClaimedAt,
            UsedAt = null,
            BookingId = null,
            WhoBears = promo.WhoBears,
            OwnerId = promo.OwnerId,
            IsActive = promo.IsActive,
            ApprovalStatus = promo.ApprovalStatus,
            RequiresOwnerOptIn = PromotionEligibility.RequiresOwnerOptIn(promo),
        };
    }

    /// <summary>
    /// Campaign-level blockers only. A specific owner rejecting or withdrawing is
    /// NOT a campaign-level blocker and must never be stamped on the whole voucher.
    /// </summary>
    private static string? ResolveAvailabilityReasonCode(
        Promotion promo, bool requiresOwnerOptIn, int acceptedOwnerCount)
    {
        if (!promo.IsActive) return ReasonCampaignPaused;
        if (promo.ApprovalStatus is not "Approved") return ReasonCampaignNotApproved;
        if (requiresOwnerOptIn && acceptedOwnerCount <= 0) return ReasonNoParticipatingOwner;
        return null;
    }

    private static string DescribeReason(string code) => code switch
    {
        ReasonCampaignPaused => "Chiến dịch khuyến mãi hiện đang tạm dừng.",
        ReasonCampaignNotApproved => "Chiến dịch khuyến mãi chưa được duyệt.",
        ReasonNoParticipatingOwner => "Chưa có chủ xe nào tham gia chiến dịch này.",
        _ => "Voucher hiện chưa thể áp dụng.",
    };
}
