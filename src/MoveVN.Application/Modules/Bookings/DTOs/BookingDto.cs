namespace MoveVN.Application.Modules.Bookings.DTOs;

public class CreateBookingRequest
{
    // Set only by trusted server workflows after explicit customer confirmation.
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? ExpectedTotal { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public decimal? ExpectedDeposit { get; set; }
    // Trusted assistant workflow: customer explicitly chose pickup at the
    // vehicle. A public JSON request cannot turn arbitrary delivery into free pickup.
    [System.Text.Json.Serialization.JsonIgnore]
    public bool PickupAtVehicle { get; set; }
    public string? QuoteId { get; set; }
    public long VehicleId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string PickupAddress { get; set; } = string.Empty;
    public string? ReturnAddress { get; set; }
    public decimal? PickupLatitude { get; set; }
    public decimal? PickupLongitude { get; set; }
    public decimal? ReturnLatitude { get; set; }
    public decimal? ReturnLongitude { get; set; }
    public string? CustomerNote { get; set; }
    public string? PromotionCode { get; set; }
    public long? VoucherClaimId { get; set; }
}

public sealed record BookingVehicleDetails(
    short Year,
    string? VariantName,
    string? LicensePlate,
    bool IsPublicListing,
    IReadOnlyList<string> ImageUrls);

public class BookingResponse
{
    public decimal ExternalPendingSurchargeAmount { get; set; }
    public decimal ExternalPaidSurchargeAmount { get; set; }
    public decimal OutstandingSurchargeAmount { get; set; }
    /// <summary>Phương thức đã thanh toán cọc: "PayOS" | "Wallet"; null nếu chưa có giao dịch cọc hoàn tất.</summary>
    public string? DepositPaymentMethod { get; set; }
    public long Id { get; set; }
    public string BookingCode { get; set; } = string.Empty;
    public long CustomerId { get; set; }
    public string? CustomerName { get; set; }
    public long VehicleId { get; set; }
    public string? VehicleName { get; set; }
    public string? VehicleType { get; set; }
    public string? VehicleImage { get; set; }
    public string? VehicleLicensePlate { get; set; }
    public BookingVehicleDetails? VehicleDetails { get; set; }
    public long OwnerId { get; set; }
    public string? OwnerName { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int TotalDays { get; set; }
    public decimal BasePrice { get; set; }
    public decimal DiscountPercent { get; set; }
    public decimal DiscountAmount { get; set; }
    public decimal PlatformFee { get; set; }
    public string? PlatformFeeType { get; set; }
    public decimal? PlatformFeeValue { get; set; }
    public decimal DepositAmount { get; set; }
    public decimal TotalAmount { get; set; }
    /// <summary>Tổng tiền đã thu thực tế đang giữ trong escrow (cọc + phần còn lại + cọc bổ sung).</summary>
    public decimal PaidAmount { get; set; }
    /// <summary>Số tiền thuê còn phải thu = TotalAmount - PaidAmount (không âm).</summary>
    public decimal RemainingAmount { get; set; }
    /// <summary>Khách còn có thể thanh toán nốt phần còn lại trực tuyến hay không.</summary>
    public bool CanPayRemaining { get; set; }
    public decimal EscrowAmount { get; set; }
    public string EscrowStatus { get; set; } = "None";
    public DateTime? EscrowHeldAt { get; set; }
    public DateTime? EscrowSettledAt { get; set; }
    public DateTime? PaymentDueAt { get; set; }
    public DateTime? CustomerReportedReturnAt { get; set; }
    public DateTime? ReturnedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    /// <summary>First recorded InProgress confirmation, not a separately declared physical handover time.</summary>
    public DateTime? PickupConfirmedAt { get; set; }
    public bool PickupAutomaticallyConfirmed { get; set; }
    /// <summary>Return time declared on the latest checkout report; distinct from ReturnedAt.</summary>
    public DateTime? ActualReturnAt { get; set; }
    /// <summary>Net verified booking payments, excluding security deposits and surcharges.</summary>
    public decimal? VerifiedRentalPaidAmount { get; set; }
    /// <summary>Direct rental receipts explicitly recorded by the owner; null means not reconciled.</summary>
    public decimal? DirectRentalReceivedAmount { get; set; }
    public string PickupAddress { get; set; } = string.Empty;
    public string? ReturnAddress { get; set; }
    public string? CustomerNote { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? RestrictionReason { get; set; }
    public string? RestrictionCode { get; set; }
    public bool CanCancelForRestriction { get; set; }
    public bool IsCustomerRestricted { get; set; }
    public bool CanCheckInNow { get; set; }
    public DateTime CheckInOpensAt { get; set; }
    public string? CheckInUnavailableReason { get; set; }
    public decimal? RiskScore { get; set; }
    public string? RiskLevel { get; set; }
    public List<string> RiskFactors { get; set; } = new();
    public string? CancelReason { get; set; }
    public string? CancellationPolicyTier { get; set; }
    public decimal CancellationRefundAmount { get; set; }
    public decimal CancellationForfeitedAmount { get; set; }
    public decimal CancellationOwnerCompensation { get; set; }
    public decimal CancellationPlatformFee { get; set; }
    public decimal SecurityDepositAmount { get; set; }
    public long? PromotionId { get; set; }
    public string? PromotionCode { get; set; }
    public decimal PromotionDiscount { get; set; }
    public bool HasLatePickupRisk { get; set; }
    /// <summary>Khách đã chấp nhận chờ nếu chuyến trước trả muộn; hệ thống sẽ tự bù giờ thuê.</summary>
    public DateTime? LatePickupAcceptedAt { get; set; }
    public DateTime? LatePickupCompensatedAt { get; set; }
    public decimal LatePickupCompensationHours { get; set; }
    public decimal LatePickupCompensationAmount { get; set; }
    public decimal? DeliveryDistanceKm { get; set; }
    public decimal DeliveryFee { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<BookingStatusHistoryDto> StatusHistory { get; set; } = new();
    public List<BookingPricingDetailResponse> PricingDetails { get; set; } = [];
    public List<BookingSurchargeTermResponse> SurchargeTerms { get; set; } = [];
}

public class BookingSurchargeTermResponse
{
    public long Id { get; set; }
    public string FeeType { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string CalculationMethod { get; set; } = string.Empty;
    public decimal UnitPrice { get; set; }
    public int? IncludedKm { get; set; }
    public string? AllowanceScope { get; set; }
    public decimal? LateGraceHours { get; set; }
    public decimal? LateDayThresholdHours { get; set; }
    public decimal? LateDailyRate { get; set; }
    public decimal? MaxAmount { get; set; }
    public DateTime CreatedAt { get; set; }
    public long? VehicleSurchargePolicyId { get; set; }
}

public class BookingPricingDetailResponse
{
    public DateOnly RentalDate { get; set; }
    public decimal BasePrice { get; set; }
    public decimal DateAdjustment { get; set; }
    public decimal DemandRate { get; set; }
    public decimal DemandAdjustment { get; set; }
    public int IdleDays { get; set; }
    public decimal IdleAdjustment { get; set; }
    public decimal TotalAdjustment { get; set; }
    public decimal FinalMultiplier { get; set; }
    public decimal FinalDailyPrice { get; set; }
    public List<string> AppliedRuleNames { get; set; } = [];
}

public class BookingStatusHistoryDto
{
    public string? FromStatus { get; set; }
    public string ToStatus { get; set; } = string.Empty;
    public long? ChangedBy { get; set; }
    public string? Note { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class ApproveBookingRequest
{
    public bool Approve { get; set; }
    public string? Reason { get; set; }
}

public class RejectBookingRequest
{
    public string Reason { get; set; } = string.Empty;
}

public class BookingListRequest
{
    public string? FinancialStatus { get; set; }
    public string? Status { get; set; }
    public string? Keyword { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public DateTimeOffset? FromAt { get; set; }
    public DateTimeOffset? ToAt { get; set; }
    public string? DateBasis { get; set; }
    public string? VehicleType { get; set; }
    /// <summary>Paid, Partial or Unpaid, compared with the required booking deposit.</summary>
    public string? DepositStatus { get; set; }
    public string? Stage { get; set; }
    public string? Queue { get; set; }
    public string? SortBy { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
}

public sealed record OwnerFinancialAlerts(int HeldBookings, int OutstandingSurchargeBookings, int PendingWithdrawals);

public class CancelBookingRequest
{
    public decimal? ExpectedRefundAmount { get; set; }
    public decimal? ExpectedForfeitedAmount { get; set; }
    public string? Reason { get; set; }
}

public class ResolveRestrictedBookingRequest
{
    public string Reason { get; set; } = string.Empty;
    public bool CustomerFault { get; set; }
}

public class StaffConfirmCheckoutRequest
{
    public int ExpectedVersion { get; set; }
    public string Reason { get; set; } = string.Empty;
}

public class StaffCheckInRequest
{
    public string Reason { get; set; } = string.Empty;
}

public class BookingCancellationQuote
{
    public long BookingId { get; set; }
    public bool CanCancel { get; set; }
    public bool HasPaidDeposit { get; set; }
    public decimal PaidDepositAmount { get; set; }
    public int RefundPercent { get; set; }
    public decimal RefundAmount { get; set; }
    public decimal ForfeitedAmount { get; set; }
    public double HoursBeforePickup { get; set; }
    public string PolicyMessage { get; set; } = string.Empty;
}
