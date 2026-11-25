using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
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
    private readonly ISystemConfigService? _systemConfig;
    private readonly ISponsorBudgetRepository? _sponsorBudgetRepo;
    private readonly ISponsorObligationRepository? _sponsorObligationRepo;
    private readonly IDynamicPricingService? _pricingService;

    public VoucherClaimService(
        IVoucherClaimRepository repo,
        IOwnerPromotionParticipationRepository? participationRepo = null,
        IUserRepository? userRepo = null,
        ISystemConfigService? systemConfig = null,
        ISponsorBudgetRepository? sponsorBudgetRepo = null,
        ISponsorObligationRepository? sponsorObligationRepo = null,
        IDynamicPricingService? pricingService = null)
    {
        _repo = repo;
        _participationRepo = participationRepo;
        _userRepo = userRepo;
        _systemConfig = systemConfig;
        _sponsorBudgetRepo = sponsorBudgetRepo;
        _sponsorObligationRepo = sponsorObligationRepo;
        _pricingService = pricingService;
    }

    private static (string Status, string StatusLabel) ComputeWalletStatus(
        VoucherClaim claim, Promotion promo, DateTime now, string? campaignReason)
    {
        if (claim.UsedAt.HasValue)
            return ("Used", "Đã sử dụng");

        // Validity dates are part of the claimed terms; pause/approval and quota
        // remain live operational controls and can revoke a previously claimed code.
        var snapshotEndAt = claim.SnapshotEndAt ?? promo.EndAt;
        var snapshotStartAt = claim.SnapshotStartAt ?? promo.StartAt;

        if (snapshotStartAt > now)
            return ("Upcoming", "Sắp khai thác");

        if (snapshotEndAt.HasValue && snapshotEndAt < now)
            return ("ExpiredUnused", "Hết hạn (chưa dùng)");

        if (campaignReason is not null)
            return ("Blocked", DescribeReason(campaignReason));

        if (!promo.IsActive)
            return ("Blocked", "Chiến dịch tạm dừng");

        if (promo.ApprovalStatus != "Approved")
            return ("Blocked", "Chưa duyệt");

        if (promo.UsageCount >= promo.MaxUsageCount)
            return ("Blocked", "Hết lượt");

        // Check if claim is legacy (pre-migration)
        if (claim.IsLegacyClaim)
            return ("Blocked", "Voucher cũ - không thể dùng trực tiếp");

        if (!HasRequiredSnapshot(claim))
            return ("Blocked", "Voucher chưa đủ dữ liệu quyền lợi");

        return ("Available", "Sẵn sàng dùng");
    }

    private static (string Status, string StatusLabel) ComputeHuntStatus(Promotion promo, DateTime now)
    {
        if (promo.StartAt > now)
            return ("UpcomingToClaim", "Sắp khai thác");

        if (promo.EndAt.HasValue && promo.EndAt < now)
            return ("ExpiredUnused", "Đã hết hạn");

        if (!promo.IsActive)
            return ("ExpiredUnused", "Tạm dừng");

        if (promo.ApprovalStatus != "Approved")
            return ("ExpiredUnused", "Chưa duyệt");

        if (promo.UsageCount >= promo.MaxUsageCount)
            return ("ExpiredUnused", "Hết lượt");

        return ("AvailableToClaim", "Có thể nhận");
    }

    public async Task<List<VoucherHuntItem>> GetAvailableVouchersAsync(long customerId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var promos = await _repo.GetAvailablePromotionsAsync(customerId, ct);
        return promos.Select(p =>
        {
            var (status, label) = ComputeHuntStatus(p, now);
            return new VoucherHuntItem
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
                IsClaimed = false,
                Status = status,
                StatusLabel = label
            };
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

        // Batch lookups: one query for participation counts, at most two for owner
        // names / owner totals. Never per-voucher (avoids N+1 on the wallet API).
        Dictionary<long, PromotionParticipationCounts> counts = [];
        if (_participationRepo is not null)
            counts = await _participationRepo.GetCountsAsync(promotions.Keys, ct);

        Dictionary<long, string> ownerNames = [];
        var ownerIds = claims
            .Select(c => c.SnapshotOwnerId ?? promotions.GetValueOrDefault(c.PromotionId)?.OwnerId)
            .Where(id => id.HasValue)
            .Select(id => id!.Value)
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
        var now = DateTime.UtcNow;

        foreach (var claim in claims)
        {
            if (!promotions.TryGetValue(claim.PromotionId, out var promo))
            {
                result.Add(CreateMissingPromotionResponse(claim));
                continue;
            }

            counts.TryGetValue(promo.Id, out var promoCounts);
            var acceptedOwnerCount = promoCounts?.Accepted ?? 0;
            var claimScope = new Promotion
            {
                OwnerId = claim.SnapshotOwnerId ?? promo.OwnerId,
                WhoBears = claim.SnapshotWhoBears ?? promo.WhoBears,
            };
            var requiresOptIn = PromotionEligibility.RequiresOwnerOptIn(claimScope);
            var reasonCode = ResolveAvailabilityReasonCode(promo, requiresOptIn, acceptedOwnerCount);

            var (status, statusLabel) = ComputeWalletStatus(claim, promo, now, reasonCode);

            result.Add(new VoucherClaimResponse
            {
                Id = claim.Id,
                PromotionId = promo.Id,
                Code = promo.Code,
                Name = promo.Name,
                Description = promo.Description,
                DiscountType = claim.SnapshotDiscountType ?? promo.DiscountType,
                DiscountValue = claim.SnapshotDiscountValue ?? promo.DiscountValue,
                MaxDiscountAmount = claim.SnapshotMaxDiscountAmount ?? promo.MaxDiscountAmount,
                MinOrderAmount = claim.SnapshotMinOrderAmount ?? promo.MinOrderAmount,
                VehicleType = claim.SnapshotVehicleType ?? promo.VehicleType,
                StartAt = claim.SnapshotStartAt ?? promo.StartAt,
                EndAt = claim.SnapshotEndAt ?? promo.EndAt,
                MaxUsageCount = promo.MaxUsageCount,
                UsageCount = promo.UsageCount,
                ClaimedAt = claim.ClaimedAt,
                UsedAt = claim.UsedAt,
                BookingId = claim.BookingId,
                WhoBears = claim.SnapshotWhoBears ?? promo.WhoBears,
                OwnerId = claim.SnapshotOwnerId ?? promo.OwnerId,
                OwnerName = (claim.SnapshotOwnerId ?? promo.OwnerId).HasValue && ownerNames.TryGetValue((claim.SnapshotOwnerId ?? promo.OwnerId)!.Value, out var ownerName)
                    ? ownerName
                    : null,
                IsActive = promo.IsActive,
                ApprovalStatus = promo.ApprovalStatus,
                RequiresOwnerOptIn = PromotionEligibility.RequiresOwnerOptIn(new Promotion
                {
                    OwnerId = claim.SnapshotOwnerId ?? promo.OwnerId,
                    WhoBears = claim.SnapshotWhoBears ?? promo.WhoBears,
                }),
                AcceptedOwnerCount = promoCounts?.Accepted ?? 0,
                TotalOwnerCount = requiresOptIn ? totalOwners : 0,
                AvailabilityReasonCode = reasonCode,
                AvailabilityReason = reasonCode is null ? null : DescribeReason(reasonCode),
                // Snapshot fields from claim (immutable terms at claim time)
                SnapshotDiscountType = claim.SnapshotDiscountType,
                SnapshotDiscountValue = claim.SnapshotDiscountValue,
                SnapshotMaxDiscountAmount = claim.SnapshotMaxDiscountAmount,
                SnapshotVehicleType = claim.SnapshotVehicleType,
                SnapshotWhoBears = claim.SnapshotWhoBears,
                SnapshotOwnerBearsPercent = claim.SnapshotOwnerBearsPercent,
                SnapshotMinOrderAmount = claim.SnapshotMinOrderAmount,
                SnapshotStartAt = claim.SnapshotStartAt,
                SnapshotEndAt = claim.SnapshotEndAt,
                // NEW: Operational state snapshot at claim time
                SnapshotApprovalStatus = claim.SnapshotApprovalStatus,
                SnapshotIsActive = claim.SnapshotIsActive,
                SnapshotOwnerId = claim.SnapshotOwnerId,
                SnapshotCreatedByUserId = claim.SnapshotCreatedByUserId,
                IsLegacyClaim = claim.IsLegacyClaim,
                // Computed status for UI
                Status = status,
                StatusLabel = statusLabel,
                StatusReasonCode = reasonCode ?? GetWalletStatusReason(claim, promo),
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
            ClaimedAt = DateTime.UtcNow,
            // Snapshot promotion terms at claim time (immutable)
            SnapshotDiscountType = promo.DiscountType,
            SnapshotDiscountValue = promo.DiscountValue,
            SnapshotMaxDiscountAmount = promo.MaxDiscountAmount,
            SnapshotVehicleType = promo.VehicleType,
            SnapshotWhoBears = promo.WhoBears,
            SnapshotOwnerBearsPercent = promo.OwnerBearsPercent,
            SnapshotMinOrderAmount = promo.MinOrderAmount,
            SnapshotStartAt = promo.StartAt,
            SnapshotEndAt = promo.EndAt,
            // NEW: Operational state snapshot at claim time
            SnapshotApprovalStatus = promo.ApprovalStatus,
            SnapshotIsActive = promo.IsActive,
            SnapshotOwnerId = promo.OwnerId,
            SnapshotCreatedByUserId = promo.CreatedByUserId,
            // New claims are not legacy
            IsLegacyClaim = false,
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
            // Snapshot fields for response
            SnapshotDiscountType = promo.DiscountType,
            SnapshotDiscountValue = promo.DiscountValue,
            SnapshotMaxDiscountAmount = promo.MaxDiscountAmount,
            SnapshotVehicleType = promo.VehicleType,
            SnapshotWhoBears = promo.WhoBears,
            SnapshotOwnerBearsPercent = promo.OwnerBearsPercent,
            SnapshotMinOrderAmount = promo.MinOrderAmount,
            SnapshotStartAt = promo.StartAt,
            SnapshotEndAt = promo.EndAt,
            // NEW: Operational state snapshot
            SnapshotApprovalStatus = promo.ApprovalStatus,
            SnapshotIsActive = promo.IsActive,
            SnapshotOwnerId = promo.OwnerId,
            SnapshotCreatedByUserId = promo.CreatedByUserId,
            IsLegacyClaim = false,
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

    private static bool HasRequiredSnapshot(VoucherClaim claim)
        => claim.SnapshotDiscountType is not null
            && claim.SnapshotDiscountValue.HasValue
            && claim.SnapshotVehicleType is not null
            && claim.SnapshotWhoBears is not null
            && claim.SnapshotStartAt.HasValue
            && claim.SnapshotApprovalStatus is not null
            && claim.SnapshotIsActive.HasValue
            && (claim.SnapshotWhoBears != "Shared" || claim.SnapshotOwnerBearsPercent.HasValue);

    private static bool HasRequiredSnapshot(VoucherClaimResponse voucher)
        => voucher.SnapshotDiscountType is not null
            && voucher.SnapshotDiscountValue.HasValue
            && voucher.SnapshotVehicleType is not null
            && voucher.SnapshotWhoBears is not null
            && voucher.SnapshotStartAt.HasValue
            && voucher.SnapshotApprovalStatus is not null
            && voucher.SnapshotIsActive.HasValue
            && (voucher.SnapshotWhoBears != "Shared" || voucher.SnapshotOwnerBearsPercent.HasValue);

    private static string? GetWalletStatusReason(VoucherClaim claim, Promotion promo)
    {
        if (claim.UsedAt.HasValue) return "VoucherUsed";
        if (claim.SnapshotEndAt is { } endAt && endAt < DateTime.UtcNow) return "VoucherExpired";
        if (!promo.IsActive) return ReasonCampaignPaused;
        if (promo.ApprovalStatus != "Approved") return ReasonCampaignNotApproved;
        if (promo.UsageCount >= promo.MaxUsageCount) return "UsageLimitReached";
        if (claim.IsLegacyClaim) return "LegacyClaim";
        if (!HasRequiredSnapshot(claim)) return "SnapshotIncomplete";
        if (claim.SnapshotStartAt is { } startAt && startAt > DateTime.UtcNow) return "VoucherUpcoming";
        return null;
    }

    private static string VoucherStatusReason(VoucherClaimResponse voucher)
        => voucher.StatusReasonCode switch
        {
            "VoucherUsed" => "Voucher này đã được sử dụng.",
            "VoucherExpired" => "Voucher đã hết hạn.",
            ReasonCampaignPaused => DescribeReason(ReasonCampaignPaused),
            ReasonCampaignNotApproved => DescribeReason(ReasonCampaignNotApproved),
            "UsageLimitReached" => "Voucher đã hết lượt sử dụng.",
            "LegacyClaim" => "Voucher nhận trước cập nhật không thể dùng trực tiếp.",
            "SnapshotIncomplete" => "Voucher chưa đủ dữ liệu quyền lợi để áp dụng.",
            "PromotionMissing" => "Chương trình voucher liên kết không còn tồn tại.",
            "VoucherUpcoming" => "Voucher chưa đến thời hạn sử dụng.",
            _ => voucher.AvailabilityReason ?? voucher.StatusLabel,
        };

    private static VoucherClaimResponse CreateMissingPromotionResponse(VoucherClaim claim)
        => new()
        {
            Id = claim.Id,
            PromotionId = claim.PromotionId,
            Code = string.Empty,
            Name = $"Voucher #{claim.PromotionId}",
            DiscountType = claim.SnapshotDiscountType ?? string.Empty,
            DiscountValue = claim.SnapshotDiscountValue ?? 0m,
            MaxDiscountAmount = claim.SnapshotMaxDiscountAmount,
            MinOrderAmount = claim.SnapshotMinOrderAmount,
            VehicleType = claim.SnapshotVehicleType ?? string.Empty,
            StartAt = claim.SnapshotStartAt,
            EndAt = claim.SnapshotEndAt,
            ClaimedAt = claim.ClaimedAt,
            UsedAt = claim.UsedAt,
            BookingId = claim.BookingId,
            WhoBears = claim.SnapshotWhoBears ?? "Owner",
            OwnerId = claim.SnapshotOwnerId,
            IsActive = false,
            ApprovalStatus = "Missing",
            SnapshotDiscountType = claim.SnapshotDiscountType,
            SnapshotDiscountValue = claim.SnapshotDiscountValue,
            SnapshotMaxDiscountAmount = claim.SnapshotMaxDiscountAmount,
            SnapshotVehicleType = claim.SnapshotVehicleType,
            SnapshotWhoBears = claim.SnapshotWhoBears,
            SnapshotOwnerBearsPercent = claim.SnapshotOwnerBearsPercent,
            SnapshotMinOrderAmount = claim.SnapshotMinOrderAmount,
            SnapshotStartAt = claim.SnapshotStartAt,
            SnapshotEndAt = claim.SnapshotEndAt,
            SnapshotApprovalStatus = claim.SnapshotApprovalStatus,
            SnapshotIsActive = claim.SnapshotIsActive,
            SnapshotOwnerId = claim.SnapshotOwnerId,
            SnapshotCreatedByUserId = claim.SnapshotCreatedByUserId,
            IsLegacyClaim = claim.IsLegacyClaim,
            Status = "Blocked",
            StatusLabel = "Chương trình không còn tồn tại",
            StatusReasonCode = "PromotionMissing",
        };

    public async Task<List<EligibleVoucherForBooking>> GetEligibleForBookingAsync(
        long customerId,
        long vehicleId,
        DateTime startDate,
        DateTime endDate,
        CancellationToken ct = default)
    {
        var wallet = await GetMyWalletAsync(customerId, ct);
        if (wallet.Count == 0) return [];

        var vehicle = await _repo.GetVehicleByIdAsync(vehicleId, ct)
            ?? throw new NotFoundException("Xe không tồn tại.");
        if (_pricingService is null)
            throw new InvalidOperationException("Không thể tính giá thuê để kiểm tra voucher.");

        var start = RentalAvailabilityRules.InputToUtc(startDate);
        var end = RentalAvailabilityRules.InputToUtc(endDate);
        if (end <= start)
            throw new ValidationException(["Thời gian thuê không hợp lệ."]);

        var totalDays = Math.Max(1, (int)Math.Ceiling((end - start).TotalDays));
        var quote = await _pricingService.CreateQuoteAsync(vehicleId, start, end, persistQuote: false, ct);
        var orderAmount = PromotionDiscountCalculator.ApplyRentalTierDiscount(quote.TotalDynamicPrice, totalDays);
        if (orderAmount <= 0m)
            throw new ValidationException(["Không xác định được giá trị đơn thuê."]);

        Dictionary<long, string> participationStatus = [];
        var optInPromos = wallet.Where(v => v.RequiresOwnerOptIn).Select(v => v.PromotionId).Distinct().ToList();
        if (_participationRepo is not null && optInPromos.Count > 0)
        {
            var parts = await _participationRepo.GetByPromotionsAsync(optInPromos, vehicle.OwnerId, ct);
            participationStatus = parts.ToDictionary(p => p.PromotionId, p => p.Status);
        }

        var result = new List<EligibleVoucherForBooking>(wallet.Count);
        var now = DateTime.UtcNow;
        foreach (var voucher in wallet)
        {
            if (voucher.Status != "Available")
            {
                result.Add(CreateIneligibleVoucher(voucher, VoucherStatusReason(voucher)));
                continue;
            }

            if (voucher.IsLegacyClaim || !HasRequiredSnapshot(voucher))
            {
                result.Add(CreateIneligibleVoucher(voucher,
                    voucher.IsLegacyClaim ? "Voucher nhận trước cập nhật không thể dùng trực tiếp." : "Voucher chưa đủ dữ liệu quyền lợi."));
                continue;
            }

            var promoForCheck = CreatePromotionFromSnapshot(voucher);
            // Operational revocation, quota and approval are always checked live.
            promoForCheck.IsActive = voucher.IsActive;
            promoForCheck.ApprovalStatus = voucher.ApprovalStatus;
            promoForCheck.MaxUsageCount = voucher.MaxUsageCount;
            promoForCheck.UsageCount = voucher.UsageCount;

            var basicReason = PromotionEligibility.CheckBasics(promoForCheck, now, orderAmount);
            if (basicReason is not null)
            {
                result.Add(CreateIneligibleVoucher(voucher, basicReason));
                continue;
            }

            var participation = participationStatus.GetValueOrDefault(voucher.PromotionId);
            var vehicleReason = PromotionEligibility.Check(
                promoForCheck, now, vehicle, orderAmount, participation, voucher.RequiresOwnerOptIn);
            if (vehicleReason is not null)
            {
                result.Add(CreateIneligibleVoucher(voucher, vehicleReason));
                continue;
            }

            var discountAmount = PromotionDiscountCalculator.Calculate(
                orderAmount, promoForCheck.DiscountType, promoForCheck.DiscountValue, promoForCheck.MaxDiscountAmount);
            if (discountAmount >= orderAmount)
            {
                result.Add(CreateIneligibleVoucher(voucher, "Mã giảm giá vượt quá giá trị đơn thuê."));
                continue;
            }

            if (promoForCheck.WhoBears != "Owner")
            {
                var budgetReason = _systemConfig is null
                    ? "Không thể kiểm tra ngân sách tài trợ (cấu hình hệ thống không khả dụng)."
                    : await SponsorVoucherGate.CheckAsync(
                        promoForCheck, discountAmount, _systemConfig, _sponsorBudgetRepo, _sponsorObligationRepo, ct);
                if (budgetReason is not null)
                {
                    result.Add(CreateIneligibleVoucher(voucher, budgetReason));
                    continue;
                }
            }

            var eligible = CreateIneligibleVoucher(voucher, string.Empty);
            eligible.PreviewDiscount = discountAmount;
            eligible.PreviewFinalAmount = orderAmount - discountAmount;
            eligible.IsEligible = true;
            eligible.IneligibilityReason = null;
            eligible.IneligibilityReasonCode = null;
            result.Add(eligible);
        }

        return result;
    }

    private static Promotion CreatePromotionFromSnapshot(VoucherClaimResponse voucher)
    {
        return new Promotion
        {
            Id = voucher.PromotionId,
            DiscountType = voucher.SnapshotDiscountType!,
            DiscountValue = voucher.SnapshotDiscountValue!.Value,
            MaxDiscountAmount = voucher.SnapshotMaxDiscountAmount,
            VehicleType = voucher.SnapshotVehicleType!,
            WhoBears = voucher.SnapshotWhoBears!,
            OwnerBearsPercent = voucher.SnapshotOwnerBearsPercent,
            MinOrderAmount = voucher.SnapshotMinOrderAmount,
            StartAt = voucher.SnapshotStartAt!.Value,
            EndAt = voucher.SnapshotEndAt,
            MaxUsageCount = voucher.MaxUsageCount,
            UsageCount = voucher.UsageCount,
            IsActive = voucher.IsActive,
            ApprovalStatus = voucher.ApprovalStatus,
            OwnerId = voucher.SnapshotOwnerId,
        };
    }

    private static EligibleVoucherForBooking CreateIneligibleVoucher(
        VoucherClaimResponse voucher, string reason)
    {
        return new EligibleVoucherForBooking
        {
            Id = voucher.Id,
            PromotionId = voucher.PromotionId,
            Code = voucher.Code,
            Name = voucher.Name,
            Description = voucher.Description,
            DiscountType = voucher.DiscountType,
            DiscountValue = voucher.DiscountValue,
            MaxDiscountAmount = voucher.MaxDiscountAmount,
            MinOrderAmount = voucher.MinOrderAmount,
            VehicleType = voucher.VehicleType,
            StartAt = voucher.StartAt,
            EndAt = voucher.EndAt,
            MaxUsageCount = voucher.MaxUsageCount,
            UsageCount = voucher.UsageCount,
            ClaimedAt = voucher.ClaimedAt,
            UsedAt = voucher.UsedAt,
            BookingId = voucher.BookingId,
            WhoBears = voucher.WhoBears,
            OwnerId = voucher.OwnerId,
            OwnerName = voucher.OwnerName,
            IsActive = voucher.IsActive,
            ApprovalStatus = voucher.ApprovalStatus,
            RequiresOwnerOptIn = voucher.RequiresOwnerOptIn,
            AcceptedOwnerCount = voucher.AcceptedOwnerCount,
            TotalOwnerCount = voucher.TotalOwnerCount,
            AvailabilityReasonCode = voucher.AvailabilityReasonCode,
            AvailabilityReason = voucher.AvailabilityReason,
            SnapshotDiscountType = voucher.SnapshotDiscountType,
            SnapshotDiscountValue = voucher.SnapshotDiscountValue,
            SnapshotMaxDiscountAmount = voucher.SnapshotMaxDiscountAmount,
            SnapshotVehicleType = voucher.SnapshotVehicleType,
            SnapshotWhoBears = voucher.SnapshotWhoBears,
            SnapshotOwnerBearsPercent = voucher.SnapshotOwnerBearsPercent,
            SnapshotMinOrderAmount = voucher.SnapshotMinOrderAmount,
            SnapshotStartAt = voucher.SnapshotStartAt,
            SnapshotEndAt = voucher.SnapshotEndAt,
            Status = voucher.Status,
            StatusLabel = voucher.StatusLabel,
            StatusReasonCode = voucher.StatusReasonCode,
            PreviewDiscount = 0,
            PreviewFinalAmount = 0,
            IsEligible = false,
            IneligibilityReason = reason,
            IneligibilityReasonCode = voucher.StatusReasonCode ?? "NotEligible",
        };
    }
}
