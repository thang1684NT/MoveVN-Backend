using MoveVN.Application.Modules.Disputes.DTOs;

namespace MoveVN.Application.Modules.Disputes.Services;

public static class DisputeFollowUpRules
{
    public static (DateTime DueAt, string Stage)? Deadline(DisputeListItem item, int responseHours = 72, int settlementHours = 72)
    {
        if (item.Status == "Resolved" || item.ReportType == "TrafficFine") return null;
        var stage = item.Status switch {
            "NeedMoreEvidence" => "Evidence", "DecisionIssued" => "Decision",
            "AwaitingExternalSettlement" => "Settlement", "Escalated" => "AdminReview",
            _ => "Investigation"
        };
        var anchor = stage switch {
            "Evidence" => item.EvidenceRequestedAt ?? item.UpdatedAt,
            "Decision" => item.DecisionIssuedAt ?? item.UpdatedAt,
            "Settlement" => new[] { item.DecisionIssuedAt ?? item.UpdatedAt, item.CustomerAcceptedAt ?? DateTime.MinValue, item.OwnerAcceptedAt ?? DateTime.MinValue }.Max(),
            "AdminReview" => item.EscalatedAt ?? item.UpdatedAt,
            _ => item.UpdatedAt
        };
        var hours = Math.Clamp(stage == "Settlement" ? settlementHours : responseHours, 1, 720);
        return (anchor.AddHours(hours), stage);
    }
}
