using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Finance.DTOs;
using MoveVN.Application.Modules.Finance.Interfaces;
using MoveVN.Application.Modules.Withdrawals.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize(Roles = "Admin,Staff")]
[ApiController]
[Route("api/admin/finance")]
public class AdminFinanceController : BaseApiController
{
    private readonly IFinanceService _financeService;
    private readonly IWithdrawalAuditLogService _auditLogService;

    public AdminFinanceController(IFinanceService financeService, IWithdrawalAuditLogService auditLogService)
    {
        _financeService = financeService;
        _auditLogService = auditLogService;
    }

    [HttpGet("overview")]
    public async Task<ActionResult<ApiResponse<FinanceOverviewResponse>>> GetOverview([FromQuery] DateTime? from, [FromQuery] DateTime? to, CancellationToken ct)
    {
        return Success(await _financeService.GetOverviewAsync(from, to, ct));
    }

    [HttpGet("alerts")]
    public async Task<ActionResult<ApiResponse<FinanceAlertResponse>>> GetAlerts(CancellationToken ct)
    {
        return Success(await _financeService.GetAlertsAsync(ct));
    }

    [HttpGet("revenue")]
    public async Task<ActionResult<ApiResponse<RevenueReportResponse>>> GetRevenue(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        [FromQuery] string granularity = "day",
        CancellationToken ct = default)
    {
        var toDate = (to ?? DateTime.UtcNow.AddHours(7)).Date;
        var fromDate = (from ?? toDate.AddDays(-29)).Date;
        return Success(await _financeService.GetRevenueReportAsync(fromDate, toDate, granularity, ct));
    }

    [HttpGet("withdrawals/{id:long}/audit")]
    public async Task<ActionResult<ApiResponse<List<WithdrawalAuditLogItem>>>> GetWithdrawalAudit(long id, CancellationToken ct)
    {
        return Success(await _auditLogService.GetByWithdrawalIdAsync(id, ct: ct));
    }

    [HttpGet("details")]
    public async Task<ActionResult<ApiResponse<FinanceDetailResponse>>> GetDetails([FromQuery] FinanceDetailRequest request, CancellationToken ct)
        => Success(await _financeService.GetDetailsAsync(request, ct));
}
