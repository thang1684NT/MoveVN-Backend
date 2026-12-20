using System.Text.Json;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Disputes.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.VoucherClaims.Interfaces;
using Microsoft.Extensions.Logging;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Application.Modules.Bookings.Services;

public partial class BookingService : IBookingService
{
    private static readonly TimeSpan DepositPaymentWindow = TimeSpan.FromHours(2);
    private const double LatePickupAcceptWindowHours = 24;
    private readonly IBookingRepository _repo;
    private readonly IEmailSender _emailSender;
    private readonly IUserRepository _userRepo;
    private readonly IBookingRiskScorer _bookingRiskScorer;
    private readonly INotificationService _notificationService;
    private readonly IRedisLockService _redisLockService;
    private readonly ICustomerDriverLicenseRepository _customerLicenseRepo;
    private readonly IBookingWalletService _walletService;
    private readonly IDisputeRepository _disputeRepository;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly IVehicleCatalogRepository _catalogRepository;
    private readonly IPromotionRepository _promoRepo;
    private readonly ILogger<BookingService> _logger;
    private readonly ISystemConfigService _systemConfigService;
    private readonly IDynamicPricingService _dynamicPricingService;
    private readonly IContractService _contractService;
    private readonly IAuditLogRepository _auditLogRepository;
    private readonly IAuditLogService _auditLog;
    private readonly ISponsorObligationService? _sponsorObligationService;
    private readonly ISponsorObligationRepository? _sponsorObligationRepo;
    private readonly ISponsorBudgetRepository? _sponsorBudgetRepo;
    private readonly ISponsorReversalService? _sponsorReversalService;
    private readonly IVoucherClaimRepository? _voucherClaimRepo;
    private readonly IOwnerPromotionParticipationRepository? _participationRepo;


    public BookingService(
        IBookingRepository repo,
        IEmailSender emailSender,
        IUserRepository userRepo,
        IBookingRiskScorer bookingRiskScorer,
        INotificationService notificationService,
        IRedisLockService redisLockService,
        ICustomerDriverLicenseRepository customerLicenseRepo,
        IBookingWalletService walletService,
        IDisputeRepository disputeRepository,
        ICloudinaryService cloudinaryService,
        IVehicleCatalogRepository catalogRepository,
        IPromotionRepository promoRepo,
        ISystemConfigService systemConfigService,
        ILogger<BookingService> logger,
        IDynamicPricingService dynamicPricingService,
        IContractService contractService,
        IAuditLogRepository auditLogRepository,
        IAuditLogService auditLog,
        ISponsorObligationService? sponsorObligationService = null,
        ISponsorObligationRepository? sponsorObligationRepo = null,
        ISponsorBudgetRepository? sponsorBudgetRepo = null,
        ISponsorReversalService? sponsorReversalService = null,
        IVoucherClaimRepository? voucherClaimRepo = null,
        IOwnerPromotionParticipationRepository? participationRepo = null)
    {
        _repo = repo;
        _emailSender = emailSender;
        _userRepo = userRepo;
        _bookingRiskScorer = bookingRiskScorer;
        _notificationService = notificationService;
        _redisLockService = redisLockService;
        _customerLicenseRepo = customerLicenseRepo;
        _walletService = walletService;
        _disputeRepository = disputeRepository;
        _cloudinaryService = cloudinaryService;
        _catalogRepository = catalogRepository;
        _promoRepo = promoRepo;
        _systemConfigService = systemConfigService;
        _logger = logger;
        _dynamicPricingService = dynamicPricingService;
        _contractService = contractService;
        _auditLogRepository = auditLogRepository;
        _auditLog = auditLog;
        _sponsorObligationService = sponsorObligationService;
        _sponsorObligationRepo = sponsorObligationRepo;
        _sponsorBudgetRepo = sponsorBudgetRepo;
        _sponsorReversalService = sponsorReversalService;
        _voucherClaimRepo = voucherClaimRepo;
        _participationRepo = participationRepo;
    }

    /// <summary>
    /// Phase 4 (D4-A): gate platform-sponsored vouchers (SYSTEM/SHARED) behind an
    /// explicit feature flag, Admin approval, per-voucher cap and period budget.
    /// OWNER vouchers skip this (zero platform share). Never lets a sponsored
    /// booking through when the flag is off or the budget is exhausted.
    /// </summary>
    private async Task ValidateSponsorVoucherAsync(Promotion promo, decimal promoDiscount, CancellationToken ct)
    {
        var failure = await SponsorVoucherGate.CheckAsync(
            promo, promoDiscount, _systemConfigService, _sponsorBudgetRepo, _sponsorObligationRepo, ct);
        if (failure is not null)
            throw new ValidationException([failure]);
    }

    private static Promotion CreateClaimPromotionTerms(VoucherClaim claim, Promotion current)
        => new()
        {
            Id = current.Id,
            Code = current.Code,
            Name = current.Name,
            Description = current.Description,
            DiscountType = claim.SnapshotDiscountType!,
            DiscountValue = claim.SnapshotDiscountValue!.Value,
            MaxDiscountAmount = claim.SnapshotMaxDiscountAmount,
            MinOrderAmount = claim.SnapshotMinOrderAmount,
            VehicleType = claim.SnapshotVehicleType!,
            WhoBears = claim.SnapshotWhoBears!,
            OwnerBearsPercent = claim.SnapshotOwnerBearsPercent,
            OwnerId = claim.SnapshotOwnerId,
            StartAt = claim.SnapshotStartAt!.Value,
            EndAt = claim.SnapshotEndAt,
            MaxUsageCount = current.MaxUsageCount,
            UsageCount = current.UsageCount,
            IsActive = current.IsActive,
            ApprovalStatus = current.ApprovalStatus,
            CreatedByUserId = current.CreatedByUserId,
        };

    public async Task<BookingResponse> CreateAsync(CreateBookingRequest request, long customerId, CancellationToken cancellationToken = default)
    {
        // Use the same Vietnam wall-time interpretation as search and the calendar.
        request.StartDate = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.InputToUtc(request.StartDate);
        request.EndDate = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.InputToUtc(request.EndDate);

        if (request.StartDate < RentalAvailabilityRules.ReadyAt(DateTime.UtcNow))
            throw new ValidationException(new[] { "Vui lòng chọn giờ nhận cách hiện tại ít nhất 60 phút để chủ xe chuẩn bị xe." });

        if (request.EndDate <= request.StartDate)
            throw new ValidationException(new[] { "Ngày trả phải sau ngày nhận." });

        var vehicle = await _repo.GetVehicleByIdAsync(request.VehicleId, cancellationToken)
            ?? throw new NotFoundException("Xe không tồn tại.");

        MoveVN.Application.Modules.ViolationReports.ViolationVehicleGuard.EnsureCanPublishOrBook(vehicle);
        if (vehicle.Status != "Approved")
            throw new ValidationException(new[] { "Xe không có sẵn để đặt." });

        await _repo.EnsureAvailableAsync(new Booking
        {
            VehicleId = vehicle.Id, OwnerId = vehicle.OwnerId, CustomerId = customerId
        }, cancellationToken);
        var profile = await _repo.GetCustomerProfileByUserIdAsync(customerId, cancellationToken);
        BookingEligibilityRules.EnsureVerifiedProfile(profile);

        var customerLicense = await _customerLicenseRepo.GetByUserIdAndVehicleTypeAsync(customerId, vehicle.VehicleType, cancellationToken);
        if (customerLicense is null)
            throw new ValidationException(new[] { "Bạn chưa xác thực giấy phép lái xe cho loại xe này." });

        // GPLX phải còn hạn đến ngày trả xe (giờ Việt Nam); Không thời hạn/Unknown vẫn cho đặt.
        BookingEligibilityRules.EnsureLicenseNotExpired(customerLicense, request.EndDate);

        if (vehicle.VariantId.HasValue)
        {
            var variant = await _repo.GetVariantByIdAsync(vehicle.VariantId.Value, cancellationToken);
            if (variant?.RequiredLicenseClassId is not null)
            {
                var compatible = await _repo.IsLicenseClassCompatibleAsync(customerLicense.LicenseClass!, variant.RequiredLicenseClassId.Value, cancellationToken);
                if (!compatible)
                {
                    var requiredCode = await _repo.GetLicenseClassCodeByIdAsync(variant.RequiredLicenseClassId.Value, cancellationToken) ?? "phù hợp";
                    var heldCode = string.IsNullOrWhiteSpace(customerLicense.LicenseClass) ? "chưa rõ hạng" : customerLicense.LicenseClass.Trim();
                    var engineCc = A1GrandfatherRule.ParseEngineCc(variant.EngineCapacity);
                    if (A1GrandfatherRule.IsEligible(customerLicense.LicenseClass, customerLicense.LicenseIssueDate, customerLicense.LicenseExpiryStatus, requiredCode, engineCc))
                    {
                        await _auditLog.LogAsync(customerId, "Customer", "Booking.A1GrandfatherAllowed", "Booking", 0,
                            null, JsonSerializer.Serialize(new
                            {
                                vehicleId = vehicle.Id,
                                variantId = variant.Id,
                                heldLicenseClass = heldCode,
                                licenseIssueDate = customerLicense.LicenseIssueDate,
                                requiredCode,
                                engineCc,
                            }), ct: cancellationToken);
                    }
                    else
                    {
                        throw new ValidationException(new[] { BuildLicenseMismatchMessage(heldCode, requiredCode, engineCc, customerLicense.LicenseIssueDate) });
                    }
                }
            }
        }

        if (request.PickupAtVehicle)
        {
            request.PickupAddress = vehicle.Address;
            request.PickupLatitude = vehicle.Latitude;
            request.PickupLongitude = vehicle.Longitude;
        }
        var (deliveryDistanceKm, deliveryFee) = request.PickupAtVehicle
            ? ((decimal?)null, 0m) : await ResolveDeliveryAsync(vehicle, request, cancellationToken);

        // Điểm trả: chặn ngoài phạm vi như điểm nhận; bỏ trống thì trả tại điểm nhận.
        (decimal? returnLatitude, decimal? returnLongitude) = request.PickupAtVehicle && string.IsNullOrWhiteSpace(request.ReturnAddress)
            ? (request.PickupLatitude, request.PickupLongitude)
            : await ResolveReturnAsync(vehicle, request, cancellationToken);
        request.ReturnLatitude = returnLatitude;
        request.ReturnLongitude = returnLongitude;
        if (string.IsNullOrWhiteSpace(request.ReturnAddress))
            request.ReturnAddress = request.PickupAddress;

        // Redis lock duy nhất theo xe cho cả tạo/duyệt/cọc (booking:vehicle:{id}):
        // chống race double-booking khi các luồng chạy song song trên cùng xe.
        var @lock = await _redisLockService.AcquireLockAsync(
            $"booking:vehicle:{request.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (@lock is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        // Mỗi tài khoản chỉ được giữ 1 chuyến chưa hoàn tất (chưa Completed/Cancelled/Rejected).
        // Khóa riêng theo khách để chặn race khi đặt 2 xe khác nhau song song; chỉ tạo booking
        // ở CreateAsync nên giữ khóa tới hết transaction là đủ serialized.
        var customerLock = await _redisLockService.AcquireLockAsync(
            $"booking:customer:{customerId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (customerLock is null)
        {
            await _redisLockService.ReleaseLockAsync(@lock, cancellationToken);
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);
        }

        try
        {
            if (await _repo.CountActiveBookingsByCustomerAsync(customerId, cancellationToken: cancellationToken) > 0)
                throw new ValidationException(new[] { "Bạn đang có chuyến thuê xe chưa hoàn tất. Hãy hoàn thành hoặc hủy chuyến hiện tại trước khi đặt xe mới." });

            var hasOverlap = await _repo.HasOverlapAsync(request.VehicleId, request.StartDate, request.EndDate, null, cancellationToken);
            if (hasOverlap)
            {
                var nextAvailable = await GetNextAvailableDateAsync(request.VehicleId, request.StartDate, request.EndDate, cancellationToken);
                throw new AppException(ErrorCode.BOOKING_OVERLAP, data: nextAvailable.HasValue
                    ? new { nextAvailable = nextAvailable.Value.ToString("yyyy-MM-dd") }
                    : null);
            }

        var totalDays = Math.Max(1, (int)Math.Ceiling((request.EndDate - request.StartDate).TotalDays));
        if (totalDays <= 0)
            throw new ValidationException(new[] { "Thời gian thuê phải ít nhất 1 ngày." });

        var quote = !string.IsNullOrWhiteSpace(request.QuoteId)
            ? await _dynamicPricingService.GetQuoteAsync(request.QuoteId, cancellationToken)
            : null;
        if (quote is null
            || quote.ExpiresAt <= DateTime.UtcNow
            || quote.VehicleId != request.VehicleId
            || quote.StartDateTime != request.StartDate
            || quote.EndDateTime != request.EndDate)
        {
            quote = await _dynamicPricingService.CreateQuoteAsync(
                request.VehicleId,
                request.StartDate,
                request.EndDate,
                persistQuote: false,
                cancellationToken);
        }

        var basePrice = quote.TotalDynamicPrice;
        var discountPercent = GetDiscountPercent(totalDays);
        var discountAmount = Math.Round(basePrice * discountPercent / 100, 0);
        var afterDiscount = basePrice - discountAmount;
        // The listed rental price already includes the platform fee. Keep the
        // customer-facing total unchanged and only split the fee internally.
        var totalAmount = afterDiscount;
        var effectiveDepositPercent = Math.Clamp(Math.Max(20m, vehicle.DepositPercent), 0m, 100m);
        var depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);

        long? promoId = null;
        string? promoCode = null;
        decimal promoDiscount = 0;
        VoucherClaim? voucherClaim = null;

        // If VoucherClaimId is provided, use the claim's snapshot for all calculations
        if (request.VoucherClaimId.HasValue)
        {
            if (_voucherClaimRepo is null)
                throw new InvalidOperationException("Voucher claims are not configured.");

            voucherClaim = await _voucherClaimRepo.GetClaimByIdAsync(request.VoucherClaimId.Value, cancellationToken);
            if (voucherClaim == null)
                throw new ValidationException(["Voucher claim không tồn tại."]);

            if (voucherClaim.CustomerId != customerId)
                throw new ValidationException(["Voucher claim này không thuộc về bạn."]);

            if (voucherClaim.UsedAt.HasValue)
                throw new ValidationException(["Voucher này đã được sử dụng."]);
            if (voucherClaim.IsLegacyClaim)
                throw new ValidationException(["Voucher nhận trước cập nhật không thể dùng trực tiếp."]);
            if (voucherClaim.SnapshotDiscountType is null
                || !voucherClaim.SnapshotDiscountValue.HasValue
                || voucherClaim.SnapshotVehicleType is null
                || voucherClaim.SnapshotWhoBears is null
                || !voucherClaim.SnapshotStartAt.HasValue
                || voucherClaim.SnapshotApprovalStatus is null
                || !voucherClaim.SnapshotIsActive.HasValue
                || (voucherClaim.SnapshotWhoBears == SponsorType.Shared && !voucherClaim.SnapshotOwnerBearsPercent.HasValue))
                throw new ValidationException(["Voucher chưa đủ dữ liệu quyền lợi để áp dụng."]);

            promoId = voucherClaim.PromotionId;
            var promo = await _promoRepo.GetByIdAsync(promoId.Value, cancellationToken);
            if (promo == null)
                throw new ValidationException(["Khuyến mãi liên kết không còn tồn tại."]);

            promoCode = promo.Code;
            var promoTerms = CreateClaimPromotionTerms(voucherClaim, promo);
            var participationStatus = (string?)null;
            var enforceParticipation = PromotionEligibility.RequiresOwnerOptIn(promoTerms);
            if (enforceParticipation && _participationRepo is not null)
            {
                var participation = await _participationRepo.GetAsync(promo.Id, vehicle.OwnerId, cancellationToken);
                participationStatus = participation?.Status ?? OwnerPromotionParticipationStatuses.Pending;
            }
            var eligibilityFailure = PromotionEligibility.Check(
                promoTerms,
                DateTime.UtcNow,
                vehicle,
                totalAmount,
                participationStatus,
                enforceParticipation);
            if (eligibilityFailure is not null)
                throw new ValidationException([eligibilityFailure]);

            promoDiscount = PromotionDiscountCalculator.Calculate(
                totalAmount, promoTerms.DiscountType, promoTerms.DiscountValue, promoTerms.MaxDiscountAmount);

            // Guard: voucher không được ăn hết giá trị đơn thuê
            if (promoDiscount >= totalAmount)
                throw new ValidationException(["Mã giảm giá vượt quá giá trị đơn thuê; vui lòng chọn đơn có giá trị lớn hơn."]);

            if (promoTerms.WhoBears != SponsorType.Owner)
                await ValidateSponsorVoucherAsync(promoTerms, promoDiscount, cancellationToken);

            totalAmount -= promoDiscount;
            depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);
        }
        else if (!string.IsNullOrWhiteSpace(request.PromotionCode))
        {
            var promoCodeTrimmed = request.PromotionCode.Trim().ToUpperInvariant();
            var promo = await _promoRepo.GetByCodeAsync(promoCodeTrimmed, cancellationToken);
            if (promo is null)
                throw new ValidationException(["Mã khuyến mãi không tồn tại."]);
            voucherClaim = _voucherClaimRepo is null
                ? null
                : await _voucherClaimRepo.GetClaimAsync(customerId, promo.Id, cancellationToken);
            if (voucherClaim is not null)
            {
                if (voucherClaim.UsedAt.HasValue)
                    throw new ValidationException(["Voucher này đã được sử dụng."]);
                if (voucherClaim.IsLegacyClaim)
                    throw new ValidationException(["Voucher nhận trước cập nhật không thể dùng trực tiếp."]);
                if (voucherClaim.SnapshotDiscountType is null
                    || !voucherClaim.SnapshotDiscountValue.HasValue
                    || voucherClaim.SnapshotVehicleType is null
                    || voucherClaim.SnapshotWhoBears is null
                    || !voucherClaim.SnapshotStartAt.HasValue
                    || voucherClaim.SnapshotApprovalStatus is null
                    || !voucherClaim.SnapshotIsActive.HasValue
                    || (voucherClaim.SnapshotWhoBears == SponsorType.Shared && !voucherClaim.SnapshotOwnerBearsPercent.HasValue))
                    throw new ValidationException(["Voucher chưa đủ dữ liệu quyền lợi để áp dụng."]);
            }
            var promoForValidation = voucherClaim is null
                ? promo
                : CreateClaimPromotionTerms(voucherClaim, promo);
            // Same shared rule as the preview endpoint. Owner scope is independent of
            // WhoBears, and Admin-published global campaigns require this vehicle's
            // owner to have opted in. Without this check a customer could spend an
            // owner-funded discount on a vehicle outside the campaign scope.
            // The authoritative quota consumption below stays inside the transaction.
            var enforceParticipation = PromotionEligibility.RequiresOwnerOptIn(promoForValidation);
            var participationStatus = (string?)null;
            if (enforceParticipation)
            {
                var participation = await _participationRepo!.GetAsync(
                    promo.Id, vehicle.OwnerId, cancellationToken);
                participationStatus = participation?.Status
                    ?? OwnerPromotionParticipationStatuses.Pending;
            }

            if (PromotionEligibility.Check(
                    promoForValidation,
                    DateTime.UtcNow,
                    vehicle,
                    totalAmount,
                    participationStatus,
                    enforceParticipation) is { } ineligible)
            {
                throw new ValidationException([ineligible]);
            }

            // OWNER và SHARED có gắn chủ xe (voucher bù trừ trả muộn) chỉ dùng được
            // cho xe của chính chủ xe đó — chủ xe là người chịu phần chia 50% của SHARED.
            if (promoForValidation.OwnerId.HasValue && vehicle.OwnerId != promoForValidation.OwnerId.Value)
                throw new ValidationException(["Mã này không áp dụng cho xe này."]);

            promoDiscount = PromotionDiscountCalculator.Calculate(
                totalAmount, promoForValidation.DiscountType, promoForValidation.DiscountValue, promoForValidation.MaxDiscountAmount);

            // Guard: voucher không được ăn hết giá trị đơn thuê (tổng sau giảm
            // phải > 0). Nếu không, đơn sẽ về 0đ và bị chặn ở kiểm tra tổng bên dưới.
            if (promoDiscount >= totalAmount)
                throw new ValidationException(["Mã giảm giá vượt quá giá trị đơn thuê; vui lòng chọn đơn có giá trị lớn hơn."]);

            // D4-A: SYSTEM/SHARED chỉ được áp dụng khi feature flag bật + Admin duyệt
            // + nằm trong trần mỗi voucher và ngân sách kỳ.
            if (promoForValidation.WhoBears != "Owner")
                await ValidateSponsorVoucherAsync(promoForValidation, promoDiscount, cancellationToken);

            promoId = promo.Id;
            promoCode = promo.Code;
            totalAmount -= promoDiscount;
            depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);
        }

        // Phi giao xe tan noi (neu co) cong vao tong sau khi tru khuyen mai.
        if (deliveryFee > 0m)
        {
            totalAmount += deliveryFee;
            depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);
        }

        // Phí nền tảng phải tính trên số tiền thuê THỰC THU sau voucher (và không
        // tính phí giao xe, vì phí giao xe là khoản chuyển cho chủ xe). Trước đây
        // phí được tính trước khi trừ voucher nên khi voucher lớn, tiền cọc không
        // đủ trả phí và chủ xe bị âm/không nhận được tiền dù khách đã trả đủ.
        var feeBase = Math.Max(totalAmount - deliveryFee, 0m);
        var feeRule = await _catalogRepository.GetActivePlatformFeeRuleAsync(vehicle.OwnerId, DateTime.UtcNow, cancellationToken);
        var platformFeeType = feeRule?.FeeType ?? "Percent";
        var platformFeeValue = feeRule?.FeeValue
            ?? await _systemConfigService.GetDecimalAsync(SystemConfigKeys.PlatformFeePercent, 10m, cancellationToken);
        var platformFee = CalculatePlatformFee(feeBase, platformFeeType, platformFeeValue, feeRule?.MinFee, feeRule?.MaxFee);

        if (totalAmount <= 0m)
            throw new ValidationException(new[] { "Tổng giá trị đơn hàng không hợp lệ." });

        if (depositAmount <= 0m)
            throw new ValidationException(new[] { "Số tiền đặt cọc không hợp lệ." });

        if (request.ExpectedTotal.HasValue && (request.ExpectedTotal != totalAmount || request.ExpectedDeposit != depositAmount))
            throw new ValidationException(["ASSISTANT_PRICE_CHANGED"]);
        var createdAt = DateTime.UtcNow;
        var risk = await CalculateBookingRiskAsync(
            customerId,
            request.StartDate,
            totalDays,
            totalAmount,
            depositAmount,
            true,
            createdAt,
            null,
            cancellationToken);

        var booking = new Booking
        {
            BookingCode = GenerateCode(),
            CustomerId = customerId,
            VehicleId = request.VehicleId,
            OwnerId = vehicle.OwnerId,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            TotalDays = totalDays,
            BasePrice = basePrice,
            PlatformFee = platformFee,
            DepositAmount = depositAmount,
            TotalAmount = totalAmount,
            PickupAddress = request.PickupAddress,
            ReturnAddress = request.ReturnAddress ?? request.PickupAddress,
            PickupLatitude = request.PickupLatitude,
            PickupLongitude = request.PickupLongitude,
            ReturnLatitude = request.ReturnLatitude,
            ReturnLongitude = request.ReturnLongitude,
            DeliveryDistanceKm = deliveryDistanceKm,
            DeliveryFee = deliveryFee,
            CustomerNote = request.CustomerNote,
            Status = "Pending",
            RiskScore = risk.Score,
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
            PlatformFeeRuleId = feeRule?.Id,
            PlatformFeeType = platformFeeType,
            PlatformFeeValue = platformFeeValue,
            EscrowStatus = "None",
            SecurityDepositAmount = vehicle.SecurityRequiresDeposit ? vehicle.SecurityDepositAmount : 0,
            PromotionId = promoId,
            PromotionCode = promoCode,
            PromotionDiscount = promoDiscount,
        };

        foreach (var day in quote.DailyPrices)
        {
            booking.PricingDetails.Add(new BookingPricingDetail
            {
                RentalDate = day.RentalDate,
                BasePrice = day.BasePrice,
                DateAdjustment = day.DateAdjustment,
                DemandRate = day.DemandRate,
                DemandAdjustment = day.DemandAdjustment,
                IdleDays = day.IdleDays,
                IdleAdjustment = day.IdleAdjustment,
                TotalAdjustment = day.TotalAdjustment,
                FinalMultiplier = day.FinalMultiplier,
                FinalDailyPrice = day.FinalDailyPrice,
                AppliedRuleNames = JsonSerializer.Serialize(day.AppliedRuleNames),
            });
        }

        // Một transaction duy nhất cho booking + terms + history + promo usage:
        // hỏng bước nào thì rollback hết, không để booking mồ côi hoặc promo trừ tiền mà không ghi usage.
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            await _repo.AddAsync(booking, ct);
            await _repo.SaveChangesAsync(ct);

            await SnapshotSurchargeTermsAsync(booking, vehicle, ct);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = null,
                ToStatus = "Pending",
                ChangedBy = customerId,
                Note = "Customer tạo booking",
            }, ct);
            await _repo.SaveChangesAsync(ct);

            if (promoId.HasValue)
            {
                var promo2 = await _promoRepo.GetByIdAsync(promoId.Value, ct)
                    ?? throw new ValidationException(["Khuyến mãi liên kết không còn tồn tại."]);
                var promoForBooking = voucherClaim is null
                    ? promo2
                    : CreateClaimPromotionTerms(voucherClaim, promo2);

                var requiresParticipation = PromotionEligibility.RequiresOwnerOptIn(promoForBooking);
                var participationStatus = (string?)null;
                if (requiresParticipation && _participationRepo is not null)
                {
                    var participation = await _participationRepo.GetAsync(promo2.Id, vehicle.OwnerId, ct);
                    participationStatus = participation?.Status ?? OwnerPromotionParticipationStatuses.Pending;
                }
                // Recheck the same rental amount as preview, before voucher and delivery.
                var eligibilityFailure = PromotionEligibility.Check(
                    promoForBooking, DateTime.UtcNow, vehicle, afterDiscount,
                    participationStatus, requiresParticipation);
                if (eligibilityFailure is not null)
                    throw new ValidationException([eligibilityFailure]);

                var whoBears = promoForBooking.WhoBears;
                var ownerBearsPercent = promoForBooking.OwnerBearsPercent;
                var snapshotOwnerId = promoForBooking.OwnerId;

                if (whoBears != SponsorType.Owner)
                {
                    var recheck = await SponsorVoucherGate.CheckAsync(
                        promoForBooking, promoDiscount, _systemConfigService, _sponsorBudgetRepo, _sponsorObligationRepo, ct);
                    if (recheck is not null)
                        throw new ValidationException([recheck]);
                }

                // Authoritative quota consumption: conditional UPDATE inside this
                // transaction, so two bookings on different vehicles cannot both take
                // the last slot and a rollback returns the quota automatically.
                if (!await _promoRepo.TryConsumeUsageAsync(promoId.Value, ct))
                    throw new ValidationException(["Mã khuyến mãi đã hết lượt sử dụng."]);

                // Per-customer cap is configurable and OFF by default (0 = unlimited),
                // so turning it on is an explicit business decision. The check runs
                // AFTER the quota UPDATE on purpose: that statement holds a row lock
                // on the promotion until commit, which serializes concurrent bookings
                // of the same code so both cannot pass the count below.
                var perCustomerCap = await _systemConfigService.GetIntAsync(
                    SystemConfigKeys.PromotionMaxUsesPerCustomer, 0, ct);
                if (perCustomerCap > 0)
                {
                    var usedByCustomer = await _promoRepo.CountActiveUsagesByUserAsync(promoId.Value, customerId, ct);
                    if (usedByCustomer >= perCustomerCap)
                        throw new ValidationException(["Bạn đã dùng hết số lượt cho phép của mã khuyến mãi này."]);
                }

                // Attribution only — see VoucherSponsorshipCalculator: systemPaid is an
                // annotation for PromotionUsage, not evidence of an actual transfer.
                // Use snapshot WhoBears and OwnerBearsPercent for cost allocation
                var (ownerPaid, systemPaid) = VoucherSponsorshipCalculator.Split(promoDiscount, whoBears, ownerBearsPercent ?? 0);

                // P1: atomically reserve platform budget before any sponsored side effect.
                // Runs inside this transaction (counter row-lock) so concurrent bookings can
                // never overshoot the period budget; rollback here frees the reservation.
                if (whoBears != SponsorType.Owner
                    && systemPaid > 0m
                    && _sponsorBudgetRepo is not null
                    && await _systemConfigService.GetBoolAsync(SystemConfigKeys.SponsorSystemSharedEnabled, false, ct))
                {
                    var budgetTotal = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.SponsorBudgetTotal, 0m, ct);
                    var perVoucherCap = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.SponsorMaxPerVoucher, 0m, ct);
                    // Re-validate the exact limits used for the reservation: zero/negative
                    // must never turn into an unbounded commitment.
                    if (SponsorConfigurationRules.Validate(budgetTotal, perVoucherCap) is { } configurationError)
                        throw new ValidationException([configurationError]);
                    if (systemPaid > perVoucherCap)
                        throw new ValidationException([$"Phần sàn chịu {systemPaid:N0}đ vượt trần mỗi voucher {perVoucherCap:N0}đ."]);

                    var periodDays = await _systemConfigService.GetIntAsync(SystemConfigKeys.SponsorBudgetPeriodDays, 30, ct);
                    var periodKey = SponsorBudgetGate.PeriodKey(DateTime.UtcNow, periodDays);
                    var reserved = await _sponsorBudgetRepo.TryReserveAsync(
                        periodKey,
                        budgetTotal,
                        systemPaid,
                        promoId.Value,
                        booking.Id,
                        $"sponsor_budget_{booking.Id}",
                        ct);
                    if (!reserved)
                        throw new ValidationException(["Ngân sách tài trợ của nền tảng đã hết cho kỳ hiện tại."]);
                }

                await _promoRepo.AddUsageAsync(new PromotionUsage
                {
                    PromotionId = promoId.Value,
                    BookingId = booking.Id,
                    UserId = customerId,
                    DiscountAmount = promoDiscount,
                    SystemPaidAmount = systemPaid,
                    OwnerPaidAmount = ownerPaid,
                    // Immutable snapshot: who bore the discount and which owner the
                    // OwnerShare belongs to. Use snapshot values.
                    // For System vouchers, there is no owner share, so PromotionOwnerId is null.
                    WhoBears = whoBears,
                    PromotionOwnerId = whoBears == "System" ? null : (snapshotOwnerId ?? vehicle.OwnerId),
                }, ct);
                await _promoRepo.SaveChangesAsync(ct);

                // Claim redemption is a conditional write inside this transaction.
                // Two concurrent bookings cannot both turn the same claim into Used.
                if (voucherClaim is not null && _voucherClaimRepo is not null)
                {
                    var marked = await _voucherClaimRepo.TryMarkUsedAsync(
                        voucherClaim.Id, customerId, booking.Id, DateTime.UtcNow, ct);
                    if (!marked)
                        throw new ValidationException(["Voucher này vừa được dùng ở một booking khác."]);
                }

                // Sponsor obligation recording: dormant unless the
                // SponsorObligationRecording flag is ON (default OFF).
                // Enabling the flag is NOT a D5 policy approval: SYSTEM/SHARED
                // vouchers remain blocked above, so only OWNER (zero sponsor
                // share) flows can reach this point today. Records Pending only;
                // never pays. Unknown sponsor types keep prior behavior (usage only).
                if (_sponsorObligationService is not null
                    && whoBears is SponsorType.Owner or SponsorType.System or SponsorType.Shared
                    && (await _systemConfigService.GetBoolAsync(SystemConfigKeys.SponsorObligationRecording, false, ct)
                        || (whoBears != SponsorType.Owner
                            && await _systemConfigService.GetBoolAsync(SystemConfigKeys.SponsorSystemSharedEnabled, false, ct))))
                {
                    await _sponsorObligationService.RecordObligationAsync(
                        booking.Id,
                        promoId.Value,
                        whoBears,
                        promoDiscount,
                        systemPaid,
                        $"sponsor_obligation_{booking.Id}",
                        ct);
                }
            }
        }, cancellationToken);

        await _dynamicPricingService.InvalidateAsync(
            booking.VehicleId,
            vehicle.AreaId,
            vehicle.VehicleType,
            booking.StartDate,
            booking.EndDate,
            cancellationToken);

        await _auditLog.LogAsync(customerId, "Customer", "Booking.Create", "Booking", booking.Id,
            null, JsonSerializer.Serialize(new { booking.BookingCode, status = "Pending", vehicleId = booking.VehicleId }), ct: cancellationToken);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Booking mới cần xử lý",
                $"{booking.BookingCode}: Khách hàng vừa gửi yêu cầu đặt xe.",
                "owner",
                $"/owner/bookings/{booking.Id}",
                "BookingCreated",
                cancellationToken);

            return await MapAsync(booking, cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(customerLock, cancellationToken);
            await _redisLockService.ReleaseLockAsync(@lock, cancellationToken);
        }
    }

    public async Task<BookingResponse> GetByIdAsync(long bookingId, long userId, bool isStaffOrAdmin, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        if (!isStaffOrAdmin && booking.CustomerId != userId && booking.OwnerId != userId)
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        return await MapAsync(booking, cancellationToken);
    }

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetMyBookingsAsync(long userId, BookingListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizeListRequest(request);
        return await _repo.GetByCustomerPagedAsync(userId, request, cancellationToken);
    }

    public Task<BookingOperationsSummary> GetOperationsSummaryAsync(CancellationToken ct = default)
        => _repo.GetOperationsSummaryAsync(DateTime.UtcNow, ct);

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetOwnerBookingsAsync(long ownerId, BookingListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizeListRequest(request);
        return await _repo.GetByOwnerPagedAsync(ownerId, request, cancellationToken);
    }

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetAllBookingsAsync(BookingListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizeListRequest(request);
        return await _repo.GetAllPagedAsync(request, cancellationToken);
    }

    private static void NormalizeListRequest(BookingListRequest request)
    {
        request.Page = Math.Max(request.Page, 1);
        request.PageSize = Math.Clamp(request.PageSize, 5, 50);

        if (request.FromDate.HasValue && request.ToDate.HasValue && request.FromDate > request.ToDate)
            throw new ValidationException(["Ngày bắt đầu bộ lọc không được sau ngày kết thúc."]);
        if (request.FromAt.HasValue && request.ToAt.HasValue && request.FromAt > request.ToAt)
            throw new ValidationException(["Thời gian bắt đầu bộ lọc không được sau thời gian kết thúc."]);
        if ((request.FromAt.HasValue || request.ToAt.HasValue) && (request.FromDate.HasValue || request.ToDate.HasValue))
            throw new ValidationException(["Chỉ dùng một bộ lọc ngày hoặc ngày giờ trong cùng yêu cầu."]);
        if (request.DateBasis is { Length: > 0 } && !BookingDateBasis.Values.Contains(request.DateBasis))
            throw new ValidationException(["Mốc thời gian booking không hợp lệ."]);
        if (request.DateBasis is { Length: > 0 } && request.DateBasis != BookingDateBasis.RentalPeriod && (request.FromDate.HasValue || request.ToDate.HasValue))
            throw new ValidationException(["Bộ lọc theo mốc thời gian cần dùng FromAt và ToAt."]);
        if (request.VehicleType is { Length: > 0 } && request.VehicleType is not ("Car" or "Motorbike"))
            throw new ValidationException(["Loại xe không hợp lệ."]);
        if (request.DepositStatus is { Length: > 0 } && request.DepositStatus is not ("Paid" or "Partial" or "Unpaid"))
            throw new ValidationException(["Trạng thái tiền cọc không hợp lệ."]);
        if (request.Stage is { Length: > 0 } && request.Stage is not ("Pending" or "Upcoming" or "OnTrip" or "ReturnQueue" or "Closed"))
            throw new ValidationException(["Giai đoạn booking không hợp lệ."]);
        if (request.Queue is { Length: > 0 } && request.Queue is not ("Pending" or "PickupToday" or "ReturnToday" or "Overdue"))
            throw new ValidationException(["Nhóm vận hành booking không hợp lệ."]);
        if (request.SortBy is { Length: > 0 } && request.SortBy is not ("Newest" or "Priority" or "Pickup" or "Return" or "Amount"))
            throw new ValidationException(["Thứ tự booking không hợp lệ."]);
        if (request.Keyword?.Length > 200)
            throw new ValidationException(["Từ khóa tìm booking không được quá 200 ký tự."]);
    }

        public async Task<BookingResponse> ApproveAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Ban khong co quyen xu ly booking nay." });

        if (booking.Status != "Pending")
            throw new ValidationException(new[] { "Booking khong o trang thai cho duyet." });

        if (booking.StartDate <= DateTime.UtcNow)
            throw new ValidationException(new[] { "Da den gio nhan xe, booking khong the duoc duyet." });

        // Redis lock theo vehicle: chong race "2 owner duyet 2 booking trung lich cung luc".
        // Approve phai de Approved LEN booking kia du 2 buoc (re-check overlap + set status)
        // trong 1 critical section. Y het pattern create/cancel. Email + notify de NGOAI lock.
        var lockHandle = await _redisLockService.AcquireLockAsync(
            $"booking:vehicle:{booking.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
            await _repo.EnsureAvailableAsync(booking, cancellationToken);
            var hasOverlap = await _repo.HasOverlapAsync(
                booking.VehicleId,
                booking.StartDate,
                booking.EndDate,
                booking.Id,
                cancellationToken);
            if (hasOverlap)
                throw new ValidationException(new[] { "Xe da co nguoi dat trong khoang thoi gian nay, khong the duyet." });

            var oldStatus = booking.Status;
            var now = DateTime.UtcNow;
            var pickupGraceMinutes = await _systemConfigService.GetIntAsync(
                SystemConfigKeys.BookingPickupGraceMinutes, 60, cancellationToken);
            var latestPaymentDeadline = booking.StartDate.AddMinutes(Math.Max(0, pickupGraceMinutes));
            booking.Status = "Approved";
            booking.PaymentDueAt = new[] { now.Add(DepositPaymentWindow), latestPaymentDeadline }.Min();
            booking.UpdatedAt = now;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Approved",
                ChangedBy = ownerId,
            }, cancellationToken);

            await _repo.SaveChangesAsync(cancellationToken);

            await _auditLog.LogAsync(ownerId, "Owner", "Booking.Approve", "Booking", booking.Id,
                oldStatus, "Approved", ct: cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(lockHandle, cancellationToken);
        }

        // Tự động tạo hợp đồng nháp khi duyệt để hai bên ký ngay, khỏi tạo tay.
        // Tạo HĐ thất bại không được làm fail cả duyệt booking.
        try
        {
            await _contractService.CreateAsync(booking.Id, ownerId, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Auto-create contract failed for booking #{BookingId} after approval; contract can be created manually", booking.Id);
        }

        try
        {
            var customer = await _userRepo.GetByIdAsync(booking.CustomerId, cancellationToken);
            var vehicle = await _repo.GetVehicleByIdAsync(booking.VehicleId, cancellationToken);
            if (customer is not null && vehicle is not null)
            {
                var vehicleName = await ResolveVehicleNameAsync(vehicle, cancellationToken);
                await _emailSender.SendDepositRequestAsync(
                    customer.Email,
                    customer.FullName,
                    booking.BookingCode,
                    vehicleName,
                    booking.DepositAmount,
                    cancellationToken);
            }
        }
        catch
        {
            // Email failure should not block the approval
        }

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Booking đã được duyệt",
            booking.DepositAmount > 0
                ? $"{booking.BookingCode} đã được chủ xe duyệt. Vui lòng xác nhận tiền cọc."
                : $"{booking.BookingCode} đã được chủ xe duyệt.",
            "customer",
            $"/customer/bookings/{booking.Id}",
            "BookingApproved",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }
public async Task<BookingResponse> RejectAsync(long bookingId, long ownerId, RejectBookingRequest request, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new ValidationException(new[] { "Vui lòng nhập lý do từ chối." });

        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Bạn không có quyền xử lý booking này." });

        if (booking.Status != "Pending")
            throw new ValidationException(new[] { "Booking không ở trạng thái chờ duyệt." });

        var oldStatus = booking.Status;
        var now = DateTime.UtcNow;

        // Rejection returns voucher quota and reverses sponsor accounting, so the
        // booking state and both financial side effects must commit atomically.
        // Without this the finalizer's raw updates would survive a failed
        // SaveChanges, leaving a still-Pending booking with a refunded voucher and
        // a cancelled sponsor obligation.
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            booking.Status = "Rejected";
            booking.CancelReason = request.Reason;
            booking.CancelledAt = now;
            booking.UpdatedAt = now;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Rejected",
                ChangedBy = ownerId,
                Note = request.Reason,
            }, ct);

            await BookingCancellationFinalizer.FinalizeAsync(
                _repo, _sponsorReversalService, booking.Id, "Booking rejected", ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await InvalidatePricingForBookingAsync(booking, cancellationToken);

        await _auditLog.LogAsync(ownerId, "Owner", "Booking.Reject", "Booking", booking.Id,
            oldStatus, "Rejected", ct: cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Booking đã bị từ chối",
            $"{booking.BookingCode} đã bị chủ xe từ chối. Lý do: {request.Reason.Trim()}",
            "customer",
            $"/customer/bookings/{booking.Id}",
            "BookingRejected",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    public async Task<BookingCancellationQuote> GetCancellationQuoteAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(["Bạn không có quyền hủy booking này."]);

        var now = DateTime.UtcNow;
        var paidDeposit = await _walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
        if (booking.BeforeHandover())
        {
            var restriction = await _repo.GetRestrictionAsync(booking, cancellationToken);
            if (restriction.AllowsFullRefund())
                return FullRefundForRestriction(booking, paidDeposit, now);
            if (restriction != BookingRestriction.None && paidDeposit > 0)
                throw new ValidationException([restriction.Message()!]);
        }
        // Xe chuyến trước trả muộn: khách không có lỗi → hủy được kể cả sau giờ nhận xe,
        // hoàn 100% cọc (thống nhất với 2 job auto-cancel).
        if (booking.Status is "Pending" or "Approved" or "DepositPaid"
            && await BookingReturnRules.WasPickupDelayedAsync(_repo, booking, now, cancellationToken))
        {
            return _walletService.BuildAutoCancellationQuote(
                booking, paidDeposit, now, customerFault: false, ownerFault: false, pickupDelayed: true);
        }
        return _walletService.BuildCancellationQuote(booking, paidDeposit, now);
    }

    private BookingCancellationQuote FullRefundForRestriction(Booking booking, decimal paid, DateTime now)
        => _walletService.BuildContractOverdueQuote(booking, paid, now,
            "Hủy do hạn chế giao xe. Hoàn toàn bộ tiền đã giữ, miễn phí hủy.");

    public Task<BookingResponse> ResolveRestrictionAsync(long bookingId, long staffId, ResolveRestrictedBookingRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
            throw new ValidationException(["Cần ghi rõ kết luận xử lý booking."]);
        return CancelBeforeHandoverAsync(bookingId, staffId, new CancelBookingRequest { Reason = request.Reason }, request, ct);
    }

    public Task<BookingResponse> CancelByCustomerAsync(
        long bookingId,
        long customerId,
        CancelBookingRequest request,
        CancellationToken cancellationToken = default)
        => CancelBeforeHandoverAsync(bookingId, customerId, request, null, cancellationToken);

    private async Task<BookingResponse> CancelBeforeHandoverAsync(long bookingId, long actorId,
        CancelBookingRequest request, ResolveRestrictedBookingRequest? resolution, CancellationToken cancellationToken)
    {
        var lockHandle = await _redisLockService.AcquireLockAsync(
            $"booking:cancel:{bookingId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
            var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
                ?? throw new NotFoundException("Booking không tồn tại.");

            var customerId = booking.CustomerId;
            var staff = resolution is not null;
            if (!staff && customerId != actorId)
                throw new ValidationException(["Bạn không có quyền hủy booking này."]);
            if (!booking.BeforeHandover())
                throw new ValidationException(["Booking đã kết thúc hoặc đã giao xe."]);
            var restriction = await _repo.GetRestrictionAsync(booking, cancellationToken);
            if (staff && (restriction == BookingRestriction.None || actorId == customerId || actorId == booking.OwnerId))
                throw new ValidationException(["Chỉ nhân viên độc lập được xử lý đơn đang bị hạn chế."]);
            if (resolution?.CustomerFault == true && restriction != BookingRestriction.Customer)
                throw new ValidationException(["Chỉ áp dụng khấu trừ khi đã xác minh lỗi của khách bị khóa."]);
            if (restriction != BookingRestriction.None && await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
                throw new ValidationException(["Cần giải quyết tranh chấp trước khi hủy đơn."]);
            if (!staff && restriction is (BookingRestriction.ReviewRequired or BookingRestriction.Customer)
                && booking.EscrowStatus == "Held")
                throw new ValidationException([restriction.Message()!]);

            // Gia hạn đang chờ ký chưa từng có hiệu lực: hủy trước để hoàn 100% cọc bổ sung và khôi phục
            // số liệu booking về hợp đồng gốc, tránh quote hủy tính khấu trừ trên phần cọc của gia hạn.
            await _contractService.CancelPendingExtensionForBookingAsync(booking.Id,
                "Hủy booking khi gia hạn chưa ký. Hoàn cọc bổ sung và khôi phục hợp đồng gốc.", cancellationToken);

            var now = DateTime.UtcNow;
            var paidDeposit = await _walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
            // Xe chuyến trước trả muộn: hủy được kể cả sau giờ nhận xe, hoàn 100% cọc.
            var pickupDelayed = restriction == BookingRestriction.None && booking.Status is ("Pending" or "Approved" or "DepositPaid")
                && await BookingReturnRules.WasPickupDelayedAsync(_repo, booking, now, cancellationToken);
            var fullRefund = restriction.AllowsFullRefund() || resolution?.CustomerFault == false;
            var quote = fullRefund ? FullRefundForRestriction(booking, paidDeposit, now)
                : pickupDelayed ? _walletService.BuildAutoCancellationQuote(
                    booking, paidDeposit, now, customerFault: false, ownerFault: false, pickupDelayed: true)
                : _walletService.BuildCancellationQuote(booking, paidDeposit, now);
            if (resolution?.CustomerFault == true) quote.CanCancel = true;
            var cancellationSource = restriction != BookingRestriction.None ? $"{restriction}Restriction"
                : pickupDelayed ? "PreviousBookingLateReturn" : "Customer";
            if (!quote.CanCancel)
                throw new ValidationException([quote.PolicyMessage]);
            if ((request.ExpectedRefundAmount.HasValue && request.ExpectedRefundAmount != quote.RefundAmount)
                || (request.ExpectedForfeitedAmount.HasValue && request.ExpectedForfeitedAmount != quote.ForfeitedAmount))
                throw new ValidationException(["Điều kiện hoàn tiền đã thay đổi. Vui lòng xác nhận lại."]);

            var previousStatus = booking.Status;
            var reason = string.IsNullOrWhiteSpace(request.Reason)
                ? pickupDelayed
                    ? "Xe chuyến trước trả muộn, khách chủ động hủy booking."
                    : "Khách hàng chủ động hủy booking."
                : request.Reason.Trim();

            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                if (await _repo.GetRestrictionAsync(booking, ct) != restriction)
                    throw new ValidationException(["Tình trạng hạn chế đã thay đổi. Vui lòng tải lại đơn."]);
                await _walletService.ApplyCancellationWalletSettlementAsync(booking, quote, now, ct, cancellationSource);

                await _contractService.CancelLiveForBookingAsync(booking.Id, reason, actorId, ct);

                booking.Status = "Cancelled";
                booking.CancelledBy = actorId;
                booking.CancelReason = reason;
                booking.CancelledAt = now;
                booking.UpdatedAt = now;
                booking.CancellationSource = cancellationSource;
                if (fullRefund) booking.CancellationPolicyTier = "RestrictionFullRefund";
                else if (!quote.HasPaidDeposit)
                    booking.CancellationPolicyTier = "UnpaidFree";
                _repo.Update(booking);

                var trustScore = await _repo.GetTrustScoreByUserIdAsync(customerId, ct);
                if (trustScore is not null && !fullRefund)
                    trustScore.CancellationCount += 1;

                await _repo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = previousStatus,
                    ToStatus = "Cancelled",
                    ChangedBy = actorId,
                    Note = $"{reason} {quote.PolicyMessage} Hoàn cọc: {quote.RefundAmount:N0}đ; khấu trừ: {quote.ForfeitedAmount:N0}đ.",
                    CreatedAt = now,
                }, ct);

                await BookingCancellationFinalizer.FinalizeAsync(
                    _repo, _sponsorReversalService, booking.Id, cancellationSource, ct);
                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);
            await _walletService.TrySettlePlatformFeeAsync(booking, now, cancellationToken);
            await InvalidatePricingForBookingAsync(booking, cancellationToken);
            if (pickupDelayed)
            {
                await LateReturnCompensation.TryIssueRebookVoucherAsync(
                    _promoRepo, _systemConfigService, _notificationService, _logger, booking, now, cancellationToken);
            }

            await _auditLog.LogAsync(actorId, staff ? "Staff/Admin" : "Customer", "Booking.Cancel", "Booking", booking.Id,
                previousStatus, JsonSerializer.Serialize(new
                {
                    status = "Cancelled",
                    reason,
                    cancellationSource,
                    refundAmount = quote.RefundAmount,
                    forfeitedAmount = quote.ForfeitedAmount,
                }), ct: cancellationToken);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                staff ? "Nhân viên đã xử lý hủy booking" : "Khách hàng đã hủy booking",
                $"{booking.BookingCode}: Đơn đã hủy. Tiền cọc giữ lại: {quote.ForfeitedAmount:N0}đ.",
                "owner",
                $"/owner/bookings/{booking.Id}",
                "BookingCancelledByCustomer",
                cancellationToken);

            await NotifyUserAsync(
                booking.CustomerId,
                booking,
                "Đã hủy booking",
                quote.HasPaidDeposit
                    ? $"{booking.BookingCode}: Số tiền hoàn vào ví là {quote.RefundAmount:N0}đ."
                    : $"{booking.BookingCode}: Booking đã được hủy miễn phí.",
                "customer",
                $"/customer/bookings/{booking.Id}",
                "BookingCancelled",
                cancellationToken);

            return await MapAsync(booking, cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(lockHandle, cancellationToken);
        }
    }

    public async Task<BookingResponse> CancelByOwnerAsync(long bookingId, long ownerId, CancelBookingRequest request, CancellationToken cancellationToken = default)
    {
        var lockHandle = await _redisLockService.AcquireLockAsync(
            $"booking:cancel:{bookingId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
            var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
                ?? throw new NotFoundException("Booking không tồn tại.");

            if (booking.OwnerId != ownerId)
                throw new ValidationException(["Bạn không có quyền hủy booking này."]);

            if (booking.Status != "Approved" && booking.Status != "DepositPaid")
                throw new ValidationException(["Booking không ở trạng thái có thể hủy bởi chủ xe."]);

            var now = DateTime.UtcNow;
            if (booking.StartDate <= now)
                throw new ValidationException(["Đã đến giờ nhận xe, không thể hủy booking; vui lòng xử lý theo biên bản check-in/check-out hoặc liên hệ bộ phận hỗ trợ."]);

            // Gia hạn đang chờ ký chưa hiệu lực: hủy trước để hoàn 100% cọc bổ sung và khôi phục hợp đồng gốc.
            await _contractService.CancelPendingExtensionForBookingAsync(booking.Id,
                "Chủ xe hủy booking khi gia hạn chưa ký; hoàn cọc bổ sung và khôi phục hợp đồng gốc.", cancellationToken);

            var previousStatus = booking.Status;
            var reason = string.IsNullOrWhiteSpace(request.Reason)
                ? "Chủ xe hủy booking."
                : request.Reason.Trim();
            var paidDeposit = await _walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
            var quote = _walletService.BuildCancellationQuote(booking, paidDeposit, now);

            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                // Chủ xe hủy => hoàn toàn bộ tiền cọc cho khách, không giữ lại khoản nào.
                var fullRefundQuote = new BookingCancellationQuote
                {
                    BookingId = booking.Id,
                    CanCancel = true,
                    HasPaidDeposit = quote.HasPaidDeposit,
                    PaidDepositAmount = quote.PaidDepositAmount,
                    RefundPercent = 100,
                    RefundAmount = quote.PaidDepositAmount,
                    ForfeitedAmount = 0m,
                    HoursBeforePickup = Math.Max((booking.StartDate - now).TotalHours, 0),
                    PolicyMessage = "Chủ xe hủy booking: hoàn 100% tiền cọc cho khách hàng."
                };
                await _walletService.ApplyCancellationWalletSettlementAsync(booking, fullRefundQuote, now, ct, "Owner");

                await _contractService.CancelLiveForBookingAsync(booking.Id, reason, ownerId, ct);

                booking.Status = "Cancelled";
                booking.CancelledBy = ownerId;
                booking.CancelReason = reason;
                booking.CancelledAt = now;
                booking.UpdatedAt = now;
                booking.CancellationSource = "Owner";
                booking.CancellationPolicyTier = "OwnerCancelFullRefund";
                _repo.Update(booking);

                await _repo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = previousStatus,
                    ToStatus = "Cancelled",
                    ChangedBy = ownerId,
                    Note = $"{reason} {fullRefundQuote.PolicyMessage} Hoàn cọc: {fullRefundQuote.RefundAmount:N0}đ.",
                    CreatedAt = now,
                }, ct);

                await _auditLogRepository.AddAsync(new AuditLog
                {
                    ActorId = ownerId,
                    ActorRole = "Owner",
                    Action = "BookingOwnerCancelled",
                    EntityType = nameof(Booking),
                    EntityId = booking.Id,
                    OldValue = JsonSerializer.Serialize(new { Status = previousStatus }),
                    NewValue = JsonSerializer.Serialize(new
                    {
                        booking.Status,
                        booking.CancelReason,
                        booking.CancellationSource,
                        booking.CancellationRefundAmount,
                        booking.CancelledAt
                    }),
                    CreatedAt = now
                }, ct);

                await BookingCancellationFinalizer.FinalizeAsync(
                    _repo, _sponsorReversalService, booking.Id, "Booking cancelled by owner", ct);
                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);
            await _walletService.TrySettlePlatformFeeAsync(booking, now, cancellationToken);
            await InvalidatePricingForBookingAsync(booking, cancellationToken);

            await _auditLog.LogAsync(ownerId, "Owner", "Booking.Cancel", "Booking", booking.Id,
                previousStatus, JsonSerializer.Serialize(new
                {
                    status = "Cancelled",
                    booking.CancelReason,
                    booking.CancellationSource,
                    refundAmount = quote.PaidDepositAmount,
                }), ct: cancellationToken);

            await NotifyUserAsync(
                booking.CustomerId,
                booking,
                "Chủ xe đã hủy booking",
                $"{booking.BookingCode}: Chủ xe đã hủy. Toàn bộ tiền cọc {quote.PaidDepositAmount:N0}đ sẽ được hoàn vào ví của bạn.",
                "customer",
                $"/customer/bookings/{booking.Id}",
                "BookingCancelledByOwner",
                cancellationToken);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Đã hủy booking",
                $"{booking.BookingCode}: Bạn đã hủy booking. Toàn bộ tiền cọc đã hoàn cho khách hàng.",
                "owner",
                $"/owner/bookings/{booking.Id}",
                "BookingOwnerCancelled",
                cancellationToken);

            return await MapAsync(booking, cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(lockHandle, cancellationToken);
        }
    }

    /// <summary>
    /// Gói B: khách chấp nhận chờ khi xe chuyến trước trả muộn. Booking được giữ khỏi
    /// các job auto-cancel và khi chuyến trước trả xe, hệ thống tự kéo dài EndDate
    /// đúng bằng số giờ trễ (xem LateReturnCompensation.ApplyLatePickupHoursAsync).
    /// </summary>
    public async Task<BookingResponse> AcceptLatePickupAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(["Bạn không có quyền thao tác booking này."]);

        if (booking.Status is not ("Approved" or "DepositPaid"))
            throw new ValidationException(["Booking không ở trạng thái chờ nhận xe."]);

        var now = DateTime.UtcNow;
        await _repo.EnsureAvailableAsync(booking, cancellationToken);
        if (now < booking.StartDate.AddHours(-LatePickupAcceptWindowHours))
            throw new ValidationException(["Chưa đến thời gian cho phép đăng ký chờ (24 giờ trước giờ nhận xe)."]);

        // Chuyến trước hoặc đang giữ xe (chưa CheckOut), hoặc đã xác nhận trả muộn tới mức
        // lấn vào giờ nhận của khách. Nếu đã xác nhận trả muộn thì bù giờ áp dụng ngay.
        var delaying = await BookingReturnRules.FindDelayingPreviousAsync(_repo, booking, cancellationToken);
        if (delaying is null)
            throw new ValidationException(["Xe hiện không bị giữ quá hạn bởi chuyến trước; bạn có thể nhận xe bình thường."]);

        if (booking.LatePickupAcceptedAt is not null)
            return await MapAsync(booking, cancellationToken);

        var previousStatus = booking.Status;
        LatePickupCompensationResult? compensation = null;
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            booking.LatePickupAcceptedAt = now;
            booking.UpdatedAt = now;
            _repo.Update(booking);
            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = previousStatus,
                ToStatus = booking.Status,
                ChangedBy = customerId,
                Note = "Khách chấp nhận chờ nếu xe chuyến trước trả muộn; hệ thống sẽ tự bù giờ thuê khi xe được bàn giao.",
                CreatedAt = now,
            }, ct);
            await _repo.SaveChangesAsync(ct);

            if (delaying.Value.ActualReturnAt.HasValue)
            {
                // Chuyến trước đã trả xe (muộn) trước khi khách đăng ký chờ → bù giờ ngay,
                // không cần chờ biên bản CheckOut (đã tồn tại).
                compensation = await LateReturnCompensation.ApplyLatePickupHoursAsync(
                    _repo, _systemConfigService, delaying.Value.Previous, delaying.Value.ActualReturnAt.Value, ct);
                await _repo.SaveChangesAsync(ct);
            }
        }, cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            "Khách chấp nhận chờ xe",
            $"{booking.BookingCode}: Khách chấp nhận chờ nếu chuyến trước trả muộn. Hệ thống sẽ tự kéo dài giờ thuê của khách bằng số giờ trễ.",
            "owner",
            $"/owner/bookings/{booking.Id}",
            "LatePickupAccepted",
            cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Đã đăng ký chờ xe",
            $"{booking.BookingCode}: Bạn sẽ được tự động bù giờ thuê bằng đúng số giờ trễ nếu chuyến trước trả muộn. Nếu tới giờ nhận xe mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.",
            "customer",
            $"/customer/bookings/{booking.Id}",
            "LatePickupAccepted",
            cancellationToken);

        if (compensation is not null)
            await NotifyLatePickupCompensationAsync(compensation, cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    private async Task NotifyLatePickupCompensationAsync(LatePickupCompensationResult compensation, CancellationToken cancellationToken)
    {
        var newEndText = compensation.Next.EndDate.AddHours(7).ToString("HH:mm dd/MM/yyyy");
        await NotifyUserAsync(
            compensation.Next.CustomerId,
            compensation.Next,
            "Đã tự động bù giờ thuê",
            $"{compensation.Next.BookingCode}: Chuyến trước trả muộn nên hệ thống đã kéo dài giờ thuê của bạn thêm {compensation.Hours:0.#} giờ (giá trị {compensation.Amount:N0}đ lấy từ phí trả muộn của chuyến trước). Giờ trả mới: {newEndText}.",
            "customer",
            $"/customer/bookings/{compensation.Next.Id}",
            "LatePickupCompensated",
            cancellationToken);
        if (compensation.Next.OwnerId != compensation.Next.CustomerId)
        {
            await NotifyUserAsync(
                compensation.Next.OwnerId,
                compensation.Next,
                "Đã tự động bù giờ thuê cho khách",
                $"{compensation.Next.BookingCode}: Khách chấp nhận chờ do chuyến trước trả muộn; hệ thống đã kéo dài giờ thuê thêm {compensation.Hours:0.#} giờ (bù từ phí trả muộn {compensation.LateFee:N0}đ của chuyến trước).",
                "owner",
                $"/owner/bookings/{compensation.Next.Id}",
                "LatePickupCompensated",
                cancellationToken);
        }
    }

    public async Task<BookingResponse> CustomerReportReturnAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền xác nhận hoàn tất booking này." });

        if (booking.Status != "InProgress")
            throw new ValidationException(new[] { "Chỉ có thể báo đã trả xe khi booking đang trong chuyến đi." });

        if (DateTime.UtcNow < await CheckoutReportService.CheckoutStartAsync(_repo, booking, cancellationToken))
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể báo đã trả xe." });

        if (await _repo.HasInspectionReportAsync(booking.Id, "CheckOut", cancellationToken))
            throw new ValidationException(new[] { "Chủ xe đã lập biên bản check-out, hãy xác nhận ngay trên biên bản." });

        var now = DateTime.UtcNow;
        var oldStatus = booking.Status;
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            booking.Status = "Returning";
            booking.CustomerReportedReturnAt = now;
            booking.UpdatedAt = now;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Returning",
                ChangedBy = customerId,
                Note = "Khách hàng báo đã trả xe, đang chờ chủ xe lập biên bản và xác nhận đã nhận xe.",
            }, ct);

            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await _auditLog.LogAsync(customerId, "Customer", "Booking.ReturnReported", "Booking", booking.Id,
            oldStatus, "Returning",
            JsonSerializer.Serialize(new { returnedAt = now }), ct: cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            "Khách hàng báo đã trả xe",
            $"{booking.BookingCode}: Khách hàng báo đã trả xe. Vui lòng lập biên bản check-out và xác nhận đã nhận xe.",
            "owner",
            $"/owner/bookings/{booking.Id}",
            "BookingCheckedOut",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    public async Task<BookingResponse> OwnerCompleteAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
        => await RequestSettlementAsync(bookingId, ownerId, cancellationToken);

    public async Task<BookingResponse> RequestSettlementAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Ban khong co quyen hoan thanh booking nay." });

        if (booking.Status != "Completed")
            throw new ValidationException(new[] { "Đây là bước GIẢI NGÂN escrow (không phải xác nhận trả xe). Chỉ thực hiện khi cả hai bên đã xác nhận (khách đã trả, chủ đã nhận xe, Status=Completed)." });

        if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
            throw new ValidationException(new[] { "Booking đang có tranh chấp. Khoản tiền cọc được giữ đến khi tranh chấp kết thúc." });

        // Escrow chỉ chứa tiền cọc và được giải ngân theo đúng số đã thu; phần tiền thuê
        // còn lại thu trực tiếp giữa khách và chủ xe nên không chặn quyết toán.
        // Booking Completed đã bao hàm việc trả/nhận xe được xác nhận (hoặc hệ thống tự
        // xác nhận sau thời gian chờ không tranh chấp); biên bản check-out chỉ dùng làm
        // mốc cửa sổ tranh chấp khi có, không phải điều kiện bắt buộc để giải ngân.
        var (completionAnchor, checkOut) = await GetCompletionAnchorAsync(booking, cancellationToken);

        if (DateTime.UtcNow < booking.StartDate)
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể hoàn tất và giải ngân tiền cọc." });

        if (DateTime.UtcNow < completionAnchor.AddHours(48))
        {
            throw new ValidationException(new[] { "Khoản tiền đang được giữ trong 48 giờ sau khi hoàn tất để khách có thể mở tranh chấp." });
        }

        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            if (booking.Status != "Completed")
            {
                var oldStatus = booking.Status;
                booking.Status = "Completed";
                booking.UpdatedAt = DateTime.UtcNow;
                _repo.Update(booking);

                await _repo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = oldStatus,
                    ToStatus = "Completed",
                    ChangedBy = ownerId,
                    Note = "Chu xe xac nhan hoan thanh chuyen di",
                }, ct);
            }

            await _walletService.ReleaseCompletedEscrowAsync(booking, DateTime.UtcNow, ct);
            await _contractService.CompleteLiveForBookingAsync(bookingId, ownerId, ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        // Phí nền tảng ghi SAU commit (riêng transaction với tiền khách/chủ xe).
        await _walletService.TrySettlePlatformFeeAsync(booking, DateTime.UtcNow, cancellationToken);

        // Thu hồi phạt trễ còn nợ (khách có thể đã nạp thêm trong 48h chờ). Không chặn giải ngân:
        // thiếu vẫn giữ Unpaid để thu ngoài, đã thu thì surcharge chuyển Charged.
        try
        {
            await _walletService.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow, cancellationToken);
        }
        catch (Exception ex)
        {
            await _auditLog.LogAsync(ownerId, "Owner", "Booking.SurchargeRetryFailed", "Booking", booking.Id,
                booking.Status, JsonSerializer.Serialize(new { error = ex.Message }), ct: cancellationToken);
        }

        await _auditLog.LogAsync(ownerId, "Owner", "Booking.RequestSettlement", "Booking", booking.Id,
            booking.Status, JsonSerializer.Serialize(new
            {
                escrowReleased = true,
                settledWithoutCheckoutReport = checkOut is null,
                now = DateTime.UtcNow,
            }), ct: cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Chuyến đi đã hoàn thành",
            $"{booking.BookingCode}: Chủ xe đã xác nhận hoàn thành chuyến đi.",
            "customer",
            $"/booking/{booking.Id}",
            "BookingCompleted",
            cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            "Hoàn thành booking thành công",
            $"{booking.BookingCode}: Bạn đã xác nhận hoàn thành chuyến đi. Tiền trong escrow đã được quyết toán.",
            "owner",
            $"/booking/{booking.Id}",
            "BookingCompleted",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    public async Task<int> AutoReleaseCompletedEscrowAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var candidates = await _repo.GetCompletedWithHeldEscrowAsync(batchSize, cancellationToken);
        var releasedCount = 0;

        foreach (var candidate in candidates)
        {
            var booking = await _repo.GetByIdAsync(candidate.Id, cancellationToken);
            if (booking is null || booking.Status != "Completed" || booking.EscrowStatus != "Held" || now < booking.StartDate)
                continue;

            if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
                continue;

            // Booking Completed đã bao hàm việc trả/nhận xe được xác nhận; thiếu biên bản
            // check-out không chặn giải ngân — cửa sổ tranh chấp 48h vẫn được tôn trọng.
            var (completionAnchor, checkOut) = await GetCompletionAnchorAsync(booking, cancellationToken);
            if (now < completionAnchor.AddHours(48))
            {
                continue;
            }

            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                await _walletService.ReleaseCompletedEscrowAsync(booking, now, ct);
                await _contractService.CompleteLiveForBookingAsync(booking.Id, null, ct);
                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);

            await _walletService.TrySettlePlatformFeeAsync(booking, now, cancellationToken);

            try { await _walletService.TryCollectUnpaidSurchargesAsync(booking, now, cancellationToken); }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Auto-collect unpaid surcharges failed for booking {BookingId}", booking.Id);
            }

            if (checkOut is null)
            {
                await _auditLog.LogAsync(null, "System", "Booking.AutoReleaseWithoutCheckout", "Booking", booking.Id,
                    booking.Status, JsonSerializer.Serialize(new { escrowReleased = true, completionAnchor }), ct: cancellationToken);
            }

            releasedCount++;
            _logger.LogInformation("Auto-released escrow for booking {BookingId} ({BookingCode}).", booking.Id, booking.BookingCode);
        }

        if (releasedCount > 0)
            _logger.LogInformation("Auto-released escrow for {Count} completed booking(s).", releasedCount);
        return releasedCount;
    }

    /// <summary>
    /// Mốc tính cửa sổ tranh chấp 48h trước khi giải ngân cọc: ưu tiên thời điểm hoàn tất
    /// chính thức, sau đó là biên bản check-out, rồi lịch sử trạng thái, cuối cùng là lần cập nhật gần nhất.
    /// </summary>
    private async Task<(DateTime Anchor, InspectionReport? CheckOut)> GetCompletionAnchorAsync(Booking booking, CancellationToken cancellationToken)
    {
        var checkOut = await _disputeRepository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken);
        DateTime anchor = booking.CompletedAt
            ?? checkOut?.CreatedAt
            ?? (await _repo.GetStatusHistoryAsync(booking.Id, cancellationToken))
                .Where(h => h.ToStatus == "Completed")
                .Select(h => (DateTime?)h.CreatedAt)
                .FirstOrDefault()
            ?? booking.UpdatedAt;
        return (anchor, checkOut);
    }

    public async Task<int> AutoConfirmOwnerReceiptAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var autoConfirmHours = await _systemConfigService.GetIntAsync(SystemConfigKeys.CheckoutAutoConfirmHours, 72, cancellationToken);
        var threshold = DateTime.UtcNow.AddHours(-autoConfirmHours);
        var candidates = await _repo.GetReturnedAwaitingReceiptAsync(threshold, batchSize, cancellationToken);
        var confirmedCount = 0;

        foreach (var candidate in candidates)
        {
            var booking = await _repo.GetByIdAsync(candidate.Id, cancellationToken);
            if (booking is null || booking.Status != "Returned")
                continue;

            if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
                continue;

            var receiptReport = await _repo.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken);
            if (receiptReport is null || receiptReport.RequiresRevision
                || (await _repo.GetSurchargesAsync(booking.Id, cancellationToken)).Any(CheckoutReportService.BlocksOwnerReceipt))
                continue;

            // Hệ thống chỉ thu cọc; phần tiền thuê còn lại khách trả trực tiếp cho chủ xe.
            var outstanding = await _walletService.GetOutstandingBalanceAsync(booking, cancellationToken);

            var now = DateTime.UtcNow;
            var oldStatus = booking.Status;
            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                booking.Status = "Completed";
                booking.CompletedAt = now;
                booking.UpdatedAt = now;
                _repo.Update(booking);

                await _repo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = oldStatus,
                    ToStatus = "Completed",
                    ChangedBy = null,
                    Note = outstanding > 0m
                        ? $"Hệ thống tự động xác nhận đã nhận xe sau khi hết thời hạn chờ xác nhận và không có tranh chấp. Còn {outstanding:N0}đ tiền thuê khách thanh toán trực tiếp cho chủ xe."
                        : "Hệ thống tự động xác nhận đã nhận xe sau khi hết thời hạn chờ xác nhận và không có tranh chấp.",
                }, ct);

                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);

            await _auditLog.LogAsync(null, "System", "Booking.AutoReceipt", "Booking", booking.Id,
                oldStatus, "Completed",
                JsonSerializer.Serialize(new { autoConfirmedAt = now, autoConfirmHours, rentPaidDirectly = outstanding }), ct: cancellationToken);

            await NotifyUserAsync(
                booking.CustomerId,
                booking,
                "Chuyến đi đã hoàn tất",
                $"{booking.BookingCode}: Hệ thống đã tự động xác nhận bạn đã trả xe. Chuyến đi đã hoàn tất.",
                "customer",
                $"/customer/bookings/{booking.Id}",
                "BookingCompleted",
                cancellationToken);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Chuyến đi đã hoàn tất",
                $"{booking.BookingCode}: Hệ thống đã tự động xác nhận khách đã trả xe. Chuyến đi đã hoàn tất.",
                "owner",
                $"/owner/bookings/{booking.Id}",
                "BookingCompleted",
                cancellationToken);

            confirmedCount++;
            _logger.LogInformation("Auto-confirmed owner receipt for booking {BookingId} ({BookingCode}).", booking.Id, booking.BookingCode);
        }

        if (confirmedCount > 0)
            _logger.LogInformation("Auto-confirmed owner receipt for {Count} booking(s).", confirmedCount);
        return confirmedCount;
    }

    public async Task<int> AutoConfirmCustomerCheckoutAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var autoConfirmHours = await _systemConfigService.GetIntAsync(
            SystemConfigKeys.CheckoutCustomerAutoConfirmHours, 72, cancellationToken);
        var threshold = DateTime.UtcNow.AddHours(-autoConfirmHours);
        var candidates = await _repo.GetReturningAwaitingCustomerConfirmAsync(threshold, batchSize, cancellationToken);
        var confirmedCount = 0;

        foreach (var candidate in candidates)
        {
            var booking = await _repo.GetByIdAsync(candidate.Id, cancellationToken);
            if (booking is null || booking.Status != "Returning")
                continue;

            // Không tự quyết thay khách khi có tranh chấp hoặc yêu cầu hỗ trợ đang mở.
            if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
                continue;
            if (await _repo.HasOpenSupportAsync(booking.Id, cancellationToken))
                continue;

            var report = await _repo.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken);
            if (report is null || report.RequiresRevision)
                continue;
            // Biên bản vừa được chủ xe sửa lại: khách cần thời gian kiểm tra bản mới.
            if (booking.UpdatedAt >= threshold)
                continue;
            if (DateTime.UtcNow < await CheckoutReportService.CheckoutStartAsync(_repo, booking, cancellationToken))
                continue;

            var now = DateTime.UtcNow;
            var oldStatus = booking.Status;
            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                booking.Status = "Returned";
                booking.ReturnedAt = now;
                booking.UpdatedAt = now;
                _repo.Update(booking);

                await _repo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = oldStatus,
                    ToStatus = "Returned",
                    ChangedBy = null,
                    CreatedAt = now,
                    Note = $"Hệ thống tự xác nhận biên bản trả xe sau {autoConfirmHours} giờ khách không phản hồi và không có tranh chấp/yêu cầu hỗ trợ. Phụ thu chuyển sang chờ thu, xử lý ở bước quyết toán escrow.",
                }, ct);

                // Không tự thu tiền từ ví khách ở đây; phụ thu chuyển Unpaid và được
                // xử lý tiếp ở bước giải ngân escrow như luồng xác nhận thông thường.
                var pendingFees = (await _repo.GetSurchargesAsync(booking.Id, ct))
                    .Where(f => CheckoutReportService.IsCheckoutFee(f.FeeType) && f.Status == "PendingConfirmation").ToList();
                foreach (var fee in pendingFees)
                {
                    fee.Status = "Unpaid";
                    fee.UpdatedAt = now;
                }

                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);

            await _auditLog.LogAsync(null, "System", "Booking.AutoCheckoutConfirm", "Booking", booking.Id,
                oldStatus, "Returned",
                JsonSerializer.Serialize(new { autoConfirmedAt = now, autoConfirmHours }), ct: cancellationToken);

            await NotifyUserAsync(
                booking.CustomerId,
                booking,
                "Hệ thống đã xác nhận trả xe",
                $"{booking.BookingCode}: Hệ thống đã tự xác nhận biên bản trả xe sau {autoConfirmHours} giờ không có phản hồi từ bạn. Chủ xe sẽ kiểm tra và xác nhận nhận lại xe.",
                "customer",
                $"/customer/bookings/{booking.Id}",
                "BookingAutoCheckedOut",
                cancellationToken);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Hệ thống đã xác nhận khách trả xe",
                $"{booking.BookingCode}: Hệ thống đã tự xác nhận biên bản trả xe thay khách sau {autoConfirmHours} giờ. Vui lòng kiểm tra xe và xác nhận đã nhận lại.",
                "owner",
                $"/owner/bookings/{booking.Id}",
                "BookingAutoCheckedOut",
                cancellationToken);

            confirmedCount++;
            _logger.LogInformation("Auto-confirmed customer checkout for booking {BookingId} ({BookingCode}).", booking.Id, booking.BookingCode);
        }

        if (confirmedCount > 0)
            _logger.LogInformation("Auto-confirmed customer checkout for {Count} booking(s).", confirmedCount);
        return confirmedCount;
    }

    private const int EarlyCheckInHours = 2;

    private async Task<string?> GetCheckInUnavailableReasonAsync(Booking booking, CancellationToken ct)
    {
        if (booking.Status != "DepositPaid") return "Chỉ có thể check-in khi đơn thuê đã đặt cọc.";
        var now = DateTime.UtcNow;
        if (now >= booking.StartDate) return null;
        if (now < booking.StartDate.AddHours(-EarlyCheckInHours))
            return "Chưa đến giờ nhận xe. Chỉ có thể check-in sớm tối đa 2 giờ nếu xe trống.";
        try
        {
            // Dùng chung luật xe trống với luồng checkout của team để hiển thị khớp với enforce.
            await BookingReturnRules.EnsureVehicleReturnedAsync(_repo, booking, ct);
        }
        catch (ValidationException ex)
        {
            return ex.Errors.FirstOrDefault() ?? "Xe chưa trống. Vui lòng chờ đến giờ nhận xe hoặc liên hệ chủ xe.";
        }
        return null;
    }

    private async Task EnsureCheckInAvailableAsync(Booking booking, CancellationToken ct)
    {
        await _repo.EnsureAvailableAsync(booking, ct);
        var reason = await GetCheckInUnavailableReasonAsync(booking, ct);
        if (reason is not null) throw new ValidationException([reason]);
    }

    public async Task<InspectionReportResponse> CreateCheckInReportAsync(
        long bookingId,
        long ownerId,
        CreateInspectionReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Ban khong co quyen tao bien ban cho booking nay." });

        if (booking.Status != "DepositPaid")
            throw new ValidationException(new[] { "Chỉ có thể tạo biên bản check-in cho booking đã đặt cọc." });

        await EnsureCheckInAvailableAsync(booking, cancellationToken);

        await BookingReturnRules.EnsureVehicleReturnedAsync(_repo, booking, cancellationToken);

        var existing = await _repo.GetInspectionReportAsync(bookingId, "CheckIn", cancellationToken);
        if (existing is not null && (!existing.RequiresRevision || existing.Version != request.ExpectedVersion))
            throw new ValidationException(["Biên bản đã thay đổi hoặc chưa được yêu cầu lập lại. Hãy tải lại trước khi gửi."]);

        if (request.Images.Count == 0)
            throw new ValidationException(new[] { "Cần tải lên ít nhất 1 ảnh check-in." });

        if (request.Images.Count > InspectionPhotoRules.MaxPhotos)
            throw new ValidationException(new[] { "Chỉ được tải tối đa 20 ảnh check-in." });

        if (request.OdometerKm < 0 || (!request.OdometerKm.HasValue &&
            (await _repo.GetSurchargeTermsAsync(bookingId, cancellationToken)).Any(t => t.FeeType == "ExcessMileage")))
            throw new ValidationException(["Cần số km nhận xe hợp lệ để đối chiếu hạn mức khi trả xe."]);

        CheckoutReportService.ValidateDetails(request.OdometerKm, request.DamageNoted, request.DamageDescription, null);

        var categoryError = InspectionPhotoRules.ValidateCategories(request.Images);
        if (categoryError is not null) throw new ValidationException([categoryError]);
        var captureError = InspectionPhotoRules.ValidateCaptureTimes(request.Images, DateTime.UtcNow);
        if (captureError is not null) throw new ValidationException([captureError]);

        var uploadedUrls = new List<(string Url, string? Category)>();
        foreach (var image in request.Images)
        {
            var upload = await _cloudinaryService.UploadAsync(
                image.Content,
                image.FileName,
                $"movevn/bookings/{bookingId}/check-in",
                cancellationToken);
            uploadedUrls.Add((upload.Url, image.PhotoCategory));
        }

        var report = existing ?? new InspectionReport
        {
            BookingId = bookingId,
            Type = "CheckIn",
            StaffId = ownerId,
            OdometerKm = request.OdometerKm,
            FuelLevel = request.FuelLevel,
            DamageNoted = request.DamageNoted,
            DamageDescription = request.DamageDescription,
            CreatedAt = DateTime.UtcNow,
        };

        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            // Serialize resubmission against confirmation and rejection.
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);
            if (existing is null) await _repo.AddInspectionReportAsync(report, ct);
            else
            {
                await _repo.AddInspectionRevisionAsync(new InspectionReportRevision
                {
                    InspectionReportId = report.Id, Version = report.Version, ChangedBy = ownerId,
                    Reason = "Lập lại biên bản theo yêu cầu khách: " + report.RevisionReason,
                    SnapshotJson = JsonSerializer.Serialize(new { Report = report, Images = (await _repo.GetCheckInOutImagesAsync(bookingId, ct)).Where(i => i.InspectionId == report.Id && i.CreatedAt >= report.CreatedAt) })
                }, ct);
                report.Version++;
                report.OdometerKm = request.OdometerKm;
                report.FuelLevel = request.FuelLevel;
                report.DamageNoted = request.DamageNoted;
                report.DamageDescription = request.DamageDescription;
                report.RequiresRevision = false;
                report.RevisionReason = null;
                report.ReportPdfUrl = null;
                report.CreatedAt = DateTime.UtcNow;
            }
            await _repo.SaveChangesAsync(ct);

            foreach (var url in uploadedUrls)
            {
                await _repo.AddCheckInOutImageAsync(new CheckInOutImage
                {
                    BookingId = bookingId,
                    InspectionId = report.Id,
                    ImageUrl = url.Url,
                    PhotoCategory = url.Category,
                    ImageType = "Before",
                    UploadedBy = ownerId,
                    CreatedAt = DateTime.UtcNow,
                }, ct);
            }

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = booking.Status,
                ToStatus = booking.Status,
                ChangedBy = ownerId,
                Note = existing is null
                    ? "Chủ xe lập biên bản nhận xe, chờ khách xác nhận."
                    : "Chủ xe gửi lại biên bản nhận xe theo yêu cầu điều chỉnh của khách.",
            }, ct);

            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Chủ xe đã lập biên bản nhận xe",
            $"{booking.BookingCode}: Mở để kiểm tra biên bản và xác nhận nhận xe.",
            "customer",
            $"/customer/bookings/{booking.Id}",
            "CheckInReportCreated",
            cancellationToken,
            $"v{report.Version}");

        var images = await _repo.GetCheckInOutImagesAsync(bookingId, cancellationToken);
        var response = MapInspectionReport(report, images, isCustomerConfirmed: false);
        await IncludeCheckInHistoryAsync(response, cancellationToken);
        return response;
    }

    public async Task<InspectionReportResponse> CreateCheckOutReportAsync(
        long bookingId, long ownerId, CreateInspectionReportRequest request,
        CancellationToken cancellationToken = default, bool staffAssisted = false)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        staffAssisted = staffAssisted && ownerId != booking.OwnerId;
        if (staffAssisted && (ownerId == booking.CustomerId ||
            await _repo.GetRestrictionAsync(booking, cancellationToken) != BookingRestriction.Owner))
            throw new ValidationException(["Chỉ hỗ trợ lập biên bản thay chủ xe đang bị khóa."]);
        if (!staffAssisted && booking.OwnerId != ownerId)
            throw new ValidationException(["Bạn không có quyền tạo biên bản này."]);
        // Return the committed report on a retry; never upload or charge twice.
        var existing = await _repo.GetInspectionReportAsync(bookingId, "CheckOut", cancellationToken);
        if (existing is not null)
            return (await GetInspectionReportsAsync(bookingId, ownerId, staffAssisted, cancellationToken))
                .First(r => r.Type == "CheckOut");
        if (booking.Status is not ("InProgress" or "Returning"))
            throw new ValidationException(["Chỉ lập biên bản khi xe đang thuê hoặc đang trả."]);
        var now = DateTime.UtcNow;
        if (now < await CheckoutReportService.CheckoutStartAsync(_repo, booking, cancellationToken))
            throw new ValidationException(["Chưa đến ngày nhận xe, chưa thể lập biên bản check-out."]);
        var checkIn = await _repo.GetInspectionReportAsync(bookingId, "CheckIn", cancellationToken);
        CheckoutReportService.ValidateDetails(request.OdometerKm, request.DamageNoted, request.DamageDescription, checkIn);
        var mileageTerm = (await _repo.GetSurchargeTermsAsync(bookingId, cancellationToken)).FirstOrDefault(t => t.FeeType == "ExcessMileage");
        ExcessMileageSurchargeCalculator.Calculate(booking, checkIn?.OdometerKm, request.OdometerKm, mileageTerm);
        if (request.ActualReturnAt is null)
            throw new ValidationException(["Cần nhập thời điểm thực tế nhận lại xe."]);
        var actualReturnAt = await CheckoutReportService.NormalizeReturnAtAsync(_repo, booking, request.ActualReturnAt.Value, now, cancellationToken);
        if (request.Images.Count is < 1 or > InspectionPhotoRules.MaxPhotos)
            throw new ValidationException(["Cần từ 1 đến 20 ảnh trả xe."]);

        var categoryError = InspectionPhotoRules.ValidateCategories(request.Images);
        if (categoryError is not null) throw new ValidationException([categoryError]);
        var checkOutCaptureError = InspectionPhotoRules.ValidateCaptureTimes(request.Images, DateTime.UtcNow);
        if (checkOutCaptureError is not null) throw new ValidationException([checkOutCaptureError]);

        var checkoutService = new CheckoutReportService(_repo, _walletService);
        var additional = await checkoutService.PrepareAdditionalAsync(booking, request.AdditionalSurcharges, ownerId, cancellationToken);
        var uploadedUrls = new List<(string Url, string? Category)>();
        foreach (var image in request.Images)
        {
            var upload = await _cloudinaryService.UploadAsync(image.Content, image.FileName,
                $"movevn/bookings/{bookingId}/check-out", cancellationToken);
            uploadedUrls.Add((upload.Url, image.PhotoCategory));
        }

        var report = new InspectionReport
        {
            BookingId = bookingId, Type = "CheckOut", StaffId = ownerId,
            OdometerKm = request.OdometerKm, FuelLevel = request.FuelLevel,
            DamageNoted = request.DamageNoted, DamageDescription = request.DamageDescription,
            ActualReturnAt = actualReturnAt, CreatedAt = now
        };
        LatePickupCompensationResult? compensation = null;
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            // Touch the booking even when already Returning: concurrent checkout/dispute
            // writes must contend on Booking.Revision and roll back as one operation.
            var oldStatus = booking.Status;
            booking.Status = "Returning";
            booking.UpdatedAt = now;
            _repo.Update(booking);
            await _repo.AddInspectionReportAsync(report, ct);
            await _repo.SaveChangesAsync(ct);
            foreach (var url in uploadedUrls)
                await _repo.AddCheckInOutImageAsync(new CheckInOutImage
                {
                    BookingId = bookingId, InspectionId = report.Id, ImageUrl = url.Url,
                    PhotoCategory = url.Category,
                    ImageType = "After", UploadedBy = ownerId, CreatedAt = now
                }, ct);
            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = bookingId, FromStatus = oldStatus, ToStatus = "Returning",
                ChangedBy = ownerId, CreatedAt = now,
                Note = staffAssisted ? "Nhân viên lập biên bản trả xe thay chủ xe đang bị khóa." : "Chủ xe lập biên bản trả xe; chờ khách xác nhận giờ bàn giao và phụ phí."
            }, ct);
            await new CheckoutReportService(_repo, _walletService).RecalculateMileageAsync(booking, report, ownerId, ct);
            var initialFee = await CreatePendingLateReturnSurchargeAsync(booking, actualReturnAt, ownerId, ct);
            await checkoutService.ReplaceAdditionalAsync(booking, additional, ct);
            // Gói B: bù giờ tự động cho booking kế tiếp đã chấp nhận chờ (cùng transaction).
            compensation = await LateReturnCompensation.ApplyLatePickupHoursAsync(_repo, _systemConfigService, booking, actualReturnAt, ct);
            await _repo.SaveChangesAsync(ct);
            var mileageFee = (await _repo.GetSurchargesAsync(bookingId, ct)).Where(f => f.FeeType == "ExcessMileage" && f.Status != "Cancelled").Sum(f => f.Amount);
            await _repo.AddInspectionRevisionAsync(CheckoutReportService.Snapshot(report, initialFee, ownerId, "Lập biên bản trả xe", mileageFee, await _repo.GetSurchargesAsync(bookingId, ct)), ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await NotifyUserAsync(booking.CustomerId, booking, staffAssisted ? "Nhân viên đã lập biên bản trả xe" : "Chủ xe đã lập biên bản trả xe",
            $"{booking.BookingCode}: Kiểm tra giờ bàn giao và phụ phí trước khi xác nhận. Có thể mở tranh chấp nếu không đồng ý.",
            "customer", $"/customer/bookings/{booking.Id}", "CheckOutReportCreated", cancellationToken);

        if (compensation is not null)
            await NotifyLatePickupCompensationAsync(compensation, cancellationToken);
        return (await GetInspectionReportsAsync(bookingId, ownerId, staffAssisted, cancellationToken))
            .First(r => r.Type == "CheckOut");
    }

    public async Task<InspectionReportResponse> AmendCheckoutAsync(long bookingId, long ownerId, AmendCheckoutRequest request, CancellationToken ct = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, ct) ?? throw new NotFoundException("Booking không tồn tại.");
        if (await _disputeRepository.HasOpenDisputeForBookingAsync(bookingId, ct))
            throw new ValidationException(["Đang có tranh chấp; việc điều chỉnh biên bản phải theo quyết định xử lý."]);
        await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
        {
            await new CheckoutReportService(_repo, _walletService).AmendAsync(booking, ownerId, request, innerCt);
            await _repo.SaveChangesAsync(innerCt);
        }, ct);
        var amended = (await GetInspectionReportsAsync(bookingId, ownerId, false, ct)).Single(r => r.Type == "CheckOut");
        await NotifyUserAsync(booking.CustomerId, booking, "Biên bản trả xe đã được sửa", "Vui lòng kiểm tra giờ bàn giao và phụ phí của phiên bản mới trước khi xác nhận.", "customer", $"/customer/bookings/{bookingId}", "CheckoutAmended", ct, $"v{amended.Version}");
        return amended;
    }

    private async Task<decimal> CreatePendingLateReturnSurchargeAsync(
        Booking booking, DateTime actualReturnAt, long ownerId, CancellationToken ct)
    {
        var term = (await _repo.GetSurchargeTermsAsync(booking.Id, ct))
            .FirstOrDefault(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase));
        if (term is null) return 0m;
        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt, term);
        if (result is null) return 0m;
        await _repo.AddSurchargeAsync(new BookingSurcharge
        {
            BookingId = booking.Id, BookingSurchargeTermId = term.Id, FeeType = "LateReturn",
            Name = term.Name, Description = "Phụ phí theo giờ bàn giao thực tế, chờ khách xác nhận.",
            CalculationMethod = result.CalculationMethod, UnitPrice = result.UnitPrice,
            Quantity = result.Quantity, Amount = Math.Round(result.Amount, 0), MaxAmount = term.MaxAmount,
            Status = "PendingConfirmation", CreatedBy = ownerId,
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
            EvidenceNote = $"Giờ bàn giao do chủ xe khai: {actualReturnAt:O}. Chưa thu tiền."
        }, ct);
        return Math.Round(result.Amount, 0);
    }

    private static string BuildLicenseMismatchMessage(string heldCode, string requiredCode, int? engineCc, DateOnly? issueDate)
    {
        // Trường hợp phổ biến nhất: A1 nhưng xe yêu cầu A (trên 125cm³).
        if (string.Equals(requiredCode.Trim(), "A", StringComparison.OrdinalIgnoreCase)
            && heldCode.Trim().Equals("A1", StringComparison.OrdinalIgnoreCase))
        {
            if (engineCc.HasValue && engineCc.Value < A1GrandfatherRule.MaxEngineCcExclusive)
            {
                if (!issueDate.HasValue)
                {
                    return $"Xe này ({engineCc.Value}cm³) yêu cầu hạng A. Bằng A1 cấp trước 01/01/2025 vẫn được thuê (đến dưới 175cm³), nhưng hồ sơ của bạn chưa có ngày cấp bằng. Vui lòng xác minh lại GPLX (chụp rõ mặt trước) hoặc liên hệ nhân viên để cập nhật ngày cấp.";
                }

                return $"Bằng A1 cấp từ 01/01/2025 chỉ được lái xe đến 125cm³. Xe này ({engineCc.Value}cm³) yêu cầu hạng A, vui lòng chọn xe 125cm³ trở xuống hoặc dùng bằng hạng A.";
            }

            return $"Hạng bằng lái ({heldCode}) của bạn không phù hợp: xe này yêu cầu hạng {requiredCode}.";
        }

        return $"Hạng bằng lái ({heldCode}) của bạn không phù hợp: xe này yêu cầu hạng {requiredCode}.";
    }

    private async Task<(decimal? DistanceKm, decimal Fee)> ResolveDeliveryAsync(
        Vehicle vehicle,
        CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        var quote = await DeliveryPricing.ResolveAsync(vehicle, request.PickupLatitude, request.PickupLongitude, _systemConfigService, cancellationToken);
        return (quote?.DistanceKm, quote?.Fee ?? 0m);
    }

    /// <summary>
    /// Chặn điểm trả xe ngoài phạm vi như điểm nhận xe (cùng chính sách free/perKm/max).
    /// Không nhập điểm trả → mặc định trả tại điểm nhận. Chỉ kiểm tra phạm vi,
    /// phí giao xe vẫn tính theo điểm nhận để không đổi dòng tiền.
    /// </summary>
    private async Task<(decimal Latitude, decimal Longitude)> ResolveReturnAsync(
        Vehicle vehicle,
        CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        var latitude = request.ReturnLatitude ?? request.PickupLatitude!.Value;
        var longitude = request.ReturnLongitude ?? request.PickupLongitude!.Value;

        await DeliveryPricing.ResolveAsync(vehicle, latitude, longitude, _systemConfigService, cancellationToken, returnPoint: true);
        return (latitude, longitude);
    }

    public async Task<InspectionReportResponse> RequestCheckInRevisionAsync(long id, long customerId, CheckInReviewRequest request, CancellationToken ct = default)
    {
        var booking = await _repo.GetByIdAsync(id, ct) ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.CustomerId != customerId || booking.Status != "DepositPaid")
            throw new ValidationException(["Chỉ khách thuê của đơn đang chờ nhận xe được yêu cầu lập lại biên bản."]);
        await _repo.EnsureAvailableAsync(booking, ct);
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            throw new ValidationException(["Nhập lý do yêu cầu lập lại biên bản (tối đa 1000 ký tự)."]);
        var report = await _repo.GetInspectionReportAsync(id, "CheckIn", ct) ?? throw new ValidationException(["Chưa có biên bản nhận xe."]);
        if (report.Version != request.ExpectedVersion || report.RequiresRevision)
            throw new ValidationException(["Biên bản đã thay đổi hoặc đang chờ lập lại. Vui lòng tải lại."]);
        await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
        {
            report.RequiresRevision = true;
            report.RevisionReason = request.Reason.Trim();
            report.Version++; // Invalidate stale forms without publishing another document.
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);
            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = id, FromStatus = booking.Status, ToStatus = booking.Status,
                ChangedBy = customerId, Note = "Khách yêu cầu lập lại biên bản nhận xe: " + report.RevisionReason
            }, innerCt);
            await _repo.SaveChangesAsync(innerCt);
        }, ct);
        await NotifyUserAsync(booking.OwnerId, booking, "Khách yêu cầu lập lại biên bản nhận xe",
            $"{booking.BookingCode}: {report.RevisionReason}", "owner", $"/owner/bookings/{id}", "CheckInRevisionRequested", ct, $"v{report.Version}");
        return (await GetInspectionReportsAsync(id, customerId, false, ct)).Single(r => r.Type == report.Type);
    }

    public async Task<InspectionReportResponse> RequestCheckOutRevisionAsync(long id, long customerId, CheckInReviewRequest request, CancellationToken ct = default)
    {
        var booking = await _repo.GetByIdAsync(id, ct) ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.CustomerId != customerId || booking.Status is not ("InProgress" or "Returning"))
            throw new ValidationException(["Chỉ khách thuê của chuyến đang trả xe được yêu cầu lập lại biên bản."]);
        await _repo.EnsureAvailableAsync(booking, ct);
        if (string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Trim().Length > 1000)
            throw new ValidationException(["Nhập lý do yêu cầu lập lại biên bản (tối đa 1000 ký tự)."]);
        if (await _disputeRepository.HasOpenDisputeForBookingAsync(id, ct))
            throw new ValidationException(["Biên bản đang có tranh chấp. Vui lòng chờ xử lý."]);
        var report = await _repo.GetInspectionReportAsync(id, "CheckOut", ct) ?? throw new ValidationException(["Chưa có biên bản trả xe."]);
        if (report.Version != request.ExpectedVersion || report.RequiresRevision)
            throw new ValidationException(["Biên bản đã thay đổi, đang chờ lập lại hoặc đã được xác nhận. Vui lòng tải lại."]);
        await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
        {
            report.RequiresRevision = true;
            report.RevisionReason = request.Reason.Trim();
            report.Version++; // Invalidate stale forms without publishing another document.
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);
            await _repo.AddStatusHistoryAsync(new BookingStatusHistory { BookingId = id, FromStatus = booking.Status, ToStatus = booking.Status, ChangedBy = customerId, Note = "Khách yêu cầu lập lại biên bản trả xe: " + report.RevisionReason }, innerCt);
            await _repo.SaveChangesAsync(innerCt);
        }, ct);
        await NotifyUserAsync(booking.OwnerId, booking, "Khách yêu cầu lập lại biên bản trả xe", $"{booking.BookingCode}: {report.RevisionReason}", "owner", $"/owner/bookings/{id}", "CheckOutRevisionRequested", ct, $"v{report.Version}");
        return (await GetInspectionReportsAsync(id, customerId, false, ct)).Single(r => r.Type == report.Type);
    }

    public Task<BookingResponse> ConfirmCheckInVersionAsync(long id, long customerId, int expectedVersion, CancellationToken ct = default)
        => ConfirmCheckInCoreAsync(id, customerId, expectedVersion, ct);

    public Task<BookingResponse> ConfirmCheckInAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
        => ConfirmCheckInCoreAsync(bookingId, customerId, 1, cancellationToken);

    private async Task<BookingResponse> ConfirmCheckInCoreAsync(long bookingId, long customerId, int expectedVersion, CancellationToken cancellationToken)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền xác nhận check-in cho booking này." });

        var report = await _repo.GetInspectionReportAsync(bookingId, "CheckIn", cancellationToken);
        if (report is null)
            throw new ValidationException(new[] { "Chưa có biên bản check-in để xác nhận." });

        // Confirmation advances the version once. A lost response may be retried
        // with the version the customer reviewed, without repeating the handover.
        if (expectedVersion > 0 && report.Version - 1 == expectedVersion
            && booking.Status is "InProgress" or "Returning" or "Returned" or "Completed")
            return await MapAsync(booking, cancellationToken);
        if (booking.Status != "DepositPaid")
            throw new ValidationException(new[] { "Booking không ở trạng thái chờ xác nhận check-in." });
        if (expectedVersion <= 0 || report.Version != expectedVersion)
            throw new ValidationException(["Biên bản đã thay đổi. Hãy tải lại và kiểm tra trước khi nhận xe."]);

        var hasActiveContract = await _contractService.HasActiveContractAsync(bookingId, cancellationToken);
        if (!hasActiveContract)
        {
            throw new ValidationException(new[]
            {
                "Booking chưa có hợp đồng hiệu lực (Active). Cả chủ xe và khách hàng cần ký hợp đồng trước khi nhận xe."
            });
        }

        return await ApplyCheckInAsync(booking, report, customerId, hasActiveContract, null, cancellationToken);
    }

    public async Task<BookingResponse> StaffConfirmCheckInAsync(
        long bookingId,
        long staffId,
        string overrideReason,
        CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.Status != "DepositPaid")
            throw new ValidationException(new[] { "Booking không ở trạng thái chờ xác nhận check-in." });

        if (string.IsNullOrWhiteSpace(overrideReason))
            throw new ValidationException(new[] { "Cần nhập lý do khi nhân viên xác nhận check-in không có hợp đồng hiệu lực." });

        var report = await _repo.GetInspectionReportAsync(bookingId, "CheckIn", cancellationToken);
        if (report is null)
            throw new ValidationException(new[] { "Chưa có biên bản check-in để xác nhận." });

        var hasActiveContract = await _contractService.HasActiveContractAsync(bookingId, cancellationToken);

        return await ApplyCheckInAsync(booking, report, staffId, hasActiveContract, overrideReason, cancellationToken);
    }

    private async Task<BookingResponse> ApplyCheckInAsync(
        Booking booking,
        InspectionReport report,
        long? actorId,
        bool hasActiveContract,
        string? overrideReason,
        CancellationToken cancellationToken)
    {
        // Use the same vehicle lock as booking creation so an early handover
        // cannot race a new reservation for the otherwise free interval.
        var handle = await _redisLockService.AcquireLockAsync(
            $"booking:create:{booking.VehicleId}", TimeSpan.FromSeconds(30), cancellationToken);
        if (handle is null) throw new AppException(ErrorCode.REDIS_LOCK_FAILED);
        try
        {
            return await ApplyCheckInCoreAsync(booking, report, actorId, hasActiveContract, overrideReason, cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(handle, CancellationToken.None);
        }
    }

    private async Task<BookingResponse> ApplyCheckInCoreAsync(
        Booking booking, InspectionReport report, long? actorId, bool hasActiveContract,
        string? overrideReason, CancellationToken cancellationToken)
    {
        await EnsureCheckInAvailableAsync(booking, cancellationToken);
        if (report.RequiresRevision) throw new ValidationException(["Biên bản đang chờ chủ xe lập lại, chưa thể xác nhận nhận xe."]);
        report.Version++;

        if (overrideReason is not null)
        {
            await _auditLogRepository.AddAsync(new AuditLog
            {
                ActorId = actorId,
                ActorRole = "Staff/Admin",
                Action = "CheckInOverrideWithoutActiveContract",
                EntityType = nameof(Booking),
                EntityId = booking.Id,
                OldValue = JsonSerializer.Serialize(new { hasActiveContract }),
                NewValue = JsonSerializer.Serialize(new { overrideReason, status = booking.Status }),
                CreatedAt = DateTime.UtcNow,
            }, cancellationToken);
        }

        await BookingReturnRules.EnsureVehicleReturnedAsync(_repo, booking, cancellationToken);

        var oldStatus = booking.Status;
        booking.Status = "InProgress";
        booking.UpdatedAt = DateTime.UtcNow;
        _repo.Update(booking);

        await _repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = oldStatus,
            ToStatus = "InProgress",
            ChangedBy = actorId,
            Note = actorId is null ? "Hệ thống tự duyệt biên bản check-in sau thời gian chờ do Admin cấu hình." : hasActiveContract
                ? "Khách hàng xác nhận biên bản check-in và nhận xe."
                : $"Nhân viên xác nhận check-in (không có hợp đồng hiệu lực). Lý do: {overrideReason}",
        }, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        var actorRole = actorId is null ? "System" : actorId == booking.CustomerId ? "Customer" : "Staff";
        await _auditLog.LogAsync(actorId, actorRole,
            actorId is null ? "Booking.AutoCheckInConfirm" : overrideReason is null ? "Booking.CheckInConfirm" : "Booking.StaffCheckIn",
            "Booking", booking.Id,
            oldStatus, JsonSerializer.Serialize(new
            {
                status = "InProgress",
                hasActiveContract,
                overrideReason,
            }), ct: cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            actorId is null ? "Hệ thống đã tự duyệt nhận xe" : overrideReason is null ? "Khách đã xác nhận nhận xe" : "Check-in đã được xác nhận",
            actorId is null ? $"{booking.BookingCode}: Hệ thống tự duyệt biên bản check-in do hết thời gian chờ xác nhận."
            : overrideReason is null
                ? $"{booking.BookingCode}: Khách đã xác nhận biên bản check-in và nhận xe."
                : $"{booking.BookingCode}: Nhân viên đã xác nhận check-in thay khách.",
            "owner",
            $"/owner/bookings/{booking.Id}",
            "BookingCheckedIn",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    public Task<BookingResponse> ConfirmCheckOutAsync(long bookingId, long customerId, CancellationToken cancellationToken = default, int expectedVersion = 1)
        => ConfirmCheckOutCoreAsync(bookingId, customerId, "Wallet", cancellationToken, expectedVersion);

    public Task<BookingResponse> ConfirmCheckOutWithPaymentAsync(long id, long customerId, ConfirmCheckoutRequest request, CancellationToken ct = default)
        => ConfirmCheckOutCoreAsync(id, customerId, request.PaymentMethod, ct, request.ExpectedVersion);

    public Task<BookingResponse> StaffConfirmCheckOutAsync(long bookingId, long staffId, StaffConfirmCheckoutRequest request, CancellationToken ct)
    {
        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 1000)
            throw new ValidationException(["Ghi rõ lý do xác nhận bàn giao, tối đa 1000 ký tự."]);
        return ConfirmCheckOutCoreAsync(bookingId, staffId, "External", ct, request.ExpectedVersion, staffReason: reason);
    }

    private async Task<BookingResponse> ConfirmCheckOutCoreAsync(long bookingId, long actorId, string paymentMethod,
        CancellationToken cancellationToken, int expectedVersion, bool automatic = false, string? staffReason = null)
    {
        if (paymentMethod is not ("Wallet" or "External"))
            throw new ValidationException(["Chọn thanh toán qua ví hoặc thanh toán trực tiếp."]);
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        var assisted = staffReason != null;
        if (assisted)
        {
            var customer = await _userRepo.GetByIdAsync(booking.CustomerId, cancellationToken);
            if (actorId == booking.OwnerId || actorId == booking.CustomerId || customer?.Status == "Active")
                throw new ValidationException(["Chỉ nhân viên độc lập được xác nhận thay khách bị khóa."]);
        }
        else if (booking.CustomerId != actorId)
            throw new ValidationException(new[] { "Ban khong co quyen xac nhan check-out cho booking nay." });

        // A retry only returns the committed return; payment choices have a separate endpoint.
        if (booking.Status is "Returned" or "Completed")
            return await MapAsync(booking, cancellationToken);
        if (booking.Status is not ("Returning" or "InProgress"))
            throw new ValidationException(new[] { "Booking khong o trang thai cho xac nhan check-out." });

        if (DateTime.UtcNow < await CheckoutReportService.CheckoutStartAsync(_repo, booking, cancellationToken))
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể xác nhận check-out." });

        var report = await _repo.GetInspectionReportAsync(bookingId, "CheckOut", cancellationToken);
        if (report is null)
            throw new ValidationException(new[] { "Chua co bien ban check-out de xac nhan." });

        if (report.RequiresRevision)
            throw new ValidationException(["Biên bản trả xe đang chờ chủ xe lập lại."]);
        if (report.Version != expectedVersion)
            throw new ValidationException(["Biên bản đã thay đổi. Vui lòng tải lại và kiểm tra trước khi xác nhận."]);
        if (await _disputeRepository.HasOpenDisputeForBookingAsync(bookingId, cancellationToken))
            throw new ValidationException(["Biên bản đang có tranh chấp. Vui lòng chờ xử lý trước khi xác nhận và thu phụ phí."]);
        var now = DateTime.UtcNow;
        var oldStatus = booking.Status;
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            booking.Status = "Returned";
            booking.ReturnedAt = now; // Confirmation time, never the earlier self-reported return.
            booking.UpdatedAt = now;
            _repo.Update(booking);
            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id, FromStatus = oldStatus, ToStatus = "Returned",
                ChangedBy = automatic ? null : actorId, CreatedAt = now,
                Note = assisted ? $"Nhân viên xác nhận đã trả xe. Lý do: {staffReason}"
                    : automatic ? "Hệ thống tự duyệt biên bản check-out sau thời gian chờ do Admin cấu hình; phụ phí chưa thanh toán, không tự trừ ví ở bước này."
                    : "Khách xác nhận biên bản, giờ bàn giao và đồng ý thanh toán toàn bộ phụ phí đã hiển thị (trả trễ, vượt km và các khoản phát sinh được chọn)."
            }, ct);
            var pendingFees = (await _repo.GetSurchargesAsync(bookingId, ct))
                .Where(f => CheckoutReportService.IsCheckoutFee(f.FeeType) && f.Status == "PendingConfirmation").ToList();
            foreach (var fee in pendingFees)
            {
                fee.Status = paymentMethod == "External" ? "ExternalPending" : "Unpaid";
                fee.UpdatedAt = now;
            }
            await _repo.SaveChangesAsync(ct);
            if (!assisted && !automatic && paymentMethod == "Wallet" && pendingFees.Count > 0)
                await _walletService.TryCollectUnpaidSurchargesAsync(booking, now, ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await _auditLog.LogAsync(automatic ? null : actorId, assisted ? "Staff/Admin" : automatic ? "System" : "Customer",
            assisted ? "Booking.StaffCheckOutConfirm" : automatic ? "Booking.AutoCheckOutConfirm" : "Booking.CheckOutConfirm", "Booking", booking.Id,
            oldStatus, JsonSerializer.Serialize(new { status = "Returned", paymentMethod, staffReason }), ct: cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            assisted ? "Nhân viên đã xác nhận trả xe" : automatic ? "Hệ thống đã tự duyệt trả xe" : "Khách đã xác nhận trả xe",
            assisted ? $"{booking.BookingCode}: Nhân viên đã xác nhận bàn giao. Vui lòng kiểm tra biên bản." : automatic ? $"{booking.BookingCode}: Hệ thống tự duyệt biên bản check-out do hết thời gian chờ. Vui lòng kiểm tra và xác nhận đã nhận xe."
                : $"{booking.BookingCode}: Khách đã xác nhận biên bản check-out và trả xe. Vui lòng kiểm tra và xác nhận đã nhận xe.",
            "owner",
            $"/owner/bookings/{booking.Id}",
            "BookingCheckedOut",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    public async Task<BookingResponse> SettleCheckoutSurchargesAsync(long id, long actorId, CheckoutPaymentRequest request, CancellationToken ct = default)
    {
        var booking = await _repo.GetByIdAsync(id, ct) ?? throw new NotFoundException("Booking không tồn tại.");
        if (request.Action is not ("Wallet" or "External" or "ConfirmExternal"))
            throw new ValidationException(["Thao tác thanh toán không hợp lệ."]);
        var ownerConfirmation = request.Action == "ConfirmExternal";
        if (ownerConfirmation ? booking.OwnerId != actorId : booking.CustomerId != actorId)
            throw new ValidationException(["Bạn không có quyền thực hiện thao tác thanh toán này."]);
        if (booking.Status is not ("Returned" or "Completed"))
            throw new ValidationException(["Cần xác nhận biên bản trả xe trước khi thanh toán phụ thu."]);
        if (ownerConfirmation && (string.IsNullOrWhiteSpace(request.Note) || request.Note.Length > 1000))
            throw new ValidationException(["Chủ xe cần ghi chú xác nhận đã nhận tiền trực tiếp (tối đa 1000 ký tự)."]);
        var changed = new List<long>();
        await _disputeRepository.ExecuteInTransactionAsync(async innerCt =>
        {
            var current = await _repo.GetInspectionReportAsync(id, "CheckOut", innerCt)
                ?? throw new ValidationException(["Chưa có biên bản trả xe."]);
            if (current.Version != request.ExpectedVersion)
                throw new ValidationException(["Biên bản đã thay đổi. Vui lòng tải lại trước khi thanh toán."]);
            if (await _disputeRepository.HasOpenDisputeForBookingAsync(id, innerCt))
                throw new ValidationException(["Đang có tranh chấp; cần xử lý trước khi thanh toán phụ thu."]);
            var fees = (await _repo.GetSurchargesAsync(id, innerCt))
                .Where(f => CheckoutReportService.IsCheckoutFee(f.FeeType) &&
                    (ownerConfirmation ? f.Status == "ExternalPending" : f.Status is "Unpaid" or "ExternalPending")).ToList();
            foreach (var fee in fees)
            {
                fee.Status = ownerConfirmation ? "PaidExternal" : request.Action == "External" ? "ExternalPending" : "Unpaid";
                fee.UpdatedAt = DateTime.UtcNow;
                if (ownerConfirmation) fee.EvidenceNote = $"{fee.EvidenceNote} | Chủ xe #{actorId} xác nhận đã nhận trực tiếp: {request.Note!.Trim()}";
                changed.Add(fee.Id);
            }
            if (fees.Count > 0)
            {
                // Serialize this choice with wallet collection and owner confirmation.
                booking.UpdatedAt = DateTime.UtcNow;
                _repo.Update(booking);
                await _repo.SaveChangesAsync(innerCt);
                if (request.Action == "Wallet")
                    await _walletService.TryCollectUnpaidSurchargesAsync(booking, DateTime.UtcNow, innerCt);
                await _repo.SaveChangesAsync(innerCt);
            }
        }, ct);
        if (changed.Count > 0)
            await _auditLog.LogAsync(actorId, ownerConfirmation ? "Owner" : "Customer", "Booking.SurchargePayment." + request.Action,
                "Booking", id, null, JsonSerializer.Serialize(new { feeIds = changed, request.Note }), ct: ct);
        if (changed.Count > 0)
            await NotifyUserAsync(ownerConfirmation ? booking.CustomerId : booking.OwnerId, booking,
                ownerConfirmation ? "Chủ xe đã xác nhận nhận tiền phụ thu" : "Khách cập nhật thanh toán phụ thu",
                $"{booking.BookingCode}: " + (ownerConfirmation ? "Đã ghi nhận tiền phụ thu trực tiếp. Xem trạng thái nhận lại xe trong chi tiết chuyến." : "Mở chi tiết chuyến để kiểm tra thanh toán phụ thu."),
                ownerConfirmation ? "customer" : "owner",
                ownerConfirmation ? $"/customer/bookings/{id}" : $"/owner/bookings/{id}", "CheckoutPaymentUpdated", ct, $"{request.Action}:{booking.UpdatedAt.Ticks}");
        return await MapAsync(booking, ct);
    }

    public async Task<BookingResponse> OwnerConfirmReceiptAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Bạn không có quyền xác nhận cho booking này." });

        if (booking.Status != "Returned")
            throw new ValidationException(new[] { "Chỉ có thể xác nhận đã nhận xe khi khách đã trả xe." });

        if (DateTime.UtcNow < await CheckoutReportService.CheckoutStartAsync(_repo, booking, cancellationToken))
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể xác nhận." });
        if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
            throw new ValidationException(["Booking đang có tranh chấp. Cần xử lý xong trước khi xác nhận hoàn tất bàn giao."]);

        // Hệ thống chỉ thu tiền cọc. Phần tiền thuê còn lại do khách và chủ xe thanh toán
        // trực tiếp ngoài hệ thống; chỉ ghi nhận số tiền để đối soát, không chặn hoàn tất.
        var outstanding = await _walletService.GetOutstandingBalanceAsync(booking, cancellationToken);

        var oldStatus = booking.Status;
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            var report = await _repo.GetInspectionReportAsync(booking.Id, "CheckOut", ct);
            if (report is null || report.RequiresRevision)
                throw new ValidationException(["Cần hoàn tất biên bản check-out và khách xác nhận trước khi nhận lại xe."]);
            if ((await _repo.GetSurchargesAsync(booking.Id, ct)).Any(CheckoutReportService.BlocksOwnerReceipt))
                throw new ValidationException(["Cần hoàn tất thanh toán phụ phí trước khi xác nhận đã nhận xe. Nếu khách trả trực tiếp, hãy xác nhận đã nhận đủ tiền phụ thu trước."]);
            booking.Status = "Completed";
            booking.CompletedAt = DateTime.UtcNow;
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Completed",
                ChangedBy = ownerId,
                Note = outstanding > 0m
                    ? $"Chu xe xac nhan da nhan xe, chuyen di hoan tat. Con {outstanding:N0}d tien thue khach thanh toan truc tiep cho chu xe."
                    : "Chu xe xac nhan da nhan xe, chuyen di hoan tat.",
            }, ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await _auditLog.LogAsync(ownerId, "Owner", "Booking.OwnerReceipt", "Booking", booking.Id,
            oldStatus, JsonSerializer.Serialize(new { status = "Completed", rentPaidDirectly = outstanding }), ct: cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Chủ xe đã xác nhận nhận xe",
            $"{booking.BookingCode}: Chủ xe đã xác nhận đã nhận xe. Chuyến đi đã hoàn tất.",
            "customer",
            $"/customer/bookings/{booking.Id}",
            "BookingReceiptConfirmed",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    public async Task<BookingResponse> ReportOwnerNoShowAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Ban khong co quyen bao cao cho booking nay." });

        if (booking.Status != "DepositPaid")
            throw new ValidationException(new[] { "Chỉ báo chủ xe không giao xe khi booking đang chờ nhận xe (đã đặt cọc)." });

        var now = DateTime.UtcNow;
        await _repo.EnsureAvailableAsync(booking, cancellationToken);
        if (now < booking.StartDate)
            throw new ValidationException(new[] { "Chưa đến thời điểm nhận xe. Vui lòng chờ sau khi quá hạn nhận xe." });

        if (await _repo.HasInspectionReportAsync(booking.Id, "CheckIn", cancellationToken))
            throw new ValidationException(new[] { "Đã có biên bản check-in (chủ xe đã giao xe), không thể báo chủ xe không giao xe." });

        if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
            throw new ValidationException(new[] { "Booking đang có tranh chấp. Không thể báo chủ xe không giao xe." });

        const string reason = "Chủ xe không giao xe đúng lịch: hoàn 100% tiền cọc cho khách hàng và trừ điểm uy tín của chủ xe.";
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            // Gia hạn đang chờ ký chưa hiệu lực: hủy trước để hoàn 100% cọc bổ sung,
            // quote hủy tính trên số liệu hợp đồng gốc.
            await _contractService.CancelPendingExtensionForBookingAsync(booking.Id,
                "Hủy booking do chủ xe không giao xe; hủy gia hạn chưa ký và hoàn cọc bổ sung.", ct);

            var paidDeposit = await _walletService.GetPaidDepositAmountAsync(booking.Id, ct);
            var quote = _walletService.BuildContractOverdueQuote(booking, paidDeposit, now,
                "Chủ xe không giao xe đúng hạn: hoàn 100% tiền cọc cho khách hàng. Chủ xe bị giảm điểm uy tín.");

            await _walletService.ApplyCancellationWalletSettlementAsync(booking, quote, now, ct, "OwnerNoShow");
            await _contractService.CancelLiveForBookingAsync(booking.Id, reason, null, ct);

            var previousStatus = booking.Status;
            booking.Status = "Cancelled";
            booking.CancelReason = reason;
            booking.CancelledAt = now;
            booking.UpdatedAt = now;
            booking.CancellationPolicyTier = quote.HasPaidDeposit ? "OwnerNoShowFullRefund" : "UnpaidFree";
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = previousStatus,
                ToStatus = "Cancelled",
                ChangedBy = customerId,
                Note = $"{reason} Hoàn cọc: {quote.RefundAmount:N0}đ.",
            }, ct);

            await ApplyTrustPenaltyAsync(booking.OwnerId, ct);
            await BookingCancellationFinalizer.FinalizeAsync(
                _repo, _sponsorReversalService, booking.Id, "Owner no-show", ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);
        await _walletService.TrySettlePlatformFeeAsync(booking, now, cancellationToken);

        await _auditLog.LogAsync(customerId, "Customer", "Booking.OwnerNoShow", "Booking", booking.Id,
            "DepositPaid", JsonSerializer.Serialize(new { booking.BookingCode, status = "Cancelled", reason }), ct: cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            "Khách báo chủ xe không giao xe",
            $"{booking.BookingCode}: Khách hàng báo cáo bạn không giao xe đúng lịch. Booking đã bị hủy, hoàn cọc cho khách và bạn bị trừ điểm uy tín.",
            "owner",
            $"/owner/bookings/{booking.Id}",
            "BookingOwnerNoShow",
            cancellationToken);

        return await MapAsync(booking, cancellationToken);
    }

    private async Task ApplyTrustPenaltyAsync(long userId, CancellationToken cancellationToken)
    {
        // Phạt uy tín: tăng số lần gây hủy và hạ điểm tin cậy của chủ xe (không phạt tiền).
        await _repo.BumpTrustPenaltyAsync(userId, 1, cancellationToken);
    }

    public async Task<List<InspectionReportResponse>> GetInspectionReportsAsync(
        long bookingId,
        long userId,
        bool isStaffOrAdmin,
        CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (!isStaffOrAdmin && booking.CustomerId != userId && booking.OwnerId != userId)
            throw new ValidationException(new[] { "Bạn không có quyền xem biên bản của booking này." });

        var reports = await _repo.GetInspectionReportsAsync(bookingId, cancellationToken);
        var images = await _repo.GetCheckInOutImagesAsync(bookingId, cancellationToken);
        var fees = await _repo.GetSurchargesAsync(bookingId, cancellationToken);
        var pickupConfirmedAt = reports.Any(r => r.Type == "CheckOut")
            ? await CheckoutReportService.ConfirmedPickupAtAsync(_repo, booking, cancellationToken)
            : null;

        var responses = new List<InspectionReportResponse>();
        foreach (var report in reports)
        {
            var confirmed = report.Type == "CheckIn"
                ? booking.Status is "InProgress" or "Returning" or "Returned" or "Completed"
                : booking.Status is "Returned" or "Completed";
            var response = MapInspectionReport(report, images, confirmed);
            if (report.Type == "CheckOut")
            {
                response.ActualReturnAt = CheckoutReportService.ResolveReturnAt(report.ActualReturnAt, pickupConfirmedAt, report.CreatedAt);
                response.LateReturnFee = fees.Where(f => f.FeeType == "LateReturn" && f.Status != "Cancelled").Sum(f => f.Amount);
                var savedTerms = await _repo.GetSurchargeTermsAsync(bookingId, cancellationToken);
                var lateTerm = savedTerms.FirstOrDefault(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase));
                response.LateReturnHours = report.ActualReturnAt.HasValue ? Math.Round(Math.Max((decimal)(report.ActualReturnAt.Value - booking.EndDate).TotalHours, 0m), 2) : 0m;
                if (lateTerm is null && response.LateReturnHours > 0)
                {
                    response.LateReturnFeeStatus = "MissingPolicy";
                    response.LateReturnFeeNote = $"Trả trễ {response.LateReturnHours:N2} giờ nhưng đơn chưa lưu điều khoản phí trả trễ. Số 0đ hiện tại chưa phải kết quả đối soát. Chủ xe có thể đề xuất bổ sung chính sách hiện tại trong bản sửa; khách cần kiểm tra và đồng ý trước khi thu.";
                    var policy = (await _repo.GetActiveSurchargePoliciesAsync(booking.VehicleId, cancellationToken))
                        .FirstOrDefault(p => p.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase));
                    if (policy is not null && report.ActualReturnAt.HasValue)
                        response.ProposedLateReturnFee = Math.Round(LateReturnSurchargeCalculator.Calculate(booking, report.ActualReturnAt.Value,
                            CheckoutReportService.LateReturnTerm(booking, policy))?.Amount ?? 0, 0);
                }
                else
                {
                    response.LateReturnFeeStatus = response.LateReturnHours <= 0 ? "OnTime" : "Configured";
                    response.LateReturnFeeNote = response.LateReturnHours <= 0 ? "Trả xe không quá giờ hẹn; không phát sinh phí trả trễ." :
                        $"Trả trễ {response.LateReturnHours:N2} giờ. Phí tính theo điều khoản đã lưu, miễn trễ {lateTerm?.LateGraceHours ?? 0:N2} giờ đầu.";
                }
                response.AdditionalSurcharges = fees.Where(f => CheckoutReportService.IsAdditionalFee(f.FeeType) && f.Status != "Cancelled")
                    .GroupBy(f => f.BookingSurchargeTermId).Select(g => new CheckoutSurchargeResponse {
                        TermId = g.Key, Name = g.First().Name, Quantity = g.All(f => f.CalculationMethod == "Adjustment") ? 1 : g.Sum(f => f.Quantity),
                        UnitPrice = g.All(f => f.CalculationMethod == "Adjustment") ? g.Sum(f => f.Amount) : g.First().UnitPrice,
                        Amount = g.Sum(f => f.Amount), Note = string.Join(" | ", g.Select(f => f.EvidenceNote).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct())
                    }).ToList();
                response.ExcessMileageFee = fees.Where(f => f.FeeType == "ExcessMileage" && f.Status != "Cancelled").Sum(f => f.Amount);
                response.PendingSurchargeAmount = fees.Where(f => f.Status == "PendingConfirmation").Sum(f => f.Amount);
                response.PaidSurchargeAmount = fees.Where(f => f.Status is "Charged" or "PaidExternal").Sum(f => f.Amount);
                response.ExternalPendingSurchargeAmount = fees.Where(f => f.Status == "ExternalPending").Sum(f => f.Amount);
                response.ExternalPaidSurchargeAmount = fees.Where(f => f.Status == "PaidExternal").Sum(f => f.Amount);
                response.OutstandingSurchargeAmount = fees.Where(f => (f.Status == "Unpaid" || f.Status == "ExternalPending")).Sum(f => f.Amount);
                var checkIn = reports.FirstOrDefault(r => r.Type == "CheckIn");
                response.InitialOdometerKm = checkIn?.OdometerKm;
                if (checkIn?.OdometerKm is int initial && report.OdometerKm is int final) response.TravelledKm = final - initial;
                var term = (await _repo.GetSurchargeTermsAsync(bookingId, cancellationToken)).FirstOrDefault(t => t.FeeType == "ExcessMileage");
                if (term is not null && checkIn?.OdometerKm is not null && report.OdometerKm is not null)
                {
                    var mileage = ExcessMileageSurchargeCalculator.Calculate(booking, checkIn.OdometerKm, report.OdometerKm, term)!;
                    response.TravelledKm = mileage.TravelledKm; response.IncludedKm = mileage.IncludedKm; response.ExcessKm = mileage.ExcessKm;
                }
                if (userId == booking.CustomerId &&
                    await _disputeRepository.GetOpenDisputeForBookingAsync(bookingId, cancellationToken) is { } active)
                {
                    response.ActiveDispute = new CheckoutDisputeResponse(active.Id, active.UpdatedAt,
                        DisputeService.CanWithdraw(active, booking.CustomerId));
                }
                response.Revisions = await _repo.GetInspectionRevisionsAsync(report.Id, cancellationToken);
            }
            // Check-in archives prior documents. Checkout snapshots include the current document.
            if (report.Type == "CheckIn")
                await IncludeCheckInHistoryAsync(response, cancellationToken);
            else
                response.DisplayVersion = Math.Max(1, response.Revisions.Count);
            responses.Add(response);
        }
        return responses;
   }

    private async Task NotifyUserAsync(
        long userId,
        Booking booking,
        string title,
        string body,
        string roleTarget,
        string targetPath,
        string action,
        CancellationToken cancellationToken,
        string? deduplicationSuffix = null)
    {
        var deduplicationKey = string.IsNullOrWhiteSpace(deduplicationSuffix)
            ? $"booking:{booking.Id}:{action}:{userId}"
            : $"booking:{booking.Id}:{action}:{deduplicationSuffix}:{userId}";
        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            Type = "Booking",
            Title = title,
            Body = body,
            DataJson = JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                bookingCode = booking.BookingCode,
                vehicleId = booking.VehicleId,
                status = booking.Status,
                riskScore = booking.RiskScore,
                roleTarget,
                targetPath,
                action
            }),
            Channel = "InApp",
            DeduplicationKey = deduplicationKey
        }, cancellationToken);
    }

    public static decimal GetDiscountPercent(int totalDays)
        => PromotionDiscountCalculator.RentalDiscountPercent(totalDays);

    private static decimal CalculatePlatformFee(decimal totalAmount, string feeType, decimal feeValue, decimal? minFee, decimal? maxFee)
    {
        var fee = feeType.Equals("Fixed", StringComparison.OrdinalIgnoreCase)
            ? feeValue
            : totalAmount * feeValue / 100m;

        if (minFee.HasValue) fee = Math.Max(fee, minFee.Value);
        if (maxFee.HasValue) fee = Math.Min(fee, maxFee.Value);
        return Math.Round(Math.Clamp(fee, 0m, totalAmount), 0);
    }

    private static string GenerateCode()
    {
        var now = DateTime.UtcNow;
        return $"BK{now:yyyyMMdd}{Random.Shared.Next(1000, 9999)}";
    }

    private async Task SnapshotSurchargeTermsAsync(Booking booking, Vehicle vehicle, CancellationToken cancellationToken)
    {
        var policies = await _repo.GetActiveSurchargePoliciesAsync(vehicle.Id, cancellationToken);
        if (policies.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var terms = policies.Select(policy => new BookingSurchargeTerm
        {
            BookingId = booking.Id,
            VehicleId = booking.VehicleId,
            VehicleSurchargePolicyId = policy.Id,
            FeeType = policy.FeeType,
            Name = policy.Name,
            Description = policy.Description,
            CalculationMethod = policy.CalculationMethod,
            UnitPrice = policy.UnitPrice,
            IncludedKm = policy.IncludedKm,
            AllowanceScope = policy.AllowanceScope,
            LateGraceHours = policy.LateGraceHours,
            LateDayThresholdHours = policy.LateDayThresholdHours,
            LateDailyRate = policy.LateDailyRate,
            MaxAmount = policy.MaxAmount,
            CreatedAt = now,
        }).ToList();

        await _repo.AddSurchargeTermsAsync(terms, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);
    }

    private async Task<BookingRiskResult> CalculateBookingRiskAsync(
        long customerId,
        DateTime startDate,
        int totalDays,
        decimal totalAmount,
        decimal depositAmount,
        bool vehicleRequiresDeposit,
        DateTime bookingCreatedAt,
        long? currentBookingId,
        CancellationToken cancellationToken)
    {
        var customer = await _userRepo.GetByIdAsync(customerId, cancellationToken)
            ?? throw new NotFoundException("KhÃ¡ch hÃ ng khÃ´ng tá»“n táº¡i.");
        var profile = await _repo.GetCustomerProfileByUserIdAsync(customerId, cancellationToken);
        var trustScore = await _repo.GetTrustScoreByUserIdAsync(customerId, cancellationToken);
        var ownerReviewStats = await _repo.GetOwnerReviewStatsForCustomerAsync(customerId, cancellationToken);
        var activeBookingCount = await _repo.CountActiveBookingsByCustomerAsync(customerId, currentBookingId, cancellationToken);
        var recentBookingCount = await _repo.CountRecentBookingsByCustomerAsync(
            customerId,
            bookingCreatedAt.AddDays(-7),
            currentBookingId,
            cancellationToken);

        return _bookingRiskScorer.Calculate(new BookingRiskContext
        {
            CustomerId = customerId,
            CustomerCreatedAt = customer.CreatedAt,
            IsEmailVerified = customer.IsEmailVerified,
            IsNationalIdVerified = profile?.NationalIdVerified == true,
            IsDriverLicenseVerified = profile?.DriverLicenseVerified == true,
            TrustScore = trustScore?.Score,
            CompletedTrips = trustScore?.CompletedTrips ?? 0,
            CancellationCount = trustScore?.CancellationCount ?? 0,
            ReportCount = trustScore?.ReportCount ?? 0,
            AverageRating = trustScore?.AverageRating,
            OwnerReviewCount = ownerReviewStats.OwnerReviewCount,
            OwnerAverageRating = ownerReviewStats.OwnerAverageRating,
            OwnerLowRatingCount = ownerReviewStats.OwnerLowRatingCount,
            OwnerRecentLowRatingCount90Days = ownerReviewStats.OwnerRecentLowRatingCount90Days,
            ActiveBookingCount = activeBookingCount,
            RecentBookingCount7Days = recentBookingCount,
            BookingCreatedAt = bookingCreatedAt,
            StartDate = startDate,
            TotalDays = totalDays,
            TotalAmount = totalAmount,
            DepositAmount = depositAmount,
            VehicleRequiresDeposit = vehicleRequiresDeposit,
        });
    }

    private async Task<DateOnly?> GetNextAvailableDateAsync(long vehicleId, DateTime startDate, DateTime endDate, CancellationToken cancellationToken)
    {
        return await _repo.GetNextAvailableDateAsync(vehicleId, startDate, endDate, cancellationToken);
    }

    private sealed record CheckInArchive(InspectionReport Report, List<CheckInOutImage> Images);

    private async Task IncludeCheckInHistoryAsync(InspectionReportResponse current, CancellationToken ct)
    {
        var revisions = await _repo.GetInspectionRevisionsAsync(current.Id, ct);
        current.DisplayVersion = revisions.Count + 1;
        var number = 0;
        foreach (var revision in revisions.OrderBy(r => r.Version))
        {
            number++;
            CheckInArchive? archive;
            try { archive = JsonSerializer.Deserialize<CheckInArchive>(revision.SnapshotJson); }
            catch (JsonException) { continue; }
            if (archive?.Report is not { Type: "CheckIn" } previous ||
                previous.Id != current.Id || previous.BookingId != current.BookingId) continue;

            var item = MapInspectionReport(previous, archive.Images ?? [], false);
            item.DisplayVersion = number;
            current.PreviousCheckIns.Add(item);
        }
    }

    private static InspectionReportResponse MapInspectionReport(
        InspectionReport report,
        IReadOnlyCollection<CheckInOutImage> images,
        bool isCustomerConfirmed)
    {
        return new InspectionReportResponse
        {
            Version = report.Version,
            RequiresRevision = report.RequiresRevision,
            RevisionReason = report.RevisionReason,
            Id = report.Id,
            BookingId = report.BookingId,
            Type = report.Type,
            CreatedByUserId = report.StaffId,
            ActualReturnAt = report.ActualReturnAt,
            OdometerKm = report.OdometerKm,
            FuelLevel = report.FuelLevel,
            DamageNoted = report.DamageNoted,
            DamageDescription = report.DamageDescription,
            ReportPdfUrl = report.ReportPdfUrl,
            CustomerSignatureUrl = report.CustomerSignatureUrl,
            IsCustomerConfirmed = isCustomerConfirmed,
            CreatedAt = report.CreatedAt,
            Images = images
                .Where(image => image.InspectionId == report.Id && (report.Type != "CheckIn" || report.Version == 1 || image.CreatedAt >= report.CreatedAt))
                .Select(image => new CheckInOutImageResponse
                {
                    Id = image.Id,
                    BookingId = image.BookingId,
                    InspectionId = image.InspectionId,
                    ImageUrl = image.ImageUrl,
                    ImageType = image.ImageType,
                    PhotoCategory = image.PhotoCategory,
                    UploadedBy = image.UploadedBy,
                    CreatedAt = image.CreatedAt,
                })
                .ToList(),
        };
    }

    private async Task<string> ResolveVehicleNameAsync(Vehicle vehicle, CancellationToken cancellationToken)
    {
        var brand = await _catalogRepository.GetVehicleBrandByIdAsync(vehicle.BrandId, cancellationToken);
        var model = await _catalogRepository.GetVehicleModelByIdAsync(vehicle.ModelId, cancellationToken);
        var name = $"{brand?.Name} {model?.Name}".Trim();
        return string.IsNullOrWhiteSpace(name) ? $"Xe #{vehicle.Id}" : name;
    }

    private async Task<BookingVehicleDetails> MapBookingVehicleDetailsAsync(
        Vehicle vehicle, Booking booking, string? ownerStatus, CancellationToken ct)
    {
        var images = await _catalogRepository.GetVehicleImageResponsesAsync(vehicle.Id, ct);
        var variant = vehicle.VariantId is int variantId
            ? await _catalogRepository.GetVehicleModelVariantByIdAsync(variantId, ct) : null;
        var canSeePlate = booking.EscrowHeldAt.HasValue
            || booking.Status is "DepositPaid" or "Confirmed" or "InProgress" or "Returning" or "Returned" or "Completed";
        return new BookingVehicleDetails(
            vehicle.Year,
            variant?.Name,
            canSeePlate ? vehicle.LicensePlate : null,
            vehicle.Status == VehicleStatus.Approved && !vehicle.ModerationHoldReportId.HasValue && ownerStatus == "Active",
            images.OrderByDescending(image => image.IsPrimary).Select(image => image.ImageUrl).ToList());
    }

    private async Task<BookingResponse> MapAsync(Booking b, CancellationToken cancellationToken)
    {
        var owner = await _userRepo.GetByIdAsync(b.OwnerId, cancellationToken);
        var customer = await _userRepo.GetByIdAsync(b.CustomerId, cancellationToken);
        var history = await _repo.GetStatusHistoryAsync(b.Id, cancellationToken);
        var pickupConfirmation = history.Where(h => h.ToStatus == "InProgress").OrderBy(h => h.CreatedAt).FirstOrDefault();
        var checkoutReport = await _repo.GetInspectionReportAsync(b.Id, "CheckOut", cancellationToken);
        var pricingDetails = await _repo.GetPricingDetailsAsync(b.Id, cancellationToken);
        var surchargeTerms = await _repo.GetSurchargeTermsAsync(b.Id, cancellationToken);
        var surcharges = await _repo.GetSurchargesAsync(b.Id, cancellationToken);
        var outstanding = surcharges.Where(f => (f.Status == "Unpaid" || f.Status == "ExternalPending")).Sum(f => f.Amount);
        var vehicle = await _repo.GetVehicleByIdAsync(b.VehicleId, cancellationToken);
        var vehicleDetails = vehicle is null ? null : await MapBookingVehicleDetailsAsync(
            vehicle, b, owner?.Status, cancellationToken);
        var risk = await CalculateBookingRiskAsync(
            b.CustomerId,
            b.StartDate,
            b.TotalDays,
            b.TotalAmount,
            b.DepositAmount,
            vehicle?.DepositPercent > 0,
            b.CreatedAt,
            b.Id,
            cancellationToken);

        var basePrice = b.BasePrice;
        var discountPercent = GetDiscountPercent(b.TotalDays);
        var discountAmount = Math.Round(basePrice * discountPercent / 100, 0);
        var restriction = b.BeforeHandover() || b.Status is "InProgress" or "Returning" or "Returned"
            ? await _repo.GetRestrictionAsync(b, cancellationToken) : BookingRestriction.None;
        var checkInUnavailableReason = restriction.Message() ?? await GetCheckInUnavailableReasonAsync(b, cancellationToken);
        var now = DateTime.UtcNow;
        var hasLatePickupRisk = (b.Status is "Approved" or "DepositPaid")
            && now >= b.StartDate.AddHours(-LatePickupAcceptWindowHours)
            && await BookingReturnRules.HasLatePickupRiskAsync(_repo, b, now, cancellationToken);
        var paidAmount = b.EscrowStatus == "None" ? 0m : Math.Max(b.EscrowAmount, 0m);
        var remainingAmount = Math.Max(b.TotalAmount - paidAmount, 0m);
        // Hệ thống chỉ thu cọc; phần còn lại khách trả trực tiếp cho chủ xe nên không
        // mở luồng thanh toán online để tránh khách trả hai lần.
        const bool canPayRemaining = false;

        return new BookingResponse
        {
            OutstandingSurchargeAmount = outstanding,
            ExternalPendingSurchargeAmount = surcharges.Where(f => f.Status == "ExternalPending").Sum(f => f.Amount),
            ExternalPaidSurchargeAmount = surcharges.Where(f => f.Status == "PaidExternal").Sum(f => f.Amount),
            Id = b.Id,
            BookingCode = b.BookingCode,
            CustomerId = b.CustomerId,
            CustomerName = customer?.FullName,
            VehicleId = b.VehicleId,
            VehicleType = vehicle?.VehicleType,
            VehicleImage = vehicleDetails?.ImageUrls.FirstOrDefault(),
            VehicleLicensePlate = vehicleDetails?.LicensePlate,
            VehicleDetails = vehicleDetails,
            VehicleName = vehicle is null ? null : await ResolveVehicleNameAsync(vehicle, cancellationToken),
            OwnerId = b.OwnerId,
            OwnerName = owner?.FullName,
            StartDate = b.StartDate,
            EndDate = b.EndDate,
            TotalDays = b.TotalDays,
            BasePrice = b.BasePrice,
            DiscountPercent = discountPercent,
            DiscountAmount = discountAmount,
            PlatformFee = b.PlatformFee,
            PlatformFeeType = b.PlatformFeeType,
            PlatformFeeValue = b.PlatformFeeValue,
            DepositAmount = b.DepositAmount,
            DepositPaymentMethod = await _repo.GetDepositPaymentMethodAsync(b.Id, cancellationToken),
            TotalAmount = b.TotalAmount,
            PaidAmount = paidAmount,
            RemainingAmount = remainingAmount,
            CanPayRemaining = canPayRemaining,
            EscrowAmount = b.EscrowAmount,
            EscrowStatus = b.EscrowStatus,
            EscrowHeldAt = b.EscrowHeldAt,
            EscrowSettledAt = b.EscrowSettledAt,
            PaymentDueAt = b.PaymentDueAt,
            CustomerReportedReturnAt = b.CustomerReportedReturnAt,
            ReturnedAt = b.ReturnedAt,
            CompletedAt = b.CompletedAt,
            PickupConfirmedAt = pickupConfirmation?.CreatedAt,
            PickupAutomaticallyConfirmed = pickupConfirmation is not null && pickupConfirmation.ChangedBy is null,
            ActualReturnAt = CheckoutReportService.ResolveReturnAt(checkoutReport?.ActualReturnAt, pickupConfirmation?.CreatedAt, checkoutReport?.CreatedAt),
            PickupAddress = b.PickupAddress,
            ReturnAddress = b.ReturnAddress,
            CustomerNote = b.CustomerNote,
            Status = b.Status,
            RestrictionReason = restriction.Message(),
            RestrictionCode = restriction == BookingRestriction.None ? null : restriction.ToString(),
            CanCancelForRestriction = b.BeforeHandover() && restriction.AllowsFullRefund(),
            IsCustomerRestricted = customer?.Status != "Active" && b.Status is "InProgress" or "Returning",
            CanCheckInNow = checkInUnavailableReason is null,
            CheckInOpensAt = b.StartDate.AddHours(-EarlyCheckInHours),
            CheckInUnavailableReason = checkInUnavailableReason,
            RiskScore = risk.Score,
            RiskLevel = risk.Level,
            RiskFactors = risk.Factors,
            CancelReason = b.CancelReason,
            CancellationPolicyTier = b.CancellationPolicyTier,
            CancellationRefundAmount = b.CancellationRefundAmount,
            CancellationForfeitedAmount = b.CancellationForfeitedAmount,
            CancellationOwnerCompensation = b.CancellationOwnerCompensation,
            CancellationPlatformFee = b.CancellationPlatformFee,
            SecurityDepositAmount = b.SecurityDepositAmount,
            PromotionId = b.PromotionId,
            PromotionCode = b.PromotionCode,
            PromotionDiscount = b.PromotionDiscount,
            HasLatePickupRisk = hasLatePickupRisk,
            LatePickupAcceptedAt = b.LatePickupAcceptedAt,
            LatePickupCompensatedAt = b.LatePickupCompensatedAt,
            LatePickupCompensationHours = b.LatePickupCompensationHours,
            LatePickupCompensationAmount = b.LatePickupCompensationAmount,
            DeliveryDistanceKm = b.DeliveryDistanceKm,
            DeliveryFee = b.DeliveryFee,
            CreatedAt = b.CreatedAt,
            UpdatedAt = b.UpdatedAt,
            StatusHistory = history,
            PricingDetails = pricingDetails.Select(detail => new BookingPricingDetailResponse
            {
                RentalDate = detail.RentalDate,
                BasePrice = detail.BasePrice,
                DateAdjustment = detail.DateAdjustment,
                DemandRate = detail.DemandRate,
                DemandAdjustment = detail.DemandAdjustment,
                IdleDays = detail.IdleDays,
                IdleAdjustment = detail.IdleAdjustment,
                TotalAdjustment = detail.TotalAdjustment,
                FinalMultiplier = detail.FinalMultiplier,
                FinalDailyPrice = detail.FinalDailyPrice,
                AppliedRuleNames = JsonSerializer.Deserialize<List<string>>(detail.AppliedRuleNames) ?? [],
            }).ToList(),
            SurchargeTerms = surchargeTerms.Select(term => new BookingSurchargeTermResponse
            {
                Id = term.Id,
                FeeType = term.FeeType,
                Name = term.Name,
                Description = term.Description,
                CalculationMethod = term.CalculationMethod,
                UnitPrice = term.UnitPrice,
                IncludedKm = term.IncludedKm,
                AllowanceScope = term.AllowanceScope,
                LateGraceHours = term.LateGraceHours,
                LateDayThresholdHours = term.LateDayThresholdHours,
                LateDailyRate = term.LateDailyRate,
                MaxAmount = term.MaxAmount,
                CreatedAt = term.CreatedAt,
                VehicleSurchargePolicyId = term.VehicleSurchargePolicyId,
            }).ToList(),
        };
    }

    private async Task InvalidatePricingForBookingAsync(Booking booking, CancellationToken cancellationToken)
    {
        var vehicle = await _repo.GetVehicleByIdAsync(booking.VehicleId, cancellationToken);
        if (vehicle is null) return;
        await _dynamicPricingService.InvalidateAsync(
            booking.VehicleId,
            vehicle.AreaId,
            vehicle.VehicleType,
            booking.StartDate,
            booking.EndDate,
            cancellationToken);
    }
}
