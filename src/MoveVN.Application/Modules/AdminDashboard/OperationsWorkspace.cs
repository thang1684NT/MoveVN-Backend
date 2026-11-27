namespace MoveVN.Application.Modules.AdminDashboard;

public interface IOperationsWorkspaceRepository
{
    Task<OperationsWorkspace> GetAsync(long userId, bool isAdmin, string scope, CancellationToken ct);
}

public sealed record OperationsWorkspace(
    DateTime AsOf, int OverdueTickets, int TodayBookings, IReadOnlyList<OperationsQueue> Queues,
    IReadOnlyList<OperationsActivity> Activity, IReadOnlyList<DashboardBookingTrend> BookingTrend,
    IReadOnlyList<DashboardBookingTrend> OverdueTrend,
    IReadOnlyList<DashboardStatusCount> BookingStatuses, IReadOnlyList<OperationsRevenuePoint>? RevenueTrend);

public sealed record OperationsQueue(string Kind, int Count, IReadOnlyList<OperationsTask> Items,
    IReadOnlyList<DashboardBookingTrend> Trend);
public sealed record OperationsTask(long Id, string Reference, string Status, DateTime CreatedAt,
    string Priority, DateTime? DueAt, string? DueState, string? ExternalId)
{
    public OperationsTask(long id, string reference, string status, DateTime createdAt)
        : this(id, reference, status, createdAt, "Normal", null, null, null) { }
    public OperationsTask(long id, string reference, string status, DateTime createdAt, string priority, DateTime? dueAt, string? dueState)
        : this(id, reference, status, createdAt, priority, dueAt, dueState, null) { }
}
public sealed record OperationsActivity(string Kind, long Id, string Reference, string Action, string? Status, DateTime At, string? ExternalId)
{
    public OperationsActivity(string kind, long id, string reference, string action, string? status, DateTime at)
        : this(kind, id, reference, action, status, at, null) { }
}
public sealed record OperationsRevenuePoint(string Date, decimal Revenue);
