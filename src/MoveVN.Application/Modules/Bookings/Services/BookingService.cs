using System.Text.Json;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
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
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using Microsoft.Extensions.Logging;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Application.Modules.Bookings.Services;

public class BookingService : IBookingService
{
    private static readonly TimeSpan DepositPaymentWindow = TimeSpan.FromHours(2);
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

    private static readonly (int MinDays, int MaxDays, decimal DiscountPercent)[] RentalDiscountTiers =
    {
        (3, 3, 5m),
        (5, 6, 10m),
        (7, 29, 15m),
        (30, int.MaxValue, 25m),
    };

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
        IAuditLogRepository auditLogRepository)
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
    }

    public async Task<BookingResponse> CreateAsync(CreateBookingRequest request, long customerId, CancellationToken cancellationToken = default)
    {
        // Use the same Vietnam wall-time interpretation as search and the calendar.
        request.StartDate = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.InputToUtc(request.StartDate);
        request.EndDate = MoveVN.Application.Common.Helpers.RentalAvailabilityRules.InputToUtc(request.EndDate);

        if (request.StartDate.Date < DateTime.UtcNow.Date)
            throw new ValidationException(new[] { "Ngày nhận xe không được ở quá khứ." });

        if (request.EndDate <= request.StartDate)
            throw new ValidationException(new[] { "Ngày trả phải sau ngày nhận." });

        var vehicle = await _repo.GetVehicleByIdAsync(request.VehicleId, cancellationToken)
            ?? throw new NotFoundException("Xe không tồn tại.");

        if (vehicle.Status != "Approved")
            throw new ValidationException(new[] { "Xe không có sẵn để đặt." });

        var profile = await _repo.GetCustomerProfileByUserIdAsync(customerId, cancellationToken);
        if (profile?.NationalIdVerified != true)
            throw new ValidationException(new[] { "Bạn cần xác thực CCCD trước khi đặt xe." });

        if (profile.DriverLicenseVerified != true)
            throw new ValidationException(new[] { "Bạn cần xác thực giấy phép lái xe trước khi đặt xe." });

        var customerLicense = await _customerLicenseRepo.GetByUserIdAndVehicleTypeAsync(customerId, vehicle.VehicleType, cancellationToken);
        if (customerLicense is null)
            throw new ValidationException(new[] { "Bạn chưa xác thực giấy phép lái xe cho loại xe này." });

        if (vehicle.VariantId.HasValue)
        {
            var variant = await _repo.GetVariantByIdAsync(vehicle.VariantId.Value, cancellationToken);
            if (variant?.RequiredLicenseClassId is not null)
            {
                var compatible = await _repo.IsLicenseClassCompatibleAsync(customerLicense.LicenseClass!, variant.RequiredLicenseClassId.Value, cancellationToken);
                if (!compatible)
                    throw new ValidationException(new[] { "Hạng bằng lái của bạn không phù hợp với loại xe này." });
            }
        }

        var (deliveryDistanceKm, deliveryFee) = await ResolveDeliveryAsync(vehicle, request, cancellationToken);

        // Redis lock to prevent double booking race condition
        var @lock = await _redisLockService.AcquireLockAsync(
            $"booking:create:{request.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (@lock is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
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
        var feeRule = await _catalogRepository.GetActivePlatformFeeRuleAsync(vehicle.OwnerId, DateTime.UtcNow, cancellationToken);
        var platformFeeType = feeRule?.FeeType ?? "Percent";
        var platformFeeValue = feeRule?.FeeValue
            ?? await _systemConfigService.GetDecimalAsync(SystemConfigKeys.PlatformFeePercent, 10m, cancellationToken);
        var platformFee = CalculatePlatformFee(totalAmount, platformFeeType, platformFeeValue, feeRule?.MinFee, feeRule?.MaxFee);
        var effectiveDepositPercent = Math.Clamp(Math.Max(20m, vehicle.DepositPercent), 0m, 100m);
        var depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);

        long? promoId = null;
        string? promoCode = null;
        decimal promoDiscount = 0;
        if (!string.IsNullOrWhiteSpace(request.PromotionCode))
        {
            var promoCodeTrimmed = request.PromotionCode.Trim().ToUpperInvariant();
            var promo = await _promoRepo.GetByCodeAsync(promoCodeTrimmed, cancellationToken);
            if (promo is null)
                throw new ValidationException(["Mã khuyến mãi không tồn tại."]);
            if (!promo.IsActive)
                throw new ValidationException(["Mã khuyến mãi đã bị vô hiệu hóa."]);
            if (promo.StartAt > DateTime.UtcNow)
                throw new ValidationException(["Mã khuyến mãi chưa đến hạn sử dụng."]);
            if (promo.EndAt.HasValue && promo.EndAt.Value < DateTime.UtcNow)
                throw new ValidationException(["Mã khuyến mãi đã hết hạn."]);
            if (promo.UsageCount >= promo.MaxUsageCount)
                throw new ValidationException(["Mã khuyến mãi đã hết lượt sử dụng."]);
            if (promo.MinOrderAmount.HasValue && totalAmount < promo.MinOrderAmount.Value)
                throw new ValidationException([$"Đơn hàng tối thiểu {promo.MinOrderAmount.Value:N0}đ để sử dụng mã này."]);

            if (promo.VehicleType != "All")
            {
                if (promo.VehicleType == "Motorbike" && vehicle.VehicleType != "Motorbike")
                    throw new ValidationException(["Mã này chỉ áp dụng cho xe máy."]);
                if (promo.VehicleType == "Car" && vehicle.VehicleType != "Car")
                    throw new ValidationException(["Mã này chỉ áp dụng cho ô tô."]);
            }

            if (promo.WhoBears == "Owner" && promo.OwnerId.HasValue && vehicle.OwnerId != promo.OwnerId.Value)
                throw new ValidationException(["Mã này không áp dụng cho xe này."]);

            promoDiscount = promo.DiscountType == "Fixed"
                ? promo.DiscountValue
                : Math.Round(totalAmount * promo.DiscountValue / 100m, 0);
            if (promo.MaxDiscountAmount.HasValue && promoDiscount > promo.MaxDiscountAmount.Value)
                promoDiscount = promo.MaxDiscountAmount.Value;
            promoDiscount = Math.Min(promoDiscount, totalAmount);

            promoId = promo.Id;
            promoCode = promo.Code;
            totalAmount -= promoDiscount;
            depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);

            promo.UsageCount++;
            _promoRepo.Update(promo);
        }

        // Phi giao xe tan noi (neu co) cong vao tong sau khi tru khuyen mai.
        if (deliveryFee > 0m)
        {
            totalAmount += deliveryFee;
            depositAmount = Math.Round(totalAmount * effectiveDepositPercent / 100, 0);
        }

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

        await _repo.AddAsync(booking, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        await SnapshotSurchargeTermsAsync(booking, vehicle, cancellationToken);

        await _dynamicPricingService.InvalidateAsync(
            booking.VehicleId,
            vehicle.AreaId,
            vehicle.VehicleType,
            booking.StartDate,
            booking.EndDate,
            cancellationToken);

        await _repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = null,
            ToStatus = "Pending",
            ChangedBy = customerId,
            Note = "Customer tạo booking",
        }, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        if (promoId.HasValue)
        {
            decimal systemPaid = 0;
            decimal ownerPaid = 0;
            var promo2 = await _promoRepo.GetByIdAsync(promoId.Value, cancellationToken);
            if (promo2 is not null)
            {
                switch (promo2.WhoBears)
                {
                    case "System": systemPaid = promoDiscount; break;
                    case "Owner": ownerPaid = promoDiscount; break;
                    case "Shared":
                        var ownerPct = promo2.OwnerBearsPercent ?? 50m;
                        ownerPaid = Math.Round(promoDiscount * ownerPct / 100m, 0);
                        systemPaid = promoDiscount - ownerPaid;
                        break;
                }
            }
            await _promoRepo.AddUsageAsync(new PromotionUsage
            {
                PromotionId = promoId.Value,
                BookingId = booking.Id,
                UserId = customerId,
                DiscountAmount = promoDiscount,
                SystemPaidAmount = systemPaid,
                OwnerPaidAmount = ownerPaid,
            }, cancellationToken);
            await _promoRepo.SaveChangesAsync(cancellationToken);
        }

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Booking moi can xu ly",
                $"{booking.BookingCode}: Khach hang vua gui yeu cau dat xe.",
                "owner",
                $"/owner/bookings/{booking.Id}",
                "BookingCreated",
                cancellationToken);

            return await MapAsync(booking, cancellationToken);
        }
        finally
        {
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
            $"booking:approve:{booking.VehicleId}",
            TimeSpan.FromSeconds(30),
            cancellationToken);

        if (lockHandle is null)
            throw new AppException(ErrorCode.REDIS_LOCK_FAILED);

        try
        {
            var hasOverlap = await _repo.HasOverlapAsync(
                booking.VehicleId,
                booking.StartDate,
                booking.EndDate,
                booking.Id,
                cancellationToken);
            if (hasOverlap)
                throw new ValidationException(new[] { "Xe da co nguoi dat trong khoang thoi gian nay, khong the duyet." });

            var oldStatus = booking.Status;
            booking.Status = "Approved";
            booking.PaymentDueAt = new[] { DateTime.UtcNow.Add(DepositPaymentWindow), booking.StartDate }.Min();
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Approved",
                ChangedBy = ownerId,
            }, cancellationToken);

            await _repo.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(lockHandle, cancellationToken);
        }

        try
        {
            var customer = await _userRepo.GetByIdAsync(booking.CustomerId, cancellationToken);
            var vehicle = await _repo.GetVehicleByIdAsync(booking.VehicleId, cancellationToken);
            if (customer is not null && vehicle is not null)
            {
                var vehicleName = $"{vehicle.BrandId} {vehicle.Year}";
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
            "Booking da duoc duyet",
            booking.DepositAmount > 0
                ? $"{booking.BookingCode} da duoc chu xe duyet. Vui long xac nhan tien coc."
                : $"{booking.BookingCode} da duoc chu xe duyet.",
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
        booking.Status = "Rejected";
        booking.CancelReason = request.Reason;
        booking.CancelledAt = DateTime.UtcNow;
        booking.UpdatedAt = DateTime.UtcNow;
        _repo.Update(booking);

        await _repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = oldStatus,
            ToStatus = "Rejected",
            ChangedBy = ownerId,
            Note = request.Reason,
        }, cancellationToken);

        await _repo.SaveChangesAsync(cancellationToken);
        await InvalidatePricingForBookingAsync(booking, cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Booking da bi tu choi",
            $"{booking.BookingCode} da bi chu xe tu choi. Ly do: {request.Reason.Trim()}",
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

        var paidDeposit = await _walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
        return _walletService.BuildCancellationQuote(booking, paidDeposit, DateTime.UtcNow);
    }

    public async Task<BookingResponse> CancelByCustomerAsync(
        long bookingId,
        long customerId,
        CancelBookingRequest request,
        CancellationToken cancellationToken = default)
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

            if (booking.CustomerId != customerId)
                throw new ValidationException(["Bạn không có quyền hủy booking này."]);

            var now = DateTime.UtcNow;
            var paidDeposit = await _walletService.GetPaidDepositAmountAsync(booking.Id, cancellationToken);
            var quote = _walletService.BuildCancellationQuote(booking, paidDeposit, now);
            if (!quote.CanCancel)
                throw new ValidationException([quote.PolicyMessage]);
            if (request.ExpectedRefundAmount.HasValue && (request.ExpectedRefundAmount != quote.RefundAmount || request.ExpectedForfeitedAmount != quote.ForfeitedAmount))
                throw new ValidationException(["Điều kiện hoàn tiền đã thay đổi. Vui lòng xác nhận lại."]);

            var previousStatus = booking.Status;
            var reason = string.IsNullOrWhiteSpace(request.Reason)
                ? "Khách hàng chủ động hủy booking."
                : request.Reason.Trim();

            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                await _walletService.ApplyCancellationWalletSettlementAsync(booking, quote, now, ct);

                await _contractService.CancelLiveForBookingAsync(booking.Id, reason, customerId, ct);

                booking.Status = "Cancelled";
                booking.CancelledBy = customerId;
                booking.CancelReason = reason;
                booking.CancelledAt = now;
                booking.UpdatedAt = now;
                booking.CancellationSource = "Customer";
                if (!quote.HasPaidDeposit)
                    booking.CancellationPolicyTier = "UnpaidFree";
                _repo.Update(booking);

                var trustScore = await _repo.GetTrustScoreByUserIdAsync(customerId, ct);
                if (trustScore is not null)
                    trustScore.CancellationCount += 1;

                await _repo.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = previousStatus,
                    ToStatus = "Cancelled",
                    ChangedBy = customerId,
                    Note = $"{reason} {quote.PolicyMessage} Hoàn cọc: {quote.RefundAmount:N0}đ; khấu trừ: {quote.ForfeitedAmount:N0}đ.",
                    CreatedAt = now,
                }, ct);

                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);
            await InvalidatePricingForBookingAsync(booking, cancellationToken);

            await NotifyUserAsync(
                booking.OwnerId,
                booking,
                "Khách hàng đã hủy booking",
                $"{booking.BookingCode}: Khách đã hủy. Tiền cọc giữ lại: {quote.ForfeitedAmount:N0}đ.",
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

                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);
            await InvalidatePricingForBookingAsync(booking, cancellationToken);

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

    public async Task<BookingResponse> CompleteAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền xác nhận hoàn tất booking này." });

        if (booking.Status != "InProgress")
            throw new ValidationException(new[] { "Chỉ có thể hoàn tất booking đang trong chuyến đi." });

        if (DateTime.UtcNow < booking.StartDate)
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể hoàn tất booking." });

        if (!await _repo.HasInspectionReportAsync(booking.Id, "CheckOut", cancellationToken))
            throw new ValidationException(new[] { "Cần có biên bản check-out đã được lập trước khi hoàn tất booking." });

        var oldStatus = booking.Status;
        await _disputeRepository.ExecuteInTransactionAsync(async ct =>
        {
            booking.Status = "Completed";
            booking.UpdatedAt = DateTime.UtcNow;
            _repo.Update(booking);

            await _repo.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = oldStatus,
                ToStatus = "Completed",
                ChangedBy = customerId,
                Note = "Khách hàng xác nhận đã hoàn tất chuyến đi",
            }, ct);

            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);
        return await MapAsync(booking, cancellationToken);
    }

    public async Task<BookingResponse> OwnerCompleteAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Ban khong co quyen hoan thanh booking nay." });

        if (booking.Status != "InProgress" && booking.Status != "Completed")
            throw new ValidationException(new[] { "Chi co the hoan thanh booking dang trong chuyen hoac da duoc xac nhan." });

        if (await _disputeRepository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
            throw new ValidationException(new[] { "Booking đang có tranh chấp. Khoản tiền cọc được giữ đến khi tranh chấp kết thúc." });

        var disputePayout = await _disputeRepository.GetCompletedPlatformSettlementForBookingAsync(booking.Id, cancellationToken);
        var refundedDeposit = await _disputeRepository.GetCompletedDepositRefundForBookingAsync(booking.Id, cancellationToken);
        var checkOut = await _disputeRepository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken);
        if (checkOut is null)
            throw new ValidationException(new[] { "Cần có biên bản check-out trước khi quyết toán booking." });

        if (DateTime.UtcNow < booking.StartDate)
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể hoàn tất và giải ngân tiền cọc." });

        if (DateTime.UtcNow < checkOut.CreatedAt.AddHours(48))
        {
            throw new ValidationException(new[] { "Khoản tiền đang được giữ trong 48 giờ sau check-out để khách có thể mở tranh chấp." });
        }

        var lateReturnFee = await CalculateLateReturnFeeAsync(booking.Id, cancellationToken);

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

            await _walletService.ReleaseCompletedEscrowAsync(booking, disputePayout, refundedDeposit, DateTime.UtcNow, ct, lateReturnFee);
            await _contractService.CompleteLiveForBookingAsync(bookingId, ownerId, ct);
            await _repo.SaveChangesAsync(ct);
        }, cancellationToken);

        await NotifyUserAsync(
            booking.CustomerId,
            booking,
            "Chuyen di da hoan thanh",
            $"{booking.BookingCode}: Chu xe da xac nhan hoan thanh chuyen di.",
            "customer",
            $"/booking/{booking.Id}",
            "BookingCompleted",
            cancellationToken);

        await NotifyUserAsync(
            booking.OwnerId,
            booking,
            "Hoan thanh booking thanh cong",
            $"{booking.BookingCode}: Ban da xac nhan hoan thanh chuyen di. Tien trong escrow da duoc quyet toan.",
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

            var disputePayout = await _disputeRepository.GetCompletedPlatformSettlementForBookingAsync(booking.Id, cancellationToken);
            var refundedDeposit = await _disputeRepository.GetCompletedDepositRefundForBookingAsync(booking.Id, cancellationToken);
            var checkOut = await _disputeRepository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken);
            if (checkOut is null || now < checkOut.CreatedAt.AddHours(48))
            {
                continue;
            }

            var lateReturnFee = await CalculateLateReturnFeeAsync(booking.Id, cancellationToken);

            await _disputeRepository.ExecuteInTransactionAsync(async ct =>
            {
                await _walletService.ReleaseCompletedEscrowAsync(booking, disputePayout, refundedDeposit, now, ct, lateReturnFee);
                await _contractService.CompleteLiveForBookingAsync(booking.Id, null, ct);
                await _repo.SaveChangesAsync(ct);
            }, cancellationToken);

            releasedCount++;
            _logger.LogInformation("Auto-released escrow for booking {BookingId} ({BookingCode}).", booking.Id, booking.BookingCode);
        }

        if (releasedCount > 0)
            _logger.LogInformation("Auto-released escrow for {Count} completed booking(s).", releasedCount);
        return releasedCount;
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

        if (await _repo.HasInspectionReportAsync(bookingId, "CheckIn", cancellationToken))
            throw new ValidationException(new[] { "Booking này đã có biên bản check-in." });

        if (request.Images.Count == 0)
            throw new ValidationException(new[] { "Cần tải lên ít nhất 1 ảnh check-in." });

        if (request.Images.Count > 12)
            throw new ValidationException(new[] { "Chỉ được tải tối đa 12 ảnh check-in." });

        var uploadedUrls = new List<string>();
        foreach (var image in request.Images)
        {
            var upload = await _cloudinaryService.UploadAsync(
                image.Content,
                image.FileName,
                $"movevn/bookings/{bookingId}/check-in",
                cancellationToken);
            uploadedUrls.Add(upload.Url);
        }

        var report = new InspectionReport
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

        await _repo.AddInspectionReportAsync(report, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        foreach (var url in uploadedUrls)
        {
            await _repo.AddCheckInOutImageAsync(new CheckInOutImage
            {
                BookingId = bookingId,
                InspectionId = report.Id,
                ImageUrl = url,
                ImageType = "Before",
                UploadedBy = ownerId,
                CreatedAt = DateTime.UtcNow,
            }, cancellationToken);
        }

        await _repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = booking.Status,
            ToStatus = booking.Status,
            ChangedBy = ownerId,
            Note = "Owner tao bien ban check-in, cho khach xac nhan nhan xe.",
        }, cancellationToken);

        await AddInspectionAuditAsync("CreateCheckInReport", ownerId, "Owner", booking, report,
            booking.Status, false, cancellationToken, uploadedUrls);
        await _repo.SaveChangesAsync(cancellationToken);

        var images = await _repo.GetCheckInOutImagesAsync(bookingId, cancellationToken);
        return MapInspectionReport(report, images, isCustomerConfirmed: false);
    }

    public async Task<InspectionReportResponse> CreateCheckOutReportAsync(
        long bookingId,
        long ownerId,
        CreateInspectionReportRequest request,
        CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Ban khong co quyen tao bien ban cho booking nay." });

        if (booking.Status != "InProgress")
            throw new ValidationException(new[] { "Chi co the check-out booking dang trong chuyen." });

        if (DateTime.UtcNow < booking.StartDate)
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể lập biên bản check-out." });

        if (await _repo.HasInspectionReportAsync(bookingId, "CheckOut", cancellationToken))
            throw new ValidationException(new[] { "Booking nay da co bien ban check-out." });

        if (request.Images.Count == 0)
            throw new ValidationException(new[] { "Can tai len it nhat 1 anh check-out." });

        if (request.Images.Count > 12)
            throw new ValidationException(new[] { "Chi duoc tai toi da 12 anh check-out." });

        var uploadedUrls = new List<string>();
        foreach (var image in request.Images)
        {
            var upload = await _cloudinaryService.UploadAsync(
                image.Content,
                image.FileName,
                $"movevn/bookings/{bookingId}/check-out",
                cancellationToken);
            uploadedUrls.Add(upload.Url);
        }

        var report = new InspectionReport
        {
            BookingId = bookingId,
            Type = "CheckOut",
            StaffId = ownerId,
            OdometerKm = request.OdometerKm,
            FuelLevel = request.FuelLevel,
            DamageNoted = request.DamageNoted,
            DamageDescription = request.DamageDescription,
            CreatedAt = DateTime.UtcNow,
        };

        await _repo.AddInspectionReportAsync(report, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        foreach (var url in uploadedUrls)
        {
            await _repo.AddCheckInOutImageAsync(new CheckInOutImage
            {
                BookingId = bookingId,
                InspectionId = report.Id,
                ImageUrl = url,
                ImageType = "After",
                UploadedBy = ownerId,
                CreatedAt = DateTime.UtcNow,
            }, cancellationToken);
        }

        await _repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = booking.Status,
            ToStatus = booking.Status,
            ChangedBy = ownerId,
            Note = "Owner tao bien ban check-out, cho khach xac nhan tra xe.",
        }, cancellationToken);

        await AddInspectionAuditAsync("CreateCheckOutReport", ownerId, "Owner", booking, report,
            booking.Status, false, cancellationToken, uploadedUrls);
        await _repo.SaveChangesAsync(cancellationToken);

        await ApplyLateReturnSurchargeAsync(booking, report.CreatedAt, ownerId, cancellationToken);

        var images = await _repo.GetCheckInOutImagesAsync(bookingId, cancellationToken);
        return MapInspectionReport(report, images, isCustomerConfirmed: false);
    }

    private async Task ApplyLateReturnSurchargeAsync(
        Booking booking,
        DateTime actualReturnAt,
        long ownerId,
        CancellationToken cancellationToken = default)
    {
        var terms = await _repo.GetSurchargeTermsAsync(booking.Id, cancellationToken);
        var lateTerm = terms.FirstOrDefault(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase));
        if (lateTerm is null)
            return;

        var result = LateReturnSurchargeCalculator.Calculate(booking, actualReturnAt, lateTerm);
        if (result is null)
            return;

        var excessHours = Math.Max((actualReturnAt - booking.EndDate).TotalHours - (double)(lateTerm.LateGraceHours ?? 0m), 0d);

        var surcharge = new BookingSurcharge
        {
            BookingId = booking.Id,
            BookingSurchargeTermId = lateTerm.Id,
            FeeType = "LateReturn",
            Name = lateTerm.Name,
            Description = $"Khách trả xe trễ {excessHours:N1} giờ so với {booking.EndDate:HH:mm dd/MM/yyyy}.",
            CalculationMethod = result.CalculationMethod,
            UnitPrice = result.UnitPrice,
            Quantity = result.Quantity,
            Amount = result.Amount,
            MaxAmount = lateTerm.MaxAmount,
            Status = "Charged",
            CreatedBy = ownerId,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
            EvidenceNote = $"Biên bản check-out lúc {actualReturnAt:HH:mm dd/MM/yyyy}",
        };

        await _repo.AddSurchargeAsync(surcharge, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);
    }

    private async Task<decimal> CalculateLateReturnFeeAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var surcharges = await _repo.GetSurchargesAsync(bookingId, cancellationToken);
        return surcharges
            .Where(s => s.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase) && s.Status == "Charged")
            .Sum(s => s.Amount);
    }

    private async Task<(decimal? DistanceKm, decimal Fee)> ResolveDeliveryAsync(
        Vehicle vehicle,
        CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.PickupLatitude.HasValue || !request.PickupLongitude.HasValue)
            throw new ValidationException(new[] { "Vui lòng chọn địa chỉ nhận xe từ danh sách gợi ý để xác định khoảng cách giao xe." });

        if (!vehicle.Latitude.HasValue || !vehicle.Longitude.HasValue)
            return (null, 0m);

        var (freeRadiusKm, feePerKm, maxRadiusKm) = DeliveryPricing.EffectivePolicy(
            vehicle.DeliveryFreeRadiusKm,
            vehicle.DeliveryFeePerKm,
            vehicle.DeliveryMaxRadiusKm,
            await _systemConfigService.GetDecimalAsync(SystemConfigKeys.DeliveryFreeRadiusKm, 5m, cancellationToken),
            await _systemConfigService.GetDecimalAsync(SystemConfigKeys.DeliveryFeePerKm, 10000m, cancellationToken),
            await _systemConfigService.GetDecimalAsync(SystemConfigKeys.DeliveryMaxRadiusKm, 50m, cancellationToken));

        var rawKm = DeliveryPricing.HaversineKm(
            (double)vehicle.Latitude.Value,
            (double)vehicle.Longitude.Value,
            (double)request.PickupLatitude.Value,
            (double)request.PickupLongitude.Value);
        var quote = DeliveryPricing.Calculate(rawKm, freeRadiusKm, feePerKm, maxRadiusKm);

        if (quote.ExceedsMax)
            throw new ValidationException(new[] { $"Điểm nhận xe cách vị trí xe {quote.DistanceKm:N1} km, vượt quá phạm vi giao xe ({maxRadiusKm:N0} km). Vui lòng chọn địa điểm nhận gần hơn." });

        return (quote.DistanceKm, quote.Fee);
    }

    public async Task<BookingResponse> ConfirmCheckInAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền xác nhận check-in cho booking này." });

        if (booking.Status != "DepositPaid")
            throw new ValidationException(new[] { "Booking không ở trạng thái chờ xác nhận check-in." });

        var report = await _repo.GetInspectionReportAsync(bookingId, "CheckIn", cancellationToken);
        if (report is null)
            throw new ValidationException(new[] { "Chưa có biên bản check-in để xác nhận." });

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
        long actorId,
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
        Booking booking, InspectionReport report, long actorId, bool hasActiveContract,
        string? overrideReason, CancellationToken cancellationToken)
    {
        await EnsureCheckInAvailableAsync(booking, cancellationToken);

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
            Note = hasActiveContract
                ? "Khách hàng xác nhận biên bản check-in và nhận xe."
                : $"Nhân viên xác nhận check-in (không có hợp đồng hiệu lực). Lý do: {overrideReason}",
        }, cancellationToken);

        await AddInspectionAuditAsync("ConfirmCheckIn", actorId,
            overrideReason is null ? "Customer" : "Staff/Admin", booking, report,
            oldStatus, true, cancellationToken, hasActiveContract: hasActiveContract, overrideReason: overrideReason);
        await _repo.SaveChangesAsync(cancellationToken);
        return await MapAsync(booking, cancellationToken);
    }

    public async Task<BookingResponse> ConfirmCheckOutAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking khong ton tai.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Ban khong co quyen xac nhan check-out cho booking nay." });

        if (booking.Status != "InProgress")
            throw new ValidationException(new[] { "Booking khong o trang thai cho xac nhan check-out." });

        if (DateTime.UtcNow < booking.StartDate)
            throw new ValidationException(new[] { "Chưa đến ngày nhận xe, chưa thể xác nhận check-out." });

        var report = await _repo.GetInspectionReportAsync(bookingId, "CheckOut", cancellationToken);
        if (report is null)
            throw new ValidationException(new[] { "Chua co bien ban check-out de xac nhan." });

        var oldStatus = booking.Status;
        booking.Status = "Completed";
        booking.UpdatedAt = DateTime.UtcNow;
        _repo.Update(booking);

        await _repo.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = oldStatus,
            ToStatus = "Completed",
            ChangedBy = customerId,
            Note = "Khach hang xac nhan bien ban check-out va tra xe.",
        }, cancellationToken);

        await AddInspectionAuditAsync("ConfirmCheckOut", customerId, "Customer", booking, report,
            oldStatus, true, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);
        return await MapAsync(booking, cancellationToken);
    }

    private Task AddInspectionAuditAsync(
        string action,
        long actorId,
        string actorRole,
        Booking booking,
        InspectionReport report,
        string oldStatus,
        bool isCustomerConfirmed,
        CancellationToken cancellationToken,
        IReadOnlyCollection<string>? imageUrls = null,
        bool? hasActiveContract = null,
        string? overrideReason = null)
    {
        var occurredAt = DateTime.UtcNow;
        return _auditLogRepository.AddAsync(new AuditLog
        {
            ActorId = actorId,
            ActorRole = actorRole,
            Action = action,
            EntityType = nameof(Booking),
            EntityId = booking.Id,
            OldValue = JsonSerializer.Serialize(new
            {
                status = oldStatus,
                inspectionReportId = isCustomerConfirmed ? (long?)report.Id : null,
                isCustomerConfirmed = false,
            }),
            NewValue = JsonSerializer.Serialize(new
            {
                bookingCode = booking.BookingCode,
                status = booking.Status,
                inspectionReportId = report.Id,
                inspectionType = report.Type,
                odometerKm = report.OdometerKm,
                fuelLevel = report.FuelLevel,
                damageNoted = report.DamageNoted,
                damageDescription = report.DamageDescription,
                reportCreatedAt = report.CreatedAt,
                scheduledStartDate = booking.StartDate,
                performedBeforeScheduledPickup = report.Type == "CheckIn" && occurredAt < booking.StartDate,
                imageUrls,
                isCustomerConfirmed,
                hasActiveContract,
                overrideReason,
            }),
            CreatedAt = occurredAt,
        }, cancellationToken);
    }

    private const int EarlyCheckInHours = 2;

    private async Task<string?> GetCheckInUnavailableReasonAsync(Booking booking, CancellationToken ct)
    {
        if (booking.Status != "DepositPaid") return "Chỉ có thể check-in khi đơn thuê đã đặt cọc.";
        var now = DateTime.UtcNow;
        if (now >= booking.StartDate) return null;
        if (now < booking.StartDate.AddHours(-EarlyCheckInHours))
            return "Chưa đến giờ nhận xe. Chỉ có thể check-in sớm tối đa 2 giờ nếu xe trống.";

        // A rental that has passed its scheduled return time still holds the
        // vehicle until checkout is confirmed.
        var activeRentals = await _repo.FindAsync(
            b => b.VehicleId == booking.VehicleId && b.Id != booking.Id && b.Status == "InProgress", ct);
        if (activeRentals.Count > 0 || await _repo.HasOverlapAsync(booking.VehicleId, now, booking.StartDate, booking.Id, ct))
            return "Xe chưa trống hoặc đang bị khóa lịch trong khoảng nhận sớm. Vui lòng chờ đến giờ nhận xe hoặc liên hệ chủ xe.";
        return null;
    }

    private async Task EnsureCheckInAvailableAsync(Booking booking, CancellationToken ct)
    {
        var reason = await GetCheckInUnavailableReasonAsync(booking, ct);
        if (reason is not null) throw new ValidationException([reason]);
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

        return reports
            .Select(report =>
            {
                var isCustomerConfirmed = report.Type == "CheckIn"
                    ? booking.Status is "InProgress" or "Completed"
                    : booking.Status == "Completed";
                return MapInspectionReport(report, images, isCustomerConfirmed);
            })
            .ToList();
    }

    private async Task NotifyUserAsync(
        long userId,
        Booking booking,
        string title,
        string body,
        string roleTarget,
        string targetPath,
        string action,
        CancellationToken cancellationToken)
    {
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
            DeduplicationKey = $"booking:{booking.Id}:{action}:{userId}"
        }, cancellationToken);
    }

    public static decimal GetDiscountPercent(int totalDays)
    {
        foreach (var tier in RentalDiscountTiers.OrderByDescending(t => t.MinDays))
        {
            if (totalDays >= tier.MinDays && totalDays <= tier.MaxDays)
                return tier.DiscountPercent;
        }
        return 0;
    }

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

    private static InspectionReportResponse MapInspectionReport(
        InspectionReport report,
        IReadOnlyCollection<CheckInOutImage> images,
        bool isCustomerConfirmed)
    {
        return new InspectionReportResponse
        {
            Id = report.Id,
            BookingId = report.BookingId,
            Type = report.Type,
            CreatedByUserId = report.StaffId,
            OdometerKm = report.OdometerKm,
            FuelLevel = report.FuelLevel,
            DamageNoted = report.DamageNoted,
            DamageDescription = report.DamageDescription,
            ReportPdfUrl = report.ReportPdfUrl,
            CustomerSignatureUrl = report.CustomerSignatureUrl,
            IsCustomerConfirmed = isCustomerConfirmed,
            CreatedAt = report.CreatedAt,
            Images = images
                .Where(image => image.InspectionId == report.Id)
                .Select(image => new CheckInOutImageResponse
                {
                    Id = image.Id,
                    BookingId = image.BookingId,
                    InspectionId = image.InspectionId,
                    ImageUrl = image.ImageUrl,
                    ImageType = image.ImageType,
                    UploadedBy = image.UploadedBy,
                    CreatedAt = image.CreatedAt,
                })
                .ToList(),
        };
    }

    private async Task<BookingResponse> MapAsync(Booking b, CancellationToken cancellationToken)
    {
        var checkInUnavailableReason = await GetCheckInUnavailableReasonAsync(b, cancellationToken);
        var history = await _repo.GetStatusHistoryAsync(b.Id, cancellationToken);
        var pricingDetails = await _repo.GetPricingDetailsAsync(b.Id, cancellationToken);
        var surchargeTerms = await _repo.GetSurchargeTermsAsync(b.Id, cancellationToken);
        var vehicle = await _repo.GetVehicleByIdAsync(b.VehicleId, cancellationToken);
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

        return new BookingResponse
        {
            Id = b.Id,
            BookingCode = b.BookingCode,
            CustomerId = b.CustomerId,
            VehicleId = b.VehicleId,
            VehicleName = vehicle is null ? null : $"{vehicle.BrandId} {vehicle.Year}",
            OwnerId = b.OwnerId,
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
            TotalAmount = b.TotalAmount,
            EscrowAmount = b.EscrowAmount,
            EscrowStatus = b.EscrowStatus,
            EscrowHeldAt = b.EscrowHeldAt,
            EscrowSettledAt = b.EscrowSettledAt,
            PaymentDueAt = b.PaymentDueAt,
            PickupAddress = b.PickupAddress,
            ReturnAddress = b.ReturnAddress,
            CustomerNote = b.CustomerNote,
            Status = b.Status,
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
