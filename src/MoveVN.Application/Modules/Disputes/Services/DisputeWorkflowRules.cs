namespace MoveVN.Application.Modules.Disputes.Services;

public static class DisputeWorkflowRules
{
    public static string DecisionStatus(bool isAdmin, decimal referenceAmount)
        => !isAdmin ? "DecisionIssued" : referenceAmount > 0 ? "AwaitingExternalSettlement" : "Resolved";

    public static void ValidateResolution(string reportType, string direction, decimal? amount, string? paymentNote)
    {
        if (direction is not ("NoCompensation" or "CustomerPaysOwner" or "OwnerRefundsCustomer"))
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Invalid compensation direction."]);
        if (amount < 0 || amount > 1_000_000_000_000m || (amount.HasValue && decimal.Truncate(amount.Value) != amount.Value) || (direction == "NoCompensation" && amount.HasValue))
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Amount is only applicable to a compensation direction and must be nonnegative."]);
        if (direction != "NoCompensation" && !amount.HasValue)
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Reference compensation amount is required."]);
        if (reportType is "Payment" or "Accident" or "TrafficFine")
        {
            if (direction != "NoCompensation" || amount.HasValue)
                throw new MoveVN.Application.Common.Exceptions.ValidationException(["This problem type does not allow compensation fields."]);
        }
        if (reportType == "Payment" && string.IsNullOrWhiteSpace(paymentNote))
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Payment adjustment note is required; it is a recommendation only."]);
        if (reportType != "Payment" && !string.IsNullOrWhiteSpace(paymentNote))
            throw new MoveVN.Application.Common.Exceptions.ValidationException(["Payment adjustment notes only apply to payment disputes."]);
    }
    public static bool HaveAllRequestedPartiesResponded(string? requestedFrom, IEnumerable<string> respondedRoles)
    {
        var roles = respondedRoles.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return requestedFrom switch
        {
            "Both" => roles.Contains("Customer") && roles.Contains("Owner"),
            "Customer" => roles.Contains("Customer"),
            "Owner" => roles.Contains("Owner"),
            _ => false
        };
    }

    public static bool IsDamageDisputeWindowOpen(DateTime checkOutCreatedAt, DateTime? customerConfirmedAt, DateTime now)
        => now >= (customerConfirmedAt ?? checkOutCreatedAt) && now <= (customerConfirmedAt ?? checkOutCreatedAt).AddHours(48);
}
