using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Admin.Interfaces;

public interface IAdminUserStatisticsService
{
    Task<AdminUserStatisticsResponse> GetAsync(ReportPeriod period, string? role, CancellationToken ct = default);
}

public interface IUserDailyActivityReader
{
    Task<UserDailyActivitySnapshot> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct = default);
}
