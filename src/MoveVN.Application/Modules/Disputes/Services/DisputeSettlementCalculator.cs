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
        // Legacy method names remain accepted by older clients. Every amount is
        // a recommendation for the parties to settle outside MoveVN.
        return new DisputeSettlementBreakdown(0m, normalizedDecision);
    }
}
