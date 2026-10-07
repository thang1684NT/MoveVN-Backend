namespace MoveVN.Application.Modules.Disputes.Services;

public readonly record struct DisputeSettlementBreakdown(decimal PlatformAmount, decimal ExternalAmount);

public static class DisputeSettlementCalculator
{
    public static DisputeSettlementBreakdown Calculate(
        string direction,
        string settlementMethod,
        decimal decisionAmount,
        decimal payerWalletBalance)
    {
        var normalizedDecision = Math.Max(decisionAmount, 0m);
        var normalizedAvailable = Math.Max(payerWalletBalance, 0m);

        // Cọc = tiền thuê trả trước nên KHÔNG dùng escrow để bồi thường tranh chấp:
        // tiền di chuyển giữa bên thua và bên thắng qua ví nội bộ ("DepositThenExternal"
        // giữ tên cũ nhưng nay nghĩa là "ví trước, ngoài sau"), hoặc thanh toán ngoài.
        var platformAmount = settlementMethod == "DepositThenExternal"
            ? Math.Min(normalizedDecision, normalizedAvailable)
            : 0m;

        return new DisputeSettlementBreakdown(platformAmount, normalizedDecision - platformAmount);
    }
}
