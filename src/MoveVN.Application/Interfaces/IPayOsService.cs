namespace MoveVN.Application.Interfaces;

public interface IPayOsService
{
    /// <summary>
    /// True khi kênh chi hộ PayOS đã được cấu hình (PAYOS_PAYOUT__*). Khi false,
    /// luồng rút tiền dùng chi trả thủ công (admin quét QR + xác nhận mã giao dịch)
    /// và mọi lệnh gọi PayOS payout đều bị bỏ qua.
    /// </summary>
    bool IsPayoutConfigured => true;

    /// <summary>
    /// Creates a PayOS payment link for collecting money from customer.
    /// </summary>
    Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input);

    /// <summary>
    /// Gets current status of a payment link from PayOS.
    /// </summary>
    Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode);

    /// <summary>
    /// Cancels an active payment link on PayOS.
    /// </summary>
    Task CancelPaymentLinkAsync(long orderCode, string reason);

    /// <summary>
    /// Creates a payout (transfer money to bank account) via PayOS.
    /// </summary>
    Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input);

    /// <summary>
    /// Gets payout status from PayOS.
    /// </summary>
    Task<PayoutInfo> GetPayoutInfoAsync(string payoutId);
    Task<PayoutInfo?> FindPayoutByReferenceAsync(string referenceId) => Task.FromResult<PayoutInfo?>(null);

    /// <summary>
    /// Gets the current payout account balance from PayOS.
    /// </summary>
    Task<decimal> GetPayoutBalanceAsync();

    /// <summary>
    /// Verifies that a webhook payload signature is authentic from PayOS.
    /// </summary>
    Task<bool> VerifyWebhookSignatureAsync(string rawBody);
}

// --- DTOs ---

public record CreatePaymentLinkInput
{
    public long OrderCode { get; init; }
    public int Amount { get; init; }
    public string Description { get; init; } = "";
    public string? BuyerName { get; init; }
    public string? BuyerEmail { get; init; }
    public string? BuyerPhone { get; init; }
    public List<PaymentItemInput>? Items { get; init; }
    public int? ExpireAfterMinutes { get; init; } = 30;
    public string? ReturnUrl { get; init; }
    public string? CancelUrl { get; init; }
}

public record PaymentItemInput(string Name, int Quantity, int Price);

public record PaymentLinkResult
{
    public string CheckoutUrl { get; init; } = "";
    public string QrCode { get; init; } = "";
    public string PaymentLinkId { get; init; } = "";
    public long OrderCode { get; init; }
    public string Bin { get; init; } = "";
    public string AccountNumber { get; init; } = "";
    public string AccountName { get; init; } = "";
    public long? ExpiredAt { get; init; }
}

public record PaymentLinkInfo
{
    public long OrderCode { get; init; }
    public int Amount { get; init; }
    public int AmountPaid { get; init; }
    public string Status { get; init; } = "";
}

public record CreatePayoutInput
{
    public string ReferenceId { get; init; } = "";
    public int Amount { get; init; }
    public string Description { get; init; } = "";
    public string ToBin { get; init; } = "";
    public string ToAccountNumber { get; init; } = "";
}

public record PayoutResult
{
    public string PayoutId { get; init; } = "";
    public string ReferenceId { get; init; } = "";
    public string State { get; init; } = "";
}

public record PayoutInfo
{
    public string ReferenceId { get; init; } = "";
    public string ToBin { get; init; } = "";
    public string ToAccountNumber { get; init; } = "";
    public string PayoutId { get; init; } = "";
    public string State { get; init; } = "";
    public int Amount { get; init; }
}
