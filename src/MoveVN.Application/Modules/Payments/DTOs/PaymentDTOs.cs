namespace MoveVN.Application.Modules.Payments.DTOs;

public record CreatePaymentLinkResponse(
    string CheckoutUrl,
    string QrCode,
    long OrderCode,
    string PaymentLinkId
)
{
    public string Status { get; init; } = "Ready";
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
