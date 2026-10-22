using MoveVN.Application.Common.Models;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.SupportQuality;

public sealed class SupportQualityException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public record SaveSlaPolicyRequest(bool Enabled, int ResponseMinutes, int ResolutionMinutes, int WarningMinutes, Guid Version);
public record TicketFeedbackRequest(int Rating, string? Comment);
public record SupportFeedbackDto(Guid Id, int CycleNumber, int Rating, string Comment, DateTime CreatedAt);
public record SlaCycleDto(Guid Id, int Number, string Priority, DateTime StartedAt, DateTime ResponseDueAt,
    DateTime ResolutionDueAt, DateTime? FirstResponseAt, DateTime? ResolvedAt, string ResponseState,
    string ResolutionState, double? ResponseMinutes, double? ResolutionMinutes);
public record TicketQualityDto(long TicketId, DateTime GeneratedAt, bool Tracked, bool CanRate,
    IReadOnlyList<SlaCycleDto> Cycles, IReadOnlyList<SupportFeedbackDto> Feedback);
public sealed class QualityQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 10;
    public string? Keyword { get; set; }
    public string? Priority { get; set; }
    public string? State { get; set; }
    public long? StaffId { get; set; }
    public bool Unassigned { get; set; }
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}
public record QualityQueueItem(long TicketId, string TicketNumber, string Subject, string CustomerName,
    string Status, long? StaffId, string? StaffName, SlaCycleDto Sla);
public record QualityStaffOption(long Id, string Name);
public record StaffQualityMetric(long Id, string Name, int AssignedOpen, int Responses, int Resolutions,
    double? AverageResponseMinutes, double? AverageResolutionMinutes, double? ResponseMetPercent,
    double? ResolutionMetPercent, int Ratings, double? AverageRating);
public record QualitySummary(int Cycles, int Open, int DueSoon, int Overdue, int UntrackedTickets,
    int Responses, int Resolutions, double? AverageResponseMinutes, double? AverageResolutionMinutes,
    double? ResponseMetPercent, double? ResolutionMetPercent, int Ratings, double? AverageRating);
public record QualityTrend(string Date, int Started, int Resolved, int LateResolved);
public record QualityReport(DateTime GeneratedAt, DateOnly FromDate, DateOnly ToDate, QualitySummary Summary,
    IReadOnlyList<StaffQualityMetric> Staff, IReadOnlyList<QualityTrend> Trend);

public interface ISupportQualityService
{
    Task<IReadOnlyList<SupportSlaPolicy>> PoliciesAsync(CancellationToken ct);
    Task<SupportSlaPolicy> SavePolicyAsync(long adminId, string priority, SaveSlaPolicyRequest request, CancellationToken ct);
    Task<TicketQualityDto> TicketAsync(long id, long userId, bool staff, CancellationToken ct);
    Task<SupportFeedbackDto> RateAsync(long id, long userId, TicketFeedbackRequest request, CancellationToken ct);
    Task<PagedResult<QualityQueueItem>> QueueAsync(long userId, bool admin, QualityQuery query, CancellationToken ct);
    Task<QualityReport> ReportAsync(long userId, bool admin, QualityQuery query, CancellationToken ct);
    Task<IReadOnlyList<QualityStaffOption>> StaffAsync(long userId, bool admin, CancellationToken ct);
}

// Hooks stage changes in the same DbContext/transaction as the existing ticket action.
public interface ISupportQualityTracker
{
    Task<ISupportQualityLease> BeginAsync(long ticketId, CancellationToken ct);
    Task CreatedAsync(SupportTicket ticket, CancellationToken ct);
    Task HumanResponseAsync(SupportTicket ticket, long senderId, CancellationToken ct);
    Task StatusAsync(SupportTicket ticket, string previousStatus, long staffId, CancellationToken ct);
}
public interface ISupportQualityLease : IAsyncDisposable { Task CommitAsync(CancellationToken ct); }
public interface ISupportQualityProcessor { Task TickAsync(CancellationToken ct); }

public static class SupportQualityRules
{
    public static readonly string[] Priorities = ["Low", "Normal", "High", "Urgent"];
    public static bool Closed(string status) => status is "Resolved" or "Closed";
    public static string State(DateTime due, DateTime? done, DateTime now, int warning, bool closed = false)
        => done is not null ? done <= due ? "Met" : "Late"
            : closed ? "Unanswered" : now > due ? "Overdue" : now >= due.AddMinutes(-warning) ? "DueSoon" : "Pending";
    public static SlaCycleDto Map(SupportSlaCycle x, DateTime now) => new(x.Id, x.Number, x.Priority, x.StartedAt,
        x.ResponseDueAt, x.ResolutionDueAt, x.FirstResponseAt, x.ResolvedAt,
        State(x.ResponseDueAt, x.FirstResponseAt, now, x.WarningMinutes, x.ResolvedAt is not null),
        State(x.ResolutionDueAt, x.ResolvedAt, now, x.WarningMinutes),
        x.FirstResponseAt is null ? null : (x.FirstResponseAt.Value - x.StartedAt).TotalMinutes,
        x.ResolvedAt is null ? null : (x.ResolvedAt.Value - x.StartedAt).TotalMinutes);
}
