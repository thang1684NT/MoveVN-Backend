using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Interfaces;

public interface IBookingWalletService
{
    Task<decimal> GetPaidDepositAmountAsync(long bookingId, CancellationToken ct = default);

    /// <summary>
    /// Amount the customer still owes on the original booking (deposit + remainder,
    /// excluding surcharges). Uses only gateway-verified payments, so a pending link
    /// does not count as collected money. Completion and settlement must be blocked
    /// while this is positive, otherwise the owner is paid out of the deposit before
    /// the customer has actually paid the rent.
    /// </summary>
    Task<decimal> GetOutstandingBalanceAsync(Booking booking, CancellationToken ct = default);

    Task<decimal> GetUserWalletBalanceAsync(long userId, CancellationToken ct = default);

    BookingCancellationQuote BuildCancellationQuote(Booking booking, decimal paidDeposit, DateTime now);

    BookingCancellationQuote BuildContractOverdueQuote(Booking booking, decimal paidDeposit, DateTime now, string? policyMessage = null);

    /// <summary>
    /// Chọn chính sách hủy DUY NHẤT cho booking đã đặt cọc khi quá hạn nhận xe, dùng chung cho
    /// mọi đường hủy tự động (hợp đồng quá hạn + no-show + xe chuyến trước trả muộn) để tránh
    /// hai job ra hai kết luận trái ngược (100% vs 0%) tùy ai chạy trước.
    /// Thứ tự ưu tiên: khách không có lỗi (xe trả muộn / chủ xe lỗi nhận tiền) → hoàn 100%;
    /// ngược lại áp chính sách theo số ngày.
    /// </summary>
    BookingCancellationQuote BuildAutoCancellationQuote(
        Booking booking,
        decimal paidDeposit,
        DateTime now,
        bool customerFault,
        bool ownerFault,
        bool pickupDelayed);

    Task ReleaseCompletedEscrowAsync(
        Booking booking,
        DateTime settledAt,
        CancellationToken ct = default);

    Task ApplyCancellationWalletSettlementAsync(
        Booking booking,
        BookingCancellationQuote quote,
        DateTime cancelledAt,
        CancellationToken ct = default,
        string cancellationSource = "Customer");

    Task<decimal> CreditPlatformFeeToAdminAsync(
        Booking booking,
        DateTime completedAt,
        CancellationToken ct,
        decimal? amountOverride = null,
        string? note = null);

    /// <summary>
    /// Ghi phí nền tảng của booking ĐÃ quyết toán escrow vào ví nền tảng, trong giao dịch RIÊNG
    /// với transaction tiền của khách/chủ xe. Không bao giờ ném exception: lỗi cấu hình ví nền tảng
    /// chỉ trả về false + log rõ lý do, để việc hoàn cọc không bao giờ bị kéo sập theo.
    /// Idempotent theo idempotency key của phí (hủy / giải ngân).
    /// </summary>
    Task<bool> TrySettlePlatformFeeAsync(Booking booking, DateTime settledAt, CancellationToken ct = default);

    /// <summary>
    /// Quét các booking đã quyết toán escrow nhưng chưa ghi được phí nền tảng (job chết, cấu hình sai...)
    /// và thu lại phí. Trả về số booking đã thu được phí trong lần chạy này.
    /// </summary>
    Task<int> CollectPendingPlatformFeesAsync(int batchSize, CancellationToken ct = default);

    Task AutoPayoutToOwnerAsync(Booking booking, decimal ownerAmount, CancellationToken ct = default);

    Task<decimal> TransferBetweenUsersAsync(
        Booking booking,
        decimal amount,
        long payerUserId,
        long payeeUserId,
        string transactionType,
        string idempotencyKey,
        string note,
        DateTime occurredAt,
        CancellationToken ct = default);

    Task<decimal> TryCollectUnpaidSurchargesAsync(Booking booking, DateTime now, CancellationToken ct = default);
}
