using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;

namespace MoveVN.Api.Controllers;

[ApiController]
[Route("api/promotions")]
[Authorize(Roles = "Admin")]
public class PromotionReportsController(IPromotionReportReader reader) : ControllerBase
{
    [HttpGet("management")]
    public async Task<ActionResult<ApiResponse<PromotionManagementResponse>>> Management(
        [FromQuery] PromotionManagementFilter filter, CancellationToken ct)
        => Ok(ApiResponse<PromotionManagementResponse>.Succeeded(await reader.GetManagementAsync(filter, ct)));

    [HttpGet("report")]
    public async Task<ActionResult<ApiResponse<PromotionReportResponse>>> Report(
        [FromQuery] PromotionReportFilter filter, CancellationToken ct)
        => Ok(ApiResponse<PromotionReportResponse>.Succeeded(await reader.GetReportAsync(null, filter, ct)));

    [HttpGet("{id:long}/report")]
    public async Task<ActionResult<ApiResponse<PromotionReportResponse>>> CampaignReport(
        long id, [FromQuery] PromotionReportFilter filter, CancellationToken ct)
        => Ok(ApiResponse<PromotionReportResponse>.Succeeded(await reader.GetReportAsync(id, filter, ct)));

    [HttpGet("{id:long}/report/usages")]
    public async Task<ActionResult<ApiResponse<PromotionPage<PromotionReportUsage>>>> Usages(
        long id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20,
        [FromQuery] string? category = null, CancellationToken ct = default)
        => Ok(ApiResponse<PromotionPage<PromotionReportUsage>>.Succeeded(
            await reader.GetUsagesAsync(id, page, pageSize, category, ct)));

    [HttpGet("{id:long}/report/owners")]
    public async Task<ActionResult<ApiResponse<PromotionPage<PromotionReportOwner>>>> Owners(
        long id, [FromQuery] int page = 1, [FromQuery] int pageSize = 20, CancellationToken ct = default)
        => Ok(ApiResponse<PromotionPage<PromotionReportOwner>>.Succeeded(
            await reader.GetOwnersAsync(id, page, pageSize, ct)));
}
