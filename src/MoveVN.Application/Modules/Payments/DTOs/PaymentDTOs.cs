namespace MoveVN.Application.Modules.Payments.DTOs;

public record CreatePaymentLinkResponse(
    string CheckoutUrl,
    string QrCode,
    long OrderCode,
    string PaymentLinkId,
    decimal Amount,
    string Bin,
    string AccountNumber,
    string AccountName
)
{
    public string Status { get; init; } = "Ready";
    public long? ExpiredAt { get; init; }
}

public record WebhookPaymentData(
    long OrderCode,
    decimal Amount,
    string TransactionReference,
    string PaymentLinkId
);

public record PaymentStatusResponse(
    long OrderCode,
    string Status,
    decimal Amount,
    decimal AmountPaid,
    bool IsConfirmed,
    string Message
);

public record WalletDepositPaymentResponse(
    long BookingId,
    long PaymentId,
    decimal Amount,
    string Status
);

public class BookingTopUpPendingResponse
{
    public long BookingId { get; set; }
    public decimal Amount { get; set; }
    public DateTime? DueAt { get; set; }
    public long PayerId { get; set; }
    public string BookingStatus { get; set; } = string.Empty;
}

public class BookingTopUpPaymentReceivedResponse
{
    public long BookingId { get; set; }
    public bool Paid { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>
/// Server-computed payment position of a booking. The outstanding amount is
/// derived from verified paid payments only (never from a client value and never
/// from a pending PayOS link), so the customer can never overpay or be shown a
/// stale balance.
/// </summary>
public class BookingPaymentSummaryResponse
{
    public long BookingId { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal DepositAmount { get; set; }
    public decimal VerifiedCollected { get; set; }
    public decimal OutstandingAmount { get; set; }
    public decimal PendingPaymentAmount { get; set; }
    public bool CanPayOutstanding { get; set; }
    public string BookingStatus { get; set; } = string.Empty;
    public string EscrowStatus { get; set; } = string.Empty;
}
