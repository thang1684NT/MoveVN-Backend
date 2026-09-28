namespace MoveVN.Application.Common.Exceptions;

/// <summary>
/// Payout đã được tạo thành công trên PayOS nhưng hệ thống không lưu được
/// ExternalTransactionRef sau khi đã retry hết mức. Yêu cầu đã bị khóa sang
/// "NeedsManualReview" để chặn Cancel/Reject cho tới khi xác minh thủ công.
/// </summary>
public class PayoutOutcomeUnknownException : Exception
{
    public long WithdrawalId { get; }
    public string PayoutId { get; }

    public PayoutOutcomeUnknownException(long withdrawalId, string payoutId)
        : base($"PayOS payout {payoutId} của withdrawal #{withdrawalId} đã được tạo nhưng chưa lưu được ExternalTransactionRef. Yêu cầu đã bị khóa để xác minh thủ công.")
    {
        WithdrawalId = withdrawalId;
        PayoutId = payoutId;
    }
}