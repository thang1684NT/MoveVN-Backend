namespace MoveVN.Infrastructure.Services;

public class PayOsSettings
{
    public string ClientId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string ChecksumKey { get; set; } = "";
    public string ReturnUrl { get; set; } = "";
    public string CancelUrl { get; set; } = "";

    // Payout (Chi tiền) - separate keys
    public string PayoutClientId { get; set; } = "";
    public string PayoutApiKey { get; set; } = "";
    public string PayoutChecksumKey { get; set; } = "";

    /// <summary>
    /// True khi có ĐỦ bộ key chi hộ riêng (PAYOS_PAYOUT__*). Khi false, hệ thống
    /// dùng luồng chi trả thủ công (admin quét QR rồi xác nhận mã giao dịch).
    /// </summary>
    public bool PayoutEnabled =>
        !string.IsNullOrWhiteSpace(PayoutClientId)
        && !string.IsNullOrWhiteSpace(PayoutApiKey)
        && !string.IsNullOrWhiteSpace(PayoutChecksumKey);
}
