using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Contracts.DTOs;

public class ContractContentDto
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public string ContractNumber { get; set; } = string.Empty;
    public string VerificationCode { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string SignMethod { get; set; } = string.Empty;
    public long OwnerId { get; set; }
    public string OwnerSignStatus { get; set; } = string.Empty;
    public DateTime? OwnerSignedAt { get; set; }
    public long CustomerId { get; set; }
    public string CustomerSignStatus { get; set; } = string.Empty;
    public DateTime? CustomerSignedAt { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
    public long? CancelledBy { get; set; }
    public string? CancelReason { get; set; }
    public DateTime? CancelledAt { get; set; }
    public long? CompletedBy { get; set; }
    public DateTime? CompletedAt { get; set; }
    public ContractSnapshot? Data { get; set; }
}

public class ContractSnapshotSource
{
    public Booking? Booking { get; set; }
    public Vehicle? Vehicle { get; set; }
    public User? Owner { get; set; }
    public User? Customer { get; set; }
    public CustomerProfile? CustomerProfile { get; set; }
    public CustomerProfile? OwnerProfile { get; set; }
    public CustomerDriverLicense? CustomerLicense { get; set; }
    public List<BookingSurchargeTerm> SurchargeTerms { get; set; } = [];
    public List<BookingPricingDetail> PricingDetails { get; set; } = [];
}

public class ContractSnapshot
{
    public string? PreviousContractStatus { get; set; }
    public string ContractNumber { get; set; } = string.Empty;
    public string Version { get; set; } = "1.0";
    public string SignMethod { get; set; } = "OTP";
    public string BookingCode { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public ContractPartyInfo Owner { get; set; } = new();
    public ContractPartyInfo Customer { get; set; } = new();
    public ContractVehicleInfo Vehicle { get; set; } = new();
    public ContractScheduleInfo Schedule { get; set; } = new();
    public ContractMoneyInfo Money { get; set; } = new();
    public List<ContractSurchargeTerm> SurchargeTerms { get; set; } = [];
    public List<ContractPricingDay> PricingDetails { get; set; } = [];
}

public class ContractPartyInfo
{
    public long UserId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string? Email { get; set; }
    public string? NationalId { get; set; }
    public string? NationalIdMasked { get; set; }
    public string? Address { get; set; }
    public string? DriverLicenseClass { get; set; }
    public string? DriverLicenseNumber { get; set; }
}

public class ContractVehicleInfo
{
    public long VehicleId { get; set; }
    public string Brand { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string? Variant { get; set; }
    public string VehicleType { get; set; } = string.Empty;
    public string LicensePlate { get; set; } = string.Empty;
    public short Year { get; set; }
    public string Address { get; set; } = string.Empty;
    public decimal PricePerDay { get; set; }
}

public class ContractScheduleInfo
{
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int TotalDays { get; set; }
    public string PickupAddress { get; set; } = string.Empty;
    public string ReturnAddress { get; set; } = string.Empty;
    public string? CustomerNote { get; set; }
}

public class ContractMoneyInfo
{
    public decimal DeliveryFee { get; set; }
    public decimal? RentalDiscountPercent { get; set; }
    public string? PlatformFeeType { get; set; }
    public decimal? PlatformFeeValue { get; set; }
    public decimal BasePrice { get; set; }
    public decimal PlatformFee { get; set; }
    public decimal PromotionDiscount { get; set; }
    public decimal DepositAmount { get; set; }
    public decimal SecurityDepositAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public string Currency { get; set; } = "VND";
}

public class ContractSurchargeTerm
{
    public string? PolicySource { get; set; }
    public string DisplayDescription => ContractSurchargeTermPresentation.Describe(this);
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
}

public class ContractPricingDay
{
    public DateOnly RentalDate { get; set; }
    public decimal BasePrice { get; set; }
    public decimal DemandRate { get; set; }
    public decimal TotalAdjustment { get; set; }
    public decimal FinalDailyPrice { get; set; }
}
