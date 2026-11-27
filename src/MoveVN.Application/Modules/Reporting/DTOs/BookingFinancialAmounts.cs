namespace MoveVN.Application.Modules.Reporting.DTOs;

/// <summary>Booking creation cohort, valued at report time. Planned amounts are not cash receipts.</summary>
public sealed class BookingFinancialAmounts
{
    public decimal BookingValue { get; set; }
    public decimal DepositRequired { get; set; }
    public decimal DirectPaymentPlanned { get; set; }
    public decimal SecurityDeposit { get; set; }
    public decimal PlatformFeePlanned { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal PromotionDiscount { get; set; }
    public decimal OnlineCollected { get; set; }
    public decimal OnlineRefunded { get; set; }
    public decimal OnlineNet => OnlineCollected - OnlineRefunded;
    public decimal EscrowHeld { get; set; }
    public decimal PlatformFeeRecorded { get; set; }
    public decimal OwnerWalletNet { get; set; }
    public decimal SponsorSubsidy { get; set; }
    public decimal Surcharges { get; set; }
    public decimal SurchargesPaid { get; set; }
    public decimal SurchargesOutstanding { get; set; }
}
