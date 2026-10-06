using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Admin.DTOs;

public sealed class AdminUserStatisticsRequest
{
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string Granularity { get; set; } = "day";
    public string? Role { get; set; }

    public ReportPeriod Validate(DateTime utcNow)
    {
        if (!string.IsNullOrWhiteSpace(Role) && Role is not ("Customer" or "Owner" or "Staff" or "Admin"))
            throw new ArgumentException("Vai trò người dùng không hợp lệ.");
        return ReportPeriod.Create(new StatisticalReportRequest
        {
            FromDate = FromDate,
            ToDate = ToDate,
            Granularity = Granularity
        }, utcNow);
    }
}

public sealed record AdminUserStatisticsPoint(string Period, int NewUsers, int? ActiveUsers);

public sealed record AdminUserStatisticsResponse(
    string FromDate,
    string ToDate,
    string Granularity,
    string? Role,
    int TotalUsers,
    int NewUsers,
    int OnlineUsers,
    int? ActiveUsers,
    string? ActivityCoverageFrom,
    List<AdminUserStatisticsPoint> Trend);

public sealed record UserDailyActivity(long UserId, DateOnly Day);

public sealed record UserDailyActivitySnapshot(bool Available, DateOnly? CoverageFrom,
    IReadOnlyList<UserDailyActivity> Facts);
