using MoveVN.Application.Modules.Payments.DTOs;

namespace MoveVN.Application.Modules.Payments.Interfaces;

public interface IPaymentService
{
    Task<CreatePaymentLinkResponse> CreatePaymentLinkForOperationAsync(long bookingId, long userId,
        Guid operationId, string? returnUrl = null, CancellationToken cancellationToken = default) =>
        CreatePaymentLinkAsync(bookingId, userId, returnUrl, cancellationToken);
    Task<CreatePaymentLinkResponse> CreatePaymentLinkAsync(long bookingId, long userId, string? returnUrl = null, CancellationToken cancellationToken = default);
    Task<CreatePaymentLinkResponse> CreateBookingTopUpLinkAsync(long bookingId, long userId, string? returnUrl = null, CancellationToken cancellationToken = default);
    Task<BookingTopUpPendingResponse?> GetPendingTopUpAsync(long bookingId, long userId, CancellationToken cancellationToken = default);
    Task<CreatePaymentLinkResponse> CreateTopUpPaymentLinkAsync(long userId, decimal amount, string? returnUrl = null, CancellationToken cancellationToken = default);
    Task HandlePaymentConfirmedAsync(MoveVN.Application.Modules.Payments.DTOs.WebhookPaymentData data, CancellationToken cancellationToken = default);

    /// <summary>
    /// Polls PayOS to check payment status. If PAID on PayOS but still Pending locally,
    /// auto-confirms the payment (same logic as webhook). Used as ngrok-free alternative.
    /// </summary>
    Task<PaymentStatusResponse> CheckPaymentStatusAsync(long orderCode, long requesterUserId, bool isStaffOrAdmin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Thanh toán tiền cọc bằng số dư ví MoveVN (không qua PayOS).
    /// </summary>
    Task<WalletDepositPaymentResponse> PayDepositWithWalletAsync(long bookingId, long customerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Tạo link PayOS để thu nốt phần tiền thuê còn lại sau cọc (không thu vượt
    /// số đã xác nhận). Chỉ áp dụng cho booking đang giữ escrow.
    /// </summary>
    Task<CreatePaymentLinkResponse> CreateRemainingPaymentLinkAsync(long bookingId, long customerId, string? returnUrl = null, CancellationToken cancellationToken = default);

    /// <summary>Thu nốt phần còn lại bằng số dư ví MoveVN.</summary>
    Task<WalletDepositPaymentResponse> PayRemainingWithWalletAsync(long bookingId, long customerId, CancellationToken cancellationToken = default);

    /// <summary>Số đã thu (đã đối soát) và số còn phải thu của một booking.</summary>
    Task<BookingPaymentSummaryResponse> GetBookingPaymentSummaryAsync(long bookingId, long userId, CancellationToken cancellationToken = default);
}
