namespace MoveVN.Domain.Enums;

public static class WalletTransactionType
{
    // Money IN
    public const string TopUp = "TopUp";
    public const string BookingEarning = "BookingEarning";
    public const string DisputeCompensation = "DisputeCompensation";
    public const string PlatformFeeRevenue = "PlatformFeeRevenue";
    public const string Refund = "Refund";
    public const string PayoutReversal = "PayoutReversal";
    public const string AdminAdjust = "AdminAdjust";

    // Money OUT
    public const string BookingPayment = "BookingPayment";
    public const string Withdrawal = "Withdrawal";
    public const string Penalty = "Penalty";
    [System.Obsolete("Không dùng nữa: phí nền tảng được ghi nhận qua PlatformFeeRevenue ở ví nền tảng, không trừ ví user. Giữ lại để đọc ledger cũ.")]
    public const string PlatformFee = "PlatformFee";
    public const string BookingEarningReversal = "BookingEarningReversal";
    /// <summary>Tiền booking được giữ để worker chi tự động; tách biệt yêu cầu rút thủ công.</summary>
    public const string AutoPayout = "AutoPayout";
    /// <summary>Tiền sàn bù cho phần voucher do sàn tài trợ (SYSTEM/SHARED): chi từ ví nền tảng sang ví chủ xe.</summary>
    public const string SponsorSubsidy = "SponsorSubsidy";
}
