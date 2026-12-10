using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.VoucherClaims.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Services;

public class PromotionService : IPromotionService
{
    private const decimal MaxPromotionAmount = 1_000_000_000m;

    // Voucher SHARED: chủ xe phải thực sự chịu một phần chi phí. Trước đây chỉ
    // chặn <= 0 nên "Shared 1%" vẫn được tạo, thực chất là nền tảng chịu 99%.
    // 10% là ngưỡng tối thiểu tạm thời; PO có thể nâng bằng cách đổi hằng số này
    // sau khi chốt chính sách tài chính.
    private const decimal MinOwnerBearsPercent = 10m;

    private const int MaxPromotionCodeLength = 50;
    private const int MaxPromotionNameLength = 200;
    private const int MaxPromotionDescriptionLength = 2000;

    private static readonly string MaxPromotionAmountText =
        MaxPromotionAmount.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("vi-VN"));

    private readonly IPromotionRepository _repo;
    private readonly IDynamicPricingService? _pricingService;
    private readonly ISystemConfigService? _systemConfigService;
    private readonly ISponsorBudgetRepository? _sponsorBudgetRepo;
    private readonly ISponsorObligationRepository? _sponsorObligationRepo;
    private readonly IOwnerPromotionParticipationRepository? _participationRepo;
    private readonly IUserRepository? _userRepo;
    private readonly IVoucherClaimRepository? _voucherClaimRepo;

    public PromotionService(
        IPromotionRepository repo,
        IDynamicPricingService? pricingService = null,
        ISystemConfigService? systemConfigService = null,
        ISponsorBudgetRepository? sponsorBudgetRepo = null,
        ISponsorObligationRepository? sponsorObligationRepo = null,
        IOwnerPromotionParticipationRepository? participationRepo = null,
        IUserRepository? userRepo = null,
        IVoucherClaimRepository? voucherClaimRepo = null)
    {
        _repo = repo;
        _pricingService = pricingService;
        _systemConfigService = systemConfigService;
        _sponsorBudgetRepo = sponsorBudgetRepo;
        _sponsorObligationRepo = sponsorObligationRepo;
        _participationRepo = participationRepo;
        _userRepo = userRepo;
        _voucherClaimRepo = voucherClaimRepo;
    }

    // ---------------------------------------------------------------- create

    /// <summary>Legacy entry point: null override = Admin, non-null = that Owner.</summary>
    public Task<PromotionResponse> CreateAsync(CreatePromotionRequest request, long? ownerIdOverride, CancellationToken ct = default)
        => CreateCoreAsync(
            request,
            ownerIdOverride.HasValue ? PromotionActor.Owner(ownerIdOverride.Value) : PromotionActor.Admin(),
            ct);

    public Task<PromotionResponse> CreateAsync(CreatePromotionRequest request, PromotionActor actor, CancellationToken ct = default)
        => CreateCoreAsync(request, actor, ct);

    private async Task<PromotionResponse> CreateCoreAsync(
        CreatePromotionRequest req, PromotionActor actor, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Code))
            throw new ValidationException(new[] { "Mã khuyến mãi là bắt buộc." });
        if (string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException(new[] { "Tên khuyến mãi là bắt buộc." });

        var code = req.Code.Trim().ToUpperInvariant();
        var existing = await _repo.GetByCodeAsync(code, ct);
        if (existing is not null)
        {
            if (existing.ApprovalStatus != "Rejected")
                throw new AppException(ErrorCode.PROMO_CODE_DUPLICATED, new[] { $"Mã khuyến mãi '{code}' đã tồn tại." });
            _repo.Remove(existing);
            await _repo.SaveChangesAsync(ct);
        }

        var discountType = string.IsNullOrWhiteSpace(req.DiscountType) ? "Fixed" : req.DiscountType.Trim();
        var vehicleType = string.IsNullOrWhiteSpace(req.VehicleType) ? "All" : req.VehicleType.Trim();
        var whoBears = string.IsNullOrWhiteSpace(req.WhoBears) ? "System" : req.WhoBears.Trim();

        ValidateDiscountType(discountType);
        ValidateVehicleType(vehicleType);
        ValidateWhoBears(whoBears);
        ValidateCreateFinancials(discountType, whoBears, req);

        // An Owner may never create a platform-funded (System) promotion, and may
        // never act on behalf of another owner. Owner identity always comes from the
        // authenticated actor, never from the request body.
        if (actor.IsOwner && whoBears == "System")
            throw new ValidationException(["Chủ xe không được tạo khuyến mãi do nền tảng chịu toàn bộ chi phí."]);

        long? ownerId = actor.IsOwner ? actor.UserId : req.OwnerId;

        if (actor.IsAdmin && ownerId.HasValue && _userRepo is not null)
        {
            // The target must be an actual, active Owner account. Without this an
            // admin could scope a promotion to a customer/staff id that no vehicle
            // can ever match, silently creating a dead campaign.
            var owners = await _userRepo.GetUsersByRoleAsync(["Owner"], ct);
            var owner = owners.FirstOrDefault(o => o.Id == ownerId.Value)
                ?? throw new ValidationException(["Không tìm thấy chủ xe được chỉ định."]);
            if (!string.Equals(owner.Status, "Active", StringComparison.Ordinal))
                throw new ValidationException(["Chủ xe được chỉ định không ở trạng thái hoạt động."]);
        }

        // When the platform sponsor feature is ON, its mandatory limits must be
        // valid before a new SYSTEM/SHARED voucher is created. Zero/negative limits
        // fail closed instead of meaning an unbounded commitment. With the feature
        // OFF, creation keeps the existing behavior (the voucher cannot be used).
        if (whoBears != "Owner"
            && _systemConfigService is not null
            && await _systemConfigService.GetBoolAsync(SystemConfigKeys.SponsorSystemSharedEnabled, false, ct)
            && await SponsorConfigurationRules.ValidateAsync(_systemConfigService, ct) is { } sponsorConfigError)
        {
            throw new ValidationException([sponsorConfigError]);
        }

        // Admin-published global campaigns (OwnerId = null, Owner/Shared) take effect
        // per owner only after that owner opts in, so they need no owner-level review.
        var isGlobalCampaign = !ownerId.HasValue && whoBears is "Owner" or "Shared";

        // Platform-funded vouchers (SYSTEM = 100% platform, SHARED = split) are the
        // only campaigns where one admin could commit the platform's own money.
        // They must pass a second, different admin before they can be used.
        var requiresSecondAdmin = actor.IsAdmin && whoBears is "System" or "Shared";

        var entity = new Promotion
        {
            Code = code,
            Name = req.Name.Trim(),
            Description = req.Description,
            DiscountType = discountType,
            DiscountValue = req.DiscountValue,
            MaxDiscountAmount = req.MaxDiscountAmount,
            MinOrderAmount = req.MinOrderAmount,
            VehicleType = vehicleType,
            WhoBears = whoBears,
            OwnerBearsPercent = whoBears == "Shared" ? req.OwnerBearsPercent : null,
            OwnerId = ownerId,
            StartAt = ToUtc(req.StartAt),
            EndAt = req.EndAt.HasValue ? ToUtc(req.EndAt.Value) : null,
            MaxUsageCount = req.MaxUsageCount,
            IsActive = true,
            ApprovalStatus = actor.IsOwner
                ? "Pending"
                : requiresSecondAdmin
                    ? "PendingAdmin"
                    : (whoBears == "Owner" && !isGlobalCampaign) ? "Pending" : "Approved",
            CreatedByRole = actor.IsOwner ? "Owner" : "Admin",
            CreatedByUserId = actor.IsAdmin ? actor.UserId : null,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        await _repo.AddAsync(entity, ct);
        await _repo.SaveChangesAsync(ct);

        return await MapOneAsync(entity, actor.IsOwner ? actor.UserId : null, ct);
    }

    // ---------------------------------------------------------------- update

    /// <summary>Legacy entry point used by tests/admin flows; treats the caller as Admin.</summary>
    public Task<PromotionResponse> UpdateAsync(long id, UpdatePromotionRequest request, CancellationToken ct = default)
        => UpdateCoreAsync(id, request, PromotionActor.Admin(), ct);

    public Task<PromotionResponse> UpdateAsync(long id, UpdatePromotionRequest request, PromotionActor actor, CancellationToken ct = default)
        => UpdateCoreAsync(id, request, actor, ct);

    private async Task<PromotionResponse> UpdateCoreAsync(
        long id, UpdatePromotionRequest req, PromotionActor actor, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");

        if (actor.IsOwner)
        {
            // Owners may only edit promotions they created for themselves.
            if (entity.CreatedByRole != "Owner" || entity.OwnerId != actor.UserId)
                throw new AppException(ErrorCode.FORBIDDEN);
            if (entity.WhoBears == "System")
                throw new ValidationException(["Chủ xe không được sửa khuyến mãi do nền tảng chịu chi phí."]);
            if (string.Equals(req.WhoBears, "System", StringComparison.Ordinal))
                throw new ValidationException(["Chủ xe không được chuyển khuyến mãi sang loại nền tảng chịu chi phí."]);
        }

        if (req.Name is not null && string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException(new[] { "Tên khuyến mãi là bắt buộc." });

        // D9: bookings đã dùng voucher phải giữ snapshot chính sách tại thời điểm
        // áp dụng. Chặn sửa các trường ảnh hưởng tài chính sau khi đã phát sinh
        // lượt sử dụng; Name/Description/IsActive vẫn được sửa, tắt hoạt động
        // dùng ToggleActiveAsync. Muốn đổi chính sách thì tạo mã mới.
        // Chỉ chặn khi giá trị thực sự đổi, không phải khi request gửi kèm
        // trường (form chỉnh sửa gửi toàn bộ trường).
        if (entity.UsageCount > 0 && HasFinancialPolicyChange(entity, req))
            throw new AppException(ErrorCode.PROMO_POLICY_LOCKED, new[] { "Mã đã phát sinh lượt sử dụng, không được sửa chính sách (giá trị giảm, giới hạn, loại xe, bên chịu, thời hạn, quota). Hãy tạo mã mới." });

        ValidateUpdateFinancials(entity, req);

        if (req.Name is not null) entity.Name = req.Name.Trim();
        if (req.Description is not null) entity.Description = req.Description;
        if (req.DiscountType is not null) entity.DiscountType = req.DiscountType;
        if (req.DiscountValue.HasValue) entity.DiscountValue = req.DiscountValue.Value;
        if (req.MaxDiscountAmount.HasValue) entity.MaxDiscountAmount = req.MaxDiscountAmount;
        else if (req.ClearMaxDiscountAmount == true) entity.MaxDiscountAmount = null;
        if (req.MinOrderAmount.HasValue) entity.MinOrderAmount = req.MinOrderAmount;
        else if (req.ClearMinOrderAmount == true) entity.MinOrderAmount = null;
        if (req.VehicleType is not null) entity.VehicleType = req.VehicleType;
        if (req.WhoBears is not null)
        {
            entity.WhoBears = req.WhoBears;
            entity.OwnerBearsPercent = req.WhoBears == "Shared" ? req.OwnerBearsPercent : null;
        }
        else if (entity.WhoBears == "Shared" && req.OwnerBearsPercent.HasValue)
        {
            // Partial update that only changes the split, not the funding type.
            entity.OwnerBearsPercent = req.OwnerBearsPercent.Value;
        }
        if (req.StartAt.HasValue) entity.StartAt = ToUtc(req.StartAt.Value);
        if (req.EndAt.HasValue) entity.EndAt = ToUtc(req.EndAt.Value);
        else if (req.ClearEndAt == true) entity.EndAt = null;
        if (req.MaxUsageCount.HasValue) entity.MaxUsageCount = req.MaxUsageCount.Value;
        if (req.IsActive.HasValue) entity.IsActive = req.IsActive.Value;
        entity.UpdatedAt = DateTime.UtcNow;

        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return await MapOneAsync(entity, actor.IsOwner ? actor.UserId : null, ct);
    }

    public async Task<bool> DeleteAsync(long id, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        // D9: xóa mã đã dùng sẽ mồ côi PromotionUsage và sai lịch sử đối soát.
        // Dùng ToggleActiveAsync để ngừng mã thay vì xóa.
        if (entity.UsageCount > 0)
            throw new ValidationException(new[] { "Mã đã phát sinh lượt sử dụng, không được xóa. Hãy tắt hoạt động thay vì xóa." });
        _repo.Remove(entity);
        await _repo.SaveChangesAsync(ct);
        return true;
    }

    public async Task<bool> ToggleActiveAsync(long id, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        entity.IsActive = !entity.IsActive;
        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return entity.IsActive;
    }

    public async Task<PromotionResponse?> GetByIdAsync(long id, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct);
        return entity is null ? null : await MapOneAsync(entity, null, ct);
    }

    public async Task<(List<PromotionResponse> Items, int TotalCount)> GetListAsync(
        string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct)
    {
        var total = await _repo.GetListCountAsync(keyword, isActive, ct);
        var items = await _repo.GetListAsync(keyword, isActive, page, pageSize, ct);
        return (await MapManyAsync(items, null, ct), total);
    }

    // -------------------------------------------------------------- validate

    public async Task<ApplyPromotionResponse> ValidateAndCalculateAsync(
        ApplyPromotionRequest req, long customerId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Code))
            return Fail("Mã khuyến mãi là bắt buộc.");

        var now = DateTime.UtcNow;
        var code = req.Code.Trim().ToUpperInvariant();
        var promo = await _repo.GetByCodeAsync(code, ct);
        if (promo is null)
            return Fail("Mã khuyến mãi không tồn tại.");

        if (_voucherClaimRepo is not null
            && await _voucherClaimRepo.GetClaimAsync(customerId, promo.Id, ct) is { UsedAt: not null })
        {
            return Fail("Voucher này đã được sử dụng.");
        }

        // One shared rule for preview AND creation, so the UI can never advertise a
        // code that checkout rejects (see PromotionEligibility).
        if (PromotionEligibility.CheckBasics(promo, now) is { } basicFailure)
            return Fail(basicFailure);

        // Authoritative order amount: always priced by the server from the vehicle
        // and rental window, exactly like booking creation (dynamic quote + long-rental
        // tier discount). The client-supplied TotalAmount is deliberately NEVER read:
        // otherwise a caller could inflate the order value to pass MinOrderAmount or
        // to receive a larger fixed discount than the real booking is worth.
        if (_pricingService is null)
            return Fail("Không thể kiểm tra giá trị đơn thuê. Vui lòng thử lại sau.");
        if (req.VehicleId <= 0 || !req.StartDate.HasValue || !req.EndDate.HasValue)
            return Fail("Vui lòng chọn xe và thời gian thuê trước khi áp dụng mã khuyến mãi.");

        var start = RentalAvailabilityRules.InputToUtc(req.StartDate.Value);
        var end = RentalAvailabilityRules.InputToUtc(req.EndDate.Value);
        if (end <= start)
            return Fail("Thời gian thuê không hợp lệ.");

        var totalDays = Math.Max(1, (int)Math.Ceiling((end - start).TotalDays));
        var quote = await _pricingService.CreateQuoteAsync(
            req.VehicleId, start, end, persistQuote: false, ct);
        var orderAmount = PromotionDiscountCalculator.ApplyRentalTierDiscount(quote.TotalDynamicPrice, totalDays);
        var pricedByServer = true;

        if (orderAmount <= 0m)
            return Fail("Không xác định được giá trị đơn thuê.");

        var enforceParticipation = _participationRepo is not null;
        var requiresParticipation = enforceParticipation && PromotionEligibility.RequiresOwnerOptIn(promo);
        var needsVehicle = promo.VehicleType != "All" || promo.OwnerId.HasValue || requiresParticipation;

        Vehicle? vehicle = null;
        if (needsVehicle)
        {
            if (req.VehicleId <= 0)
                return Fail("Không xác định được xe áp dụng mã khuyến mãi.");
            vehicle = await _repo.GetVehicleByIdAsync(req.VehicleId, ct);
            if (vehicle is null)
                return Fail("Không tìm thấy xe.");
        }

        string? participationStatus = null;
        if (requiresParticipation && vehicle is not null)
        {
            var participation = await _participationRepo!.GetAsync(promo.Id, vehicle.OwnerId, ct);
            participationStatus = participation?.Status ?? OwnerPromotionParticipationStatuses.Pending;
        }

        if (PromotionEligibility.Check(
                promo, now, vehicle, orderAmount, participationStatus, enforceParticipation) is { } ineligible)
        {
            return Fail(ineligible);
        }

        // Same arithmetic as booking creation (single calculator).
        var discount = PromotionDiscountCalculator.Calculate(
            orderAmount, promo.DiscountType, promo.DiscountValue, promo.MaxDiscountAmount);

        // Guard: a voucher may never consume the whole order. If the discount
        // equals or exceeds the rental value the resulting order would be 0đ
        // (invalid at booking creation), so reject it here for a clear UX.
        if (discount >= orderAmount)
            return Fail("Mã giảm giá vượt quá giá trị đơn thuê; vui lòng chọn đơn có giá trị lớn hơn.");

        // SYSTEM/SHARED gate must agree with creation, otherwise the UI says OK
        // and checkout fails. Skipped only when the service has no config deps
        // (legacy unit tests constructing PromotionService(repo)).
        if (promo.WhoBears != "Owner"
            && _systemConfigService is not null
            && await SponsorVoucherGate.CheckAsync(
                promo, discount, _systemConfigService, _sponsorBudgetRepo, _sponsorObligationRepo, ct) is { } sponsorFailure)
        {
            return Fail(sponsorFailure);
        }

        // Per-customer cap (0 = unlimited), same config key as creation.
        if (_systemConfigService is not null)
        {
            var perCustomerCap = await _systemConfigService.GetIntAsync(
                SystemConfigKeys.PromotionMaxUsesPerCustomer, 0, ct);
            if (perCustomerCap > 0
                && await _repo.CountActiveUsagesByUserAsync(promo.Id, customerId, ct) >= perCustomerCap)
            {
                return Fail("Bạn đã dùng hết số lượt cho phép của mã khuyến mãi này.");
            }
        }

        // Attribution only — see VoucherSponsorshipCalculator: SystemShare is an
        // annotation for PromotionUsage, not evidence of an actual transfer.
        var (ownerPaid, systemPaid) = VoucherSponsorshipCalculator.Split(
            discount, promo.WhoBears, promo.OwnerBearsPercent);

        return new ApplyPromotionResponse
        {
            Success = true,
            PromotionId = promo.Id,
            Code = promo.Code,
            DiscountAmount = discount,
            SystemPaidAmount = systemPaid,
            OwnerPaidAmount = ownerPaid,
            FinalAmount = orderAmount - discount,
            RentalAmount = orderAmount,
            PricedByServer = pricedByServer,
        };
    }

    public async Task<List<PromotionUsageResponse>> GetUsagesAsync(long promotionId, CancellationToken ct)
    {
        var usages = await _repo.GetUsagesAsync(promotionId, ct);
        return usages.Select(u => new PromotionUsageResponse
        {
            Id = u.Id,
            PromotionId = u.PromotionId,
            BookingId = u.BookingId,
            UserId = u.UserId,
            DiscountAmount = u.DiscountAmount,
            SystemPaidAmount = u.SystemPaidAmount,
            OwnerPaidAmount = u.OwnerPaidAmount,
            WhoBears = u.WhoBears,
            PromotionOwnerId = u.PromotionOwnerId,
            CreatedAt = u.CreatedAt,
            IsReleased = u.IsReleased,
            ReleasedAt = u.ReleasedAt,
            ReleaseReason = u.ReleaseReason,
        }).ToList();
    }

    /// <summary>
    /// Read-only attribution totals for monitoring (F1). Sums live PromotionUsage
    /// annotations — NOT cash movement, and released (cancelled/rejected) rows are
    /// excluded. See <see cref="SponsorAttributionSummary"/>.
    /// </summary>
    public async Task<SponsorAttributionSummary> GetSponsorAttributionSummaryAsync(long promotionId, CancellationToken ct)
    {
        var usages = (await _repo.GetUsagesAsync(promotionId, ct))
            .Where(u => !u.IsReleased)
            .ToList();
        return new SponsorAttributionSummary
        {
            PromotionId = promotionId,
            UsageCount = usages.Count,
            BookingCount = usages.Select(u => u.BookingId).Distinct().Count(),
            TotalDiscountAmount = usages.Sum(u => u.DiscountAmount),
            TotalSystemShare = usages.Sum(u => u.SystemPaidAmount),
            TotalOwnerShare = usages.Sum(u => u.OwnerPaidAmount),
        };
    }

    /// <summary>
    /// Active promotions usable by a customer. With a vehicle, the full shared
    /// eligibility rule is applied (owner scope, opt-in, type, window, quota).
    /// Without a vehicle, only owner-agnostic public offers are returned so an
    /// owner-scoped voucher is never advertised as universally usable.
    /// </summary>
    public async Task<List<PromotionResponse>> GetActiveForCustomerAsync(long? vehicleId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var promos = await _repo.GetActivePromotionsAsync(now, ct);

        if (!vehicleId.HasValue)
        {
            var publicOnly = promos.Where(p => !p.OwnerId.HasValue).ToList();

            // A global Owner/Shared campaign is only a real offer once at least
            // one owner has opted in. Advertising it before any owner accepts
            // would promise a code nobody can use yet.
            if (_participationRepo is not null)
            {
                var optInIds = publicOnly
                    .Where(PromotionEligibility.RequiresOwnerOptIn)
                    .Select(p => p.Id)
                    .ToList();
                if (optInIds.Count > 0)
                {
                    var counts = await _participationRepo.GetCountsAsync(optInIds, ct);
                    publicOnly = publicOnly
                        .Where(p => !PromotionEligibility.RequiresOwnerOptIn(p)
                            || (counts.TryGetValue(p.Id, out var c) && c.Accepted > 0))
                        .ToList();
                }
            }

            return await MapManyAsync(publicOnly, null, ct);
        }

        var vehicle = await _repo.GetVehicleByIdAsync(vehicleId.Value, ct);
        if (vehicle is null)
            return [];

        var enforceParticipation = _participationRepo is not null;
        var participationByPromotion = new Dictionary<long, string?>();
        if (enforceParticipation)
        {
            var campaignsRequiringOptIn = promos
                .Where(PromotionEligibility.RequiresOwnerOptIn)
                .Select(p => p.Id)
                .ToList();
            if (campaignsRequiringOptIn.Count > 0)
            {
                var rows = await _participationRepo!.GetByPromotionsAsync(campaignsRequiringOptIn, vehicle.OwnerId, ct);
                participationByPromotion = rows.ToDictionary(
                    r => r.PromotionId,
                    r => (string?)r.Status);
            }
        }

        var eligible = new List<Promotion>();
        foreach (var promo in promos)
        {
            string? status = null;
            if (PromotionEligibility.RequiresOwnerOptIn(promo) && enforceParticipation)
            {
                status = participationByPromotion.TryGetValue(promo.Id, out var accepted)
                    ? accepted
                    : OwnerPromotionParticipationStatuses.Pending;
            }

            if (PromotionEligibility.Check(
                    promo, now, vehicle, orderAmount: null, status, enforceParticipation) is null)
            {
                eligible.Add(promo);
            }
        }

        return await MapManyAsync(eligible, vehicle.OwnerId, ct);
    }

    // ------------------------------------------------------------ owner flows

    public async Task<PromotionResponse> ApproveAsync(long id, long ownerId, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        if (entity.CreatedByRole != "Admin")
            throw new ValidationException(["Chỉ duyệt được mã do admin tạo."]);
        if (entity.OwnerId is null)
            throw new ValidationException(["Chiến dịch chung được tham gia bằng đăng ký tham gia, không duyệt toàn hệ thống."]);
        if (entity.OwnerId != ownerId)
            throw new ValidationException(["Bạn không có quyền duyệt mã này."]);
        if (entity.ApprovalStatus == "PendingAdmin")
            throw new ValidationException([
                "Voucher đang chờ admin thứ hai của nền tảng duyệt. Vui lòng duyệt lại sau khi bước đó hoàn tất."]);
        if (entity.ApprovalStatus != "Pending")
            throw new ValidationException(["Mã này không ở trạng thái chờ duyệt."]);
        entity.ApprovalStatus = "Approved";
        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return await MapOneAsync(entity, ownerId, ct);
    }

    public async Task<PromotionResponse> RejectAsync(long id, long ownerId, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        if (entity.CreatedByRole != "Admin")
            throw new ValidationException(["Chỉ từ chối được mã do admin tạo."]);
        if (entity.OwnerId is null)
            throw new ValidationException(["Chiến dịch chung được từ chối bằng thao tác tham gia, không từ chối toàn hệ thống."]);
        if (entity.OwnerId != ownerId)
            throw new ValidationException(["Bạn không có quyền từ chối mã này."]);
        if (entity.ApprovalStatus is not ("Pending" or "PendingAdmin"))
            throw new ValidationException(["Mã này không ở trạng thái chờ duyệt."]);
        entity.ApprovalStatus = "Rejected";
        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return await MapOneAsync(entity, ownerId, ct);
    }

    public async Task<List<PromotionResponse>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct)
    {
        var items = await _repo.GetPendingForOwnerAsync(ownerId, ct);
        return await MapManyAsync(items, ownerId, ct);
    }

    public async Task<List<PromotionResponse>> GetMyPromotionsAsync(long ownerId, CancellationToken ct)
    {
        var items = await _repo.GetMyPromotionsAsync(ownerId, ct);
        return await MapManyAsync(items, ownerId, ct);
    }

    public async Task<PromotionResponse> AdminUpdateApprovalAsync(
        long id, string status, long actorUserId, CancellationToken ct = default)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");

        if (status is not ("Approved" or "Rejected"))
            throw new ValidationException(["Trạng thái duyệt không hợp lệ."]);

        if (entity.CreatedByRole == "Owner")
        {
            // Owner-created promotions (never System-funded) are reviewed once by an admin.
            if (entity.ApprovalStatus != "Pending")
                throw new ValidationException(["Mã này không ở trạng thái chờ duyệt."]);

            entity.ApprovalStatus = status;
        }
        else
        {
            // Platform-funded vouchers created by an admin need a second, different admin.
            if (entity.ApprovalStatus != "PendingAdmin")
            {
                throw new ValidationException([
                    "Mã do admin tạo chỉ duyệt ở trạng thái chờ admin thứ hai (PendingAdmin)."]);
            }
            if (entity.CreatedByUserId.HasValue && entity.CreatedByUserId.Value == actorUserId)
            {
                throw new ValidationException([
                    "Bạn là người tạo voucher này. Cần một admin khác duyệt để tránh một người tự cam kết tiền của nền tảng."]);
            }

            if (status == "Rejected")
            {
                entity.ApprovalStatus = "Rejected";
            }
            else
            {
                // SHARED scoped to one owner also needs that owner's consent because
                // they bear a real share. SYSTEM is fully platform-funded, so the
                // second admin approval is enough.
                entity.ApprovalStatus =
                    entity.OwnerId.HasValue && entity.WhoBears == "Shared"
                        ? "Pending"
                        : "Approved";
            }
        }

        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return await MapOneAsync(entity, null, ct);
    }

    /// <summary>
    /// Admin-published global campaigns this owner is invited to. Includes expired
    /// ones so the owner UI can show "Đã hết hạn" instead of silently hiding them.
    /// </summary>
    public async Task<List<PromotionResponse>> GetInvitationsForOwnerAsync(long ownerId, CancellationToken ct)
    {
        // Reuse the paged list contract (large page) rather than adding another
        // repository method: only Admin-created global campaigns qualify.
        var candidates = await _repo.GetListAsync(null, null, 1, 1000, ct);
        var campaigns = candidates
            .Where(p => p.OwnerId is null
                        && p.IsActive
                        && p.CreatedByRole == "Admin"
                        && p.ApprovalStatus == "Approved"
                        && PromotionEligibility.RequiresOwnerOptIn(p))
            .ToList();

        return await MapManyAsync(campaigns, ownerId, ct);
    }

    /// <summary>
    /// Owner opt-in/opt-out for a global campaign. The owner identity is supplied by
    /// the authenticated controller, never by the client body.
    ///
    /// Opt-out is refused once this owner has live (not released) usages: the
    /// bookings and their sponsorship snapshots stay valid, so the platform must not
    /// pretend the participation — and the money behind it — never happened.
    /// </summary>
    public async Task<PromotionResponse> SetParticipationAsync(
        long promotionId, long ownerId, bool accept, CancellationToken ct)
    {
        if (_participationRepo is null)
            throw new ValidationException(["Chức năng đăng ký tham gia chiến dịch chưa được cấu hình."]);

        var promo = await _repo.GetByIdAsync(promotionId, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");

        if (!PromotionEligibility.RequiresOwnerOptIn(promo))
            throw new ValidationException(["Mã này không phải chiến dịch chung cần chủ xe đăng ký tham gia."]);
        if (promo.CreatedByRole != "Admin")
            throw new ValidationException(["Chỉ được tham gia chiến dịch do Admin phát hành."]);
        if (promo.ApprovalStatus != "Approved")
            throw new ValidationException(["Chiến dịch chưa được Admin phát hành."]);

        var current = await _participationRepo.GetAsync(promotionId, ownerId, ct);
        var now = DateTime.UtcNow;
        string status;

        if (accept)
        {
            // Opting in to a campaign that can no longer be used would toast a
            // success the checkout then contradicts on every booking.
            if (!promo.IsActive)
                throw new ValidationException(["Chiến dịch đã bị tạm dừng, không thể đăng ký tham gia."]);
            if (promo.EndAt.HasValue && promo.EndAt.Value < now)
                throw new ValidationException(["Chiến dịch đã hết hạn, không thể đăng ký tham gia."]);
            status = OwnerPromotionParticipationStatuses.Accepted;
        }
        else if (current?.Status == OwnerPromotionParticipationStatuses.Accepted)
        {
            var liveUsages = await _participationRepo.CountLiveUsagesForOwnerAsync(promotionId, ownerId, ct);
            if (liveUsages > 0)
                throw new ValidationException([
                    "Không thể rút khỏi chiến dịch khi đã có booking sử dụng mã này. Các nghĩa vụ tài chính đã phát sinh vẫn được giữ nguyên."]);
            status = OwnerPromotionParticipationStatuses.Withdrawn;
        }
        else if (current?.Status == OwnerPromotionParticipationStatuses.Withdrawn)
        {
            status = OwnerPromotionParticipationStatuses.Withdrawn;
        }
        else
        {
            status = OwnerPromotionParticipationStatuses.Rejected;
        }

        await _participationRepo.UpsertAsync(promotionId, ownerId, status, now, ct);
        return await MapOneAsync(promo, ownerId, ct);
    }

    public async Task<PromotionParticipationResponse?> GetParticipationAsync(
        long promotionId, long ownerId, CancellationToken ct)
    {
        if (_participationRepo is null)
            return null;
        var row = await _participationRepo.GetAsync(promotionId, ownerId, ct);
        return row is null
            ? null
            : new PromotionParticipationResponse
            {
                PromotionId = row.PromotionId,
                OwnerId = row.OwnerId,
                Status = row.Status,
                AcceptedAt = row.AcceptedAt,
                RejectedAt = row.RejectedAt,
                WithdrawnAt = row.WithdrawnAt,
                UpdatedAt = row.UpdatedAt,
            };
    }

    public async Task<List<PromotionOwnerOptionResponse>> GetOwnerOptionsAsync(CancellationToken ct)
    {
        if (_userRepo is null)
            return [];
        var owners = await _userRepo.GetUsersByRoleAsync(["Owner"], ct);
        return owners
            .Where(o => string.Equals(o.Status, "Active", StringComparison.Ordinal))
            .OrderBy(o => o.FullName)
            .Select(o => new PromotionOwnerOptionResponse
            {
                Id = o.Id,
                FullName = o.FullName,
                Email = o.Email,
                Phone = o.Phone,
            })
            .ToList();
    }

    // ---------------------------------------------------------------- mapping

    private async Task<PromotionResponse> MapOneAsync(Promotion promo, long? viewerOwnerId, CancellationToken ct)
        => (await MapManyAsync([promo], viewerOwnerId, ct))[0];

    private async Task<List<PromotionResponse>> MapManyAsync(
        IReadOnlyCollection<Promotion> promos, long? viewerOwnerId, CancellationToken ct)
    {
        if (promos.Count == 0)
            return [];

        Dictionary<long, string>? ownerNames = null;
        if (_userRepo is not null)
        {
            var ownerIds = promos.Where(p => p.OwnerId.HasValue)
                .Select(p => p.OwnerId!.Value)
                .Distinct()
                .ToList();
            if (ownerIds.Count > 0)
            {
                var owners = await _userRepo.GetUsersByIdsAsync(ownerIds, ct);
                ownerNames = owners.ToDictionary(o => o.Id, o => o.FullName);
            }
        }

        Dictionary<long, PromotionParticipationCounts> counts = [];
        if (_participationRepo is not null)
            counts = await _participationRepo.GetCountsAsync(promos.Select(p => p.Id), ct);

        Dictionary<long, string> participationByPromotion = [];
        if (viewerOwnerId.HasValue && _participationRepo is not null)
        {
            var rows = await _participationRepo.GetByPromotionsAsync(
                promos.Select(p => p.Id), viewerOwnerId.Value, ct);
            participationByPromotion = rows.ToDictionary(r => r.PromotionId, r => r.Status);
        }

        var hasGlobalCampaign = promos.Any(PromotionEligibility.RequiresOwnerOptIn);
        var totalOwners = 0;
        if (hasGlobalCampaign && _userRepo is not null)
        {
            var owners = await _userRepo.GetUsersByRoleAsync(["Owner"], ct);
            totalOwners = owners.Count;
        }

        var result = new List<PromotionResponse>(promos.Count);
        foreach (var p in promos)
        {
            var response = MapToResponse(p);
            response.Scope = ResolveScope(p);
            if (p.OwnerId.HasValue && ownerNames is not null
                && ownerNames.TryGetValue(p.OwnerId.Value, out var ownerName))
            {
                response.OwnerName = ownerName;
            }

            if (counts.TryGetValue(p.Id, out var c))
            {
                response.AcceptedOwnerCount = c.Accepted;
                response.RejectedOwnerCount = c.Rejected;
                response.WithdrawnOwnerCount = c.Withdrawn;
            }

            if (PromotionEligibility.RequiresOwnerOptIn(p))
            {
                response.PendingOwnerCount = Math.Max(0,
                    totalOwners
                    - response.AcceptedOwnerCount
                    - response.RejectedOwnerCount
                    - response.WithdrawnOwnerCount);

                if (viewerOwnerId.HasValue)
                {
                    response.ParticipationStatus = participationByPromotion.TryGetValue(p.Id, out var status)
                        ? status
                        : OwnerPromotionParticipationStatuses.Pending;
                }
            }

            result.Add(response);
        }

        return result;
    }

    private static string ResolveScope(Promotion p)
    {
        if (p.OwnerId.HasValue)
            return "OwnerSpecific";
        return p.WhoBears switch
        {
            "Shared" => "GlobalSharedCampaign",
            "Owner" => "GlobalOwnerCampaign",
            _ => "System",
        };
    }

    // -------------------------------------------------------------- validation

    private static void ValidateDiscountType(string discountType)
    {
        if (discountType is not ("Fixed" or "Percentage"))
            throw new ValidationException(["Loại giảm giá không hợp lệ."]);
    }

    private static void ValidateVehicleType(string vehicleType)
    {
        if (vehicleType is not ("All" or "Motorbike" or "Car"))
            throw new ValidationException(["Loại xe không hợp lệ."]);
    }

    private static void ValidateWhoBears(string whoBears)
    {
        if (whoBears is not ("System" or "Owner" or "Shared"))
            throw new ValidationException(["Bên chịu chi phí không hợp lệ."]);
    }

    private static void ValidateTextLengths(string? code, string? name, string? description)
    {
        if (code is not null && code.Trim().Length > MaxPromotionCodeLength)
            throw new ValidationException([$"Mã khuyến mãi không được vượt quá {MaxPromotionCodeLength} ký tự."]);
        if (name is not null && name.Trim().Length > MaxPromotionNameLength)
            throw new ValidationException([$"Tên khuyến mãi không được vượt quá {MaxPromotionNameLength} ký tự."]);
        if (description is not null && description.Trim().Length > MaxPromotionDescriptionLength)
            throw new ValidationException([$"Mô tả không được vượt quá {MaxPromotionDescriptionLength} ký tự."]);
    }

    private static void ValidateCreateFinancials(string discountType, string whoBears, CreatePromotionRequest req)
    {
        ValidateTextLengths(req.Code, req.Name, req.Description);
        if (req.DiscountValue <= 0)
            throw new ValidationException(["Giá trị giảm giá phải lớn hơn 0."]);
        if (discountType == "Percentage" && req.DiscountValue > 100)
            throw new ValidationException(["Phần trăm giảm giá không được vượt quá 100%."]);
        if (discountType == "Fixed" && req.DiscountValue > MaxPromotionAmount)
            throw new ValidationException([$"Giá trị giảm không được vượt quá {MaxPromotionAmountText} VNĐ."]);
        if (req.MaxDiscountAmount is { } maxDiscount)
        {
            if (maxDiscount <= 0)
                throw new ValidationException(["Giảm tối đa phải lớn hơn 0."]);
            if (maxDiscount > MaxPromotionAmount)
                throw new ValidationException([$"Giảm tối đa không được vượt quá {MaxPromotionAmountText} VNĐ."]);
        }
        if (req.MinOrderAmount is { } minOrder)
        {
            if (minOrder < 0)
                throw new ValidationException(["Đơn hàng tối thiểu không được là số âm."]);
            if (minOrder > MaxPromotionAmount)
                throw new ValidationException([$"Đơn hàng tối thiểu không được vượt quá {MaxPromotionAmountText} VNĐ."]);
        }
        if (req.MaxUsageCount < 1)
            throw new ValidationException(["Số lần sử dụng phải lớn hơn hoặc bằng 1."]);
        if (req.StartAt == default)
            throw new ValidationException(["Vui lòng chọn ngày bắt đầu."]);
        if (req.EndAt.HasValue && ToUtc(req.EndAt.Value) < ToUtc(req.StartAt))
            throw new ValidationException(["Ngày kết thúc phải sau ngày bắt đầu."]);
        if (whoBears == "Shared")
        {
            if (req.OwnerBearsPercent is null or <= 0 or >= 100)
                throw new ValidationException(["Phần trăm chủ xe chịu phải lớn hơn 0 và nhỏ hơn 100."]);
            if (req.OwnerBearsPercent.Value < MinOwnerBearsPercent)
                throw new ValidationException([
                    $"Voucher Shared phải để chủ xe chịu tối thiểu {MinOwnerBearsPercent:0}% giá trị giảm; " +
                    "thấp hơn mức này nghĩa là nền tảng chịu gần như toàn bộ chi phí, hãy dùng voucher System."]);
        }
    }

    private static void ValidateUpdateFinancials(Promotion entity, UpdatePromotionRequest req)
    {
        if (req.DiscountType is not null)
            ValidateDiscountType(req.DiscountType);

        ValidateTextLengths(null, req.Name, req.Description);

        var effectiveDiscountType = req.DiscountType ?? entity.DiscountType;
        if (req.DiscountValue.HasValue && req.DiscountValue.Value <= 0)
            throw new ValidationException(["Giá trị giảm giá phải lớn hơn 0."]);
        if (req.DiscountType is not null || req.DiscountValue.HasValue)
        {
            // Validate the value that will actually be stored. Switching a Fixed
            // promotion to Percentage must not keep a raw VND amount as "percent".
            var effectiveValue = req.DiscountValue ?? entity.DiscountValue;
            if (effectiveDiscountType == "Percentage" && effectiveValue > 100)
                throw new ValidationException(["Phần trăm giảm giá không được vượt quá 100%."]);
            if (effectiveDiscountType == "Fixed" && effectiveValue > MaxPromotionAmount)
                throw new ValidationException([$"Giá trị giảm không được vượt quá {MaxPromotionAmountText} VNĐ."]);
        }
        if (req.MaxDiscountAmount is { } maxDiscount && entity.MaxDiscountAmount != maxDiscount)
        {
            if (maxDiscount <= 0)
                throw new ValidationException(["Giảm tối đa phải lớn hơn 0."]);
            if (maxDiscount > MaxPromotionAmount)
                throw new ValidationException([$"Giảm tối đa không được vượt quá {MaxPromotionAmountText} VNĐ."]);
        }
        if (req.MinOrderAmount is { } minOrder && entity.MinOrderAmount != minOrder)
        {
            if (minOrder < 0)
                throw new ValidationException(["Đơn hàng tối thiểu không được là số âm."]);
            if (minOrder > MaxPromotionAmount)
                throw new ValidationException([$"Đơn hàng tối thiểu không được vượt quá {MaxPromotionAmountText} VNĐ."]);
        }
        if (req.MaxUsageCount is < 1)
            throw new ValidationException(["Số lần sử dụng phải lớn hơn hoặc bằng 1."]);
        if (req.VehicleType is not null)
            ValidateVehicleType(req.VehicleType);
        if (req.WhoBears is not null)
        {
            ValidateWhoBears(req.WhoBears);
            if (req.WhoBears == "Shared")
            {
                if (req.OwnerBearsPercent is null or <= 0 or >= 100)
                    throw new ValidationException(["Phần trăm chủ xe chịu phải lớn hơn 0 và nhỏ hơn 100."]);
                if (req.OwnerBearsPercent.Value < MinOwnerBearsPercent)
                    throw new ValidationException([
                        $"Voucher Shared phải để chủ xe chịu tối thiểu {MinOwnerBearsPercent:0}% giá trị giảm; " +
                        "thấp hơn mức này nghĩa là nền tảng chịu gần như toàn bộ chi phí, hãy dùng voucher System."]);
            }
        }
        else if (entity.WhoBears == "Shared" && req.OwnerBearsPercent is { } split)
        {
            if (split <= 0 || split >= 100)
                throw new ValidationException(["Phần trăm chủ xe chịu phải lớn hơn 0 và nhỏ hơn 100."]);
            if (split < MinOwnerBearsPercent)
                throw new ValidationException([
                    $"Voucher Shared phải để chủ xe chịu tối thiểu {MinOwnerBearsPercent:0}% giá trị giảm; " +
                    "thấp hơn mức này nghĩa là nền tảng chịu gần như toàn bộ chi phí, hãy dùng voucher System."]);
        }

        var effectiveStart = req.StartAt.HasValue ? ToUtc(req.StartAt.Value) : entity.StartAt;
        DateTime? effectiveEnd = req.EndAt.HasValue
            ? ToUtc(req.EndAt.Value)
            : (req.ClearEndAt == true ? null : entity.EndAt);
        if (effectiveEnd.HasValue && effectiveEnd.Value < effectiveStart)
            throw new ValidationException(["Ngày kết thúc phải sau ngày bắt đầu."]);
    }

    // D9: only an actual value change counts as a policy change. The admin form
    // always submits every field, so presence alone must not block a no-op save.
    private static bool HasFinancialPolicyChange(Promotion entity, UpdatePromotionRequest req)
    {
        if (req.DiscountType is not null && !string.Equals(entity.DiscountType, req.DiscountType, StringComparison.Ordinal))
            return true;
        if (req.DiscountValue.HasValue && entity.DiscountValue != req.DiscountValue.Value)
            return true;
        if (req.MaxDiscountAmount.HasValue && entity.MaxDiscountAmount != req.MaxDiscountAmount.Value)
            return true;
        if (req.MaxDiscountAmount is null && req.ClearMaxDiscountAmount == true && entity.MaxDiscountAmount is not null)
            return true;
        if (req.MinOrderAmount.HasValue && entity.MinOrderAmount != req.MinOrderAmount.Value)
            return true;
        if (req.MinOrderAmount is null && req.ClearMinOrderAmount == true && entity.MinOrderAmount is not null)
            return true;
        if (req.VehicleType is not null && !string.Equals(entity.VehicleType, req.VehicleType, StringComparison.Ordinal))
            return true;
        if (req.WhoBears is not null && !string.Equals(entity.WhoBears, req.WhoBears, StringComparison.Ordinal))
            return true;
        if ((req.WhoBears ?? entity.WhoBears) == "Shared"
            && req.OwnerBearsPercent.HasValue
            && entity.OwnerBearsPercent != req.OwnerBearsPercent.Value)
            return true;
        if (req.StartAt.HasValue && entity.StartAt != ToUtc(req.StartAt.Value))
            return true;
        if (req.EndAt.HasValue && entity.EndAt != ToUtc(req.EndAt.Value))
            return true;
        if (req.EndAt is null && req.ClearEndAt == true && entity.EndAt is not null)
            return true;
        if (req.MaxUsageCount.HasValue && entity.MaxUsageCount != req.MaxUsageCount.Value)
            return true;
        return false;
    }

    private static PromotionResponse MapToResponse(Promotion p) => new()
    {
        Id = p.Id,
        Code = p.Code,
        Name = p.Name,
        Description = p.Description,
        DiscountType = p.DiscountType,
        DiscountValue = p.DiscountValue,
        MaxDiscountAmount = p.MaxDiscountAmount,
        MinOrderAmount = p.MinOrderAmount,
        VehicleType = p.VehicleType,
        WhoBears = p.WhoBears,
        OwnerBearsPercent = p.OwnerBearsPercent,
        OwnerId = p.OwnerId,
        StartAt = p.StartAt,
        EndAt = p.EndAt,
        MaxUsageCount = p.MaxUsageCount,
        UsageCount = p.UsageCount,
        IsActive = p.IsActive,
        ApprovalStatus = p.ApprovalStatus,
        CreatedByRole = p.CreatedByRole,
        CreatedByUserId = p.CreatedByUserId,
        CreatedAt = p.CreatedAt,
    };

    private static ApplyPromotionResponse Fail(string msg) => new() { Success = false, Message = msg };

    private static DateTime ToUtc(DateTime dt)
    {
        if (dt.Kind == DateTimeKind.Utc) return dt;
        if (dt.Kind == DateTimeKind.Local) return dt.ToUniversalTime();
        return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
    }
}
