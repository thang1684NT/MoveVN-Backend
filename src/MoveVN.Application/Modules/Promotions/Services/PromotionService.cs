using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Promotions.Services;

public class PromotionService : IPromotionService
{
    private const decimal MaxPromotionAmount = 1_000_000_000m;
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

    public PromotionService(
        IPromotionRepository repo,
        IDynamicPricingService? pricingService = null,
        ISystemConfigService? systemConfigService = null,
        ISponsorBudgetRepository? sponsorBudgetRepo = null,
        ISponsorObligationRepository? sponsorObligationRepo = null)
    {
        _repo = repo;
        _pricingService = pricingService;
        _systemConfigService = systemConfigService;
        _sponsorBudgetRepo = sponsorBudgetRepo;
        _sponsorObligationRepo = sponsorObligationRepo;
    }

    public async Task<PromotionResponse> CreateAsync(CreatePromotionRequest req, long? ownerIdOverride, CancellationToken ct = default)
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
            OwnerId = ownerIdOverride ?? (whoBears == "System" ? null : req.OwnerId),
            StartAt = ToUtc(req.StartAt),
            EndAt = req.EndAt.HasValue ? ToUtc(req.EndAt.Value) : null,
            MaxUsageCount = req.MaxUsageCount,
            IsActive = true,
            ApprovalStatus = whoBears == "System" && ownerIdOverride == null ? "Approved" : "Pending",
            CreatedByRole = ownerIdOverride.HasValue ? "Owner" : "Admin",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };

        await _repo.AddAsync(entity, ct);
        await _repo.SaveChangesAsync(ct);

        return MapToResponse(entity);
    }

    public async Task<PromotionResponse> UpdateAsync(long id, UpdatePromotionRequest req, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");

        if (req.Name is not null && string.IsNullOrWhiteSpace(req.Name))
            throw new ValidationException(new[] { "Tên khuyến mãi là bắt buộc." });

        ValidateUpdateFinancials(entity, req);

        // D9: bookings đã dùng voucher phải giữ snapshot chính sách tại thời điểm
        // áp dụng. Chặn sửa các trường ảnh hưởng tài chính sau khi đã phát sinh
        // lượt sử dụng; Name/Description/IsActive vẫn được sửa, tắt hoạt động
        // dùng ToggleActiveAsync. Muốn đổi chính sách thì tạo mã mới.
        // Chỉ chặn khi giá trị thực sự đổi, không phải khi request gửi kèm
        // trường (form chỉnh sửa gửi toàn bộ trường).
        if (entity.UsageCount > 0 && HasFinancialPolicyChange(entity, req))
            throw new AppException(ErrorCode.PROMO_POLICY_LOCKED, new[] { "Mã đã phát sinh lượt sử dụng, không được sửa chính sách (giá trị giảm, giới hạn, loại xe, bên chịu, thời hạn, quota). Hãy tạo mã mới." });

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
        if (req.StartAt.HasValue) entity.StartAt = ToUtc(req.StartAt.Value);
        if (req.EndAt.HasValue) entity.EndAt = ToUtc(req.EndAt.Value);
        else if (req.ClearEndAt == true) entity.EndAt = null;
        if (req.MaxUsageCount.HasValue) entity.MaxUsageCount = req.MaxUsageCount.Value;
        if (req.IsActive.HasValue) entity.IsActive = req.IsActive.Value;
        entity.UpdatedAt = DateTime.UtcNow;

        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return MapToResponse(entity);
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
        return entity is null ? null : MapToResponse(entity);
    }

    public async Task<(List<PromotionResponse> Items, int TotalCount)> GetListAsync(
        string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct)
    {
        var total = await _repo.GetListCountAsync(keyword, isActive, ct);
        var items = await _repo.GetListAsync(keyword, isActive, page, pageSize, ct);
        return (items.Select(MapToResponse).ToList(), total);
    }

    public async Task<ApplyPromotionResponse> ValidateAndCalculateAsync(
        ApplyPromotionRequest req, long customerId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.Code))
            return Fail("Mã khuyến mãi là bắt buộc.");

        var code = req.Code.Trim().ToUpperInvariant();
        var promo = await _repo.GetByCodeAsync(code, ct);
        if (promo is null)
            return Fail("Mã khuyến mãi không tồn tại.");
        // One shared rule for preview AND creation, so the UI can never advertise a
        // code that checkout rejects (see PromotionEligibility).
        if (PromotionEligibility.Check(promo, DateTime.UtcNow) is { } ineligible)
            return Fail(ineligible);

        // Authoritative order amount. When the client sends the rental window the
        // server prices it exactly like booking creation (dynamic quote + long-rental
        // tier discount) instead of trusting the posted TotalAmount.
        var orderAmount = req.TotalAmount;
        var pricedByServer = false;
        if (_pricingService is not null && req.VehicleId > 0
            && req.StartDate.HasValue && req.EndDate.HasValue)
        {
            var start = RentalAvailabilityRules.InputToUtc(req.StartDate.Value);
            var end = RentalAvailabilityRules.InputToUtc(req.EndDate.Value);
            if (end <= start)
                return Fail("Thời gian thuê không hợp lệ.");

            var totalDays = Math.Max(1, (int)Math.Ceiling((end - start).TotalDays));
            var quote = await _pricingService.CreateQuoteAsync(
                req.VehicleId, start, end, persistQuote: false, ct);
            orderAmount = PromotionDiscountCalculator.ApplyRentalTierDiscount(quote.TotalDynamicPrice, totalDays);
            pricedByServer = true;
        }

        if (orderAmount <= 0m)
            return Fail("Không xác định được giá trị đơn thuê.");

        if (promo.MinOrderAmount.HasValue && orderAmount < promo.MinOrderAmount.Value)
            return Fail($"Đơn hàng tối thiểu {promo.MinOrderAmount.Value:N0}đ để sử dụng mã này.");

        if (promo.VehicleType != "All")
        {
            var vehicle = await _repo.GetVehicleByIdAsync(req.VehicleId, ct);
            if (vehicle is null)
                return Fail("Không tìm thấy xe.");

            if (promo.VehicleType == "Motorbike" && vehicle.VehicleType != "Motorbike")
                return Fail("Mã này chỉ áp dụng cho xe máy.");
            if (promo.VehicleType == "Car" && vehicle.VehicleType != "Car")
                return Fail("Mã này chỉ áp dụng cho ô tô.");
        }

        if (promo.OwnerId.HasValue && promo.WhoBears is "Owner" or "Shared")
        {
            var vehicle = await _repo.GetVehicleByIdAsync(req.VehicleId, ct);
            if (vehicle is null)
                return Fail("Không tìm thấy xe.");
            if (vehicle.OwnerId != promo.OwnerId.Value)
                return Fail("Mã này không áp dụng cho xe này.");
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

    public async Task<List<PromotionResponse>> GetActiveForCustomerAsync(long? vehicleId, CancellationToken ct)
    {
        var promos = await _repo.GetActivePromotionsAsync(DateTime.UtcNow, ct);

        if (vehicleId.HasValue)
        {
            var vehicle = await _repo.GetVehicleByIdAsync(vehicleId.Value, ct);
            if (vehicle is not null)
                promos = promos.Where(p => p.VehicleType == "All" || p.VehicleType == vehicle.VehicleType).ToList();
        }

        return promos.Select(MapToResponse).ToList();
    }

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
        if (whoBears == "Shared" && (req.OwnerBearsPercent is null or <= 0 or >= 100))
            throw new ValidationException(["Phần trăm chủ xe chịu phải lớn hơn 0 và nhỏ hơn 100."]);
    }

    private static void ValidateUpdateFinancials(Promotion entity, UpdatePromotionRequest req)
    {
        if (req.DiscountType is not null)
            ValidateDiscountType(req.DiscountType);

        ValidateTextLengths(null, req.Name, req.Description);

        var effectiveDiscountType = req.DiscountType ?? entity.DiscountType;
        if (req.DiscountValue.HasValue)
        {
            if (req.DiscountValue.Value <= 0)
                throw new ValidationException(["Giá trị giảm giá phải lớn hơn 0."]);
            if (effectiveDiscountType == "Percentage" && req.DiscountValue.Value > 100)
                throw new ValidationException(["Phần trăm giảm giá không được vượt quá 100%."]);
            if (effectiveDiscountType == "Fixed" && req.DiscountValue.Value > MaxPromotionAmount)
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
            if (req.WhoBears == "Shared" && (req.OwnerBearsPercent is null or <= 0 or >= 100))
                throw new ValidationException(["Phần trăm chủ xe chịu phải lớn hơn 0 và nhỏ hơn 100."]);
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
        if (req.WhoBears == "Shared" && req.OwnerBearsPercent.HasValue && entity.OwnerBearsPercent != req.OwnerBearsPercent.Value)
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
        CreatedAt = p.CreatedAt,
    };

    private static ApplyPromotionResponse Fail(string msg) => new() { Success = false, Message = msg };

    public async Task<PromotionResponse> ApproveAsync(long id, long ownerId, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        if (entity.CreatedByRole != "Admin")
            throw new ValidationException(["Chỉ duyệt được mã do admin tạo."]);
        if (entity.OwnerId != null && entity.OwnerId != ownerId)
            throw new ValidationException(["Bạn không có quyền duyệt mã này."]);
        if (entity.ApprovalStatus != "Pending")
            throw new ValidationException(["Mã này không ở trạng thái chờ duyệt."]);
        entity.ApprovalStatus = "Approved";
        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return MapToResponse(entity);
    }

    public async Task<PromotionResponse> RejectAsync(long id, long ownerId, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        if (entity.CreatedByRole != "Admin")
            throw new ValidationException(["Chỉ từ chối được mã do admin tạo."]);
        if (entity.OwnerId != null && entity.OwnerId != ownerId)
            throw new ValidationException(["Bạn không có quyền từ chối mã này."]);
        if (entity.ApprovalStatus != "Pending")
            throw new ValidationException(["Mã này không ở trạng thái chờ duyệt."]);
        entity.ApprovalStatus = "Rejected";
        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return MapToResponse(entity);
    }

    public async Task<List<PromotionResponse>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct)
    {
        var items = await _repo.GetPendingForOwnerAsync(ownerId, ct);
        return items.Select(MapToResponse).ToList();
    }

    public async Task<List<PromotionResponse>> GetMyPromotionsAsync(long ownerId, CancellationToken ct)
    {
        var items = await _repo.GetMyPromotionsAsync(ownerId, ct);
        return items.Select(MapToResponse).ToList();
    }

    public async Task<PromotionResponse> AdminUpdateApprovalAsync(long id, string status, CancellationToken ct)
    {
        var entity = await _repo.GetByIdAsync(id, ct)
            ?? throw new NotFoundException("Không tìm thấy mã khuyến mãi.");
        if (entity.CreatedByRole != "Owner")
            throw new ValidationException(["Admin chỉ duyệt/từ chối mã do chủ xe tạo."]);
        if (entity.ApprovalStatus != "Pending")
            throw new ValidationException(["Mã này không ở trạng thái chờ duyệt."]);
        entity.ApprovalStatus = status;
        entity.UpdatedAt = DateTime.UtcNow;
        _repo.Update(entity);
        await _repo.SaveChangesAsync(ct);
        return MapToResponse(entity);
    }

    private static DateTime ToUtc(DateTime dt)
    {
        if (dt.Kind == DateTimeKind.Utc) return dt;
        if (dt.Kind == DateTimeKind.Local) return dt.ToUniversalTime();
        return DateTime.SpecifyKind(dt, DateTimeKind.Utc);
    }
}
