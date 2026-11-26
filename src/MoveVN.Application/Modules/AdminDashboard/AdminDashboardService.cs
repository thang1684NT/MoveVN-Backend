namespace MoveVN.Application.Modules.AdminDashboard;

public interface IAdminDashboardRepository
{
    Task<DashboardStatsResponse> GetStatsAsync(DateOnly? fromDate, DateOnly? toDate, bool promotionAllTime, CancellationToken ct);
}

public interface IAdminDashboardService
{
    Task<DashboardStatsResponse> GetStatsAsync(DateOnly? fromDate, DateOnly? toDate, bool promotionAllTime, CancellationToken ct);
}

public sealed class DashboardValidationException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed class AdminDashboardService(IAdminDashboardRepository repository) : IAdminDashboardService
{
    public Task<DashboardStatsResponse> GetStatsAsync(DateOnly? fromDate, DateOnly? toDate, bool promotionAllTime, CancellationToken ct)
    {
        if (fromDate.HasValue != toDate.HasValue)
            throw new DashboardValidationException("DASHBOARD_DATE_RANGE_REQUIRED", "fromDate and toDate must be provided together.");
        if (fromDate > toDate)
            throw new DashboardValidationException("DASHBOARD_DATE_RANGE_INVALID", "fromDate must be earlier than or equal to toDate.");
        if (fromDate.HasValue && toDate!.Value.DayNumber - fromDate.Value.DayNumber > 61)
            throw new DashboardValidationException("DASHBOARD_DATE_RANGE_TOO_LARGE", "Dashboard date range must not exceed 62 days.");
        if (fromDate == DateOnly.MinValue || toDate == DateOnly.MaxValue)
            throw new DashboardValidationException("DASHBOARD_DATE_RANGE_INVALID", "toDate is outside the supported range.");
        return repository.GetStatsAsync(fromDate, toDate, promotionAllTime, ct);
    }
}
