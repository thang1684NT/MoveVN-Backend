using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Disputes.Services;

public static class DisputeHandlingRules
{
    public static bool IsAdminManaged(Dispute dispute)
        => dispute.AdminManaged || dispute.EscalatedAt.HasValue || dispute.Status == "Escalated";

    public static bool HasRecordedProposal(Dispute dispute)
        => dispute.DecisionIssuedAt.HasValue && !string.IsNullOrWhiteSpace(dispute.Resolution);

    public static bool CanAutomaticallyEscalate(Dispute dispute)
        => !IsAdminManaged(dispute) && HasRecordedProposal(dispute)
            && dispute.Status is "DecisionIssued" or "AwaitingExternalSettlement";

    public static void EnsureHandler(Dispute dispute, long actorId, string role)
    {
        if (role is not ("Staff" or "Admin")
            || role == "Staff" && (IsAdminManaged(dispute)
                || dispute.AssignedStaffId.HasValue && dispute.AssignedStaffId != actorId))
            throw new AppException(ErrorCode.FORBIDDEN);
        if (dispute.Status == "Resolved")
            throw new ValidationException(["Hồ sơ đã kết thúc, không thể tiếp tục xử lý."]);
    }

    public static HashSet<string> EvidenceRespondedRoles(DateTime? requestedAt, IEnumerable<DisputeEvidenceSubmissionItem> submissions)
        => submissions.Where(item => !requestedAt.HasValue || item.CreatedAt >= requestedAt.Value)
             .Select(item => item.SubmittedRole).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static async Task EnsureReceivedAsync(Dispute dispute, long actorId, string role, IDisputeRepository repository, CancellationToken ct)
    {
        if (role == "Staff" && (dispute.Status == "Open" || dispute.AssignedStaffId != actorId)
            || role == "Admin" && !await repository.HasAdminReceivedAsync(dispute.Id, actorId, ct))
            throw new ValidationException(["Vui lòng tiếp nhận xử lý hồ sơ trước khi nhập kết quả hoặc yêu cầu bổ sung bằng chứng."]);
    }

    public static async Task EnsureEvidenceCompleteAsync(Dispute dispute, string role, IDisputeRepository repository, CancellationToken ct)
    {
        // Legacy records without an actual evidence request retain their existing workflow.
        if (role == "Admin" || dispute.Status != "NeedMoreEvidence" || !dispute.EvidenceRequestedAt.HasValue
            || dispute.EvidenceRequestedFrom is not ("Customer" or "Owner" or "Both")) return;
        var responded = EvidenceRespondedRoles(dispute.EvidenceRequestedAt, await repository.GetEvidenceSubmissionsAsync(dispute.Id, ct));
        if (!DisputeWorkflowRules.HaveAllRequestedPartiesResponded(dispute.EvidenceRequestedFrom, responded))
            throw new ValidationException(["Hồ sơ còn chờ bằng chứng. Vui lòng chờ bên được yêu cầu phản hồi trước khi ghi nhận phương án xử lý."]);
    }

    public static List<long> NotificationHandlers(Dispute dispute, IEnumerable<long> staffIds, IEnumerable<long> adminIds)
    {
        var admins = adminIds.ToHashSet();
        var staff = staffIds.ToHashSet();
        var recipients = new List<long>();
        if (IsAdminManaged(dispute))
        {
            recipients.AddRange(admins);
            if (dispute.Status == "Resolved" && dispute.AssignedStaffId is long original && staff.Contains(original)) recipients.Add(original);
        }
        else if (dispute.AssignedStaffId is long assigned)
        {
            if (staff.Contains(assigned) || admins.Contains(assigned)) recipients.Add(assigned);
            else recipients.AddRange(admins);
        }
        else
        {
            recipients.AddRange(staff);
            recipients.AddRange(admins);
        }
        return recipients.Where(id => id > 0).Distinct().ToList();
    }
}
