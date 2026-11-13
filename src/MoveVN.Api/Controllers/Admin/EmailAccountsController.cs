using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.EmailAccounts.DTOs;
using MoveVN.Application.Modules.EmailAccounts.Interfaces;

namespace MoveVN.Api.Controllers.Admin;

[Authorize]
[ApiController]
[Route("api/admin/email-accounts")]
public class EmailAccountsController(IEmailAccountService service) : BaseApiController
{
    [HttpGet]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<PagedResult<EmailAccountResponse>>>> GetAll(
        [FromQuery] string? keyword,
        [FromQuery] bool? isActive,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken cancellationToken = default)
        => Success(await service.GetAllAsync(keyword, isActive, page, pageSize, cancellationToken));

    [HttpGet("options")]
    [Authorize(Roles = "Admin,Staff")]
    public async Task<ActionResult<ApiResponse<List<EmailAccountOptionResponse>>>> GetOptions(
        CancellationToken cancellationToken = default)
        => Success(await service.GetOptionsAsync(cancellationToken));

    [HttpGet("{id:long}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<EmailAccountResponse>>> GetById(
        long id,
        CancellationToken cancellationToken = default)
        => Success(await service.GetByIdAsync(id, cancellationToken));

    [HttpPost]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<EmailAccountResponse>>> Create(
        [FromBody] CreateEmailAccountRequest request,
        CancellationToken cancellationToken = default)
        => Success(await service.CreateAsync(request, cancellationToken), "Đã tạo tài khoản email.");

    [HttpPut("{id:long}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<EmailAccountResponse>>> Update(
        long id,
        [FromBody] UpdateEmailAccountRequest request,
        CancellationToken cancellationToken = default)
        => Success(await service.UpdateAsync(id, request, cancellationToken), "Đã cập nhật tài khoản email.");

    [HttpDelete("{id:long}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(long id, CancellationToken cancellationToken = default)
    {
        await service.DeleteAsync(id, cancellationToken);
        return Success<object>(null, "Đã xoá tài khoản email.");
    }

    [HttpPatch("{id:long}/status")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<EmailAccountResponse>>> SetStatus(
        long id,
        [FromBody] SetEmailAccountStatusRequest request,
        CancellationToken cancellationToken = default)
        => Success(await service.SetStatusAsync(id, request.IsActive, cancellationToken), "Đã cập nhật trạng thái.");

    [HttpPost("{id:long}/test")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<object>>> Test(
        long id,
        [FromBody] TestEmailAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        await service.TestAsync(id, request.ToEmail, cancellationToken);
        return Success<object>(null, "Đã gửi email thử.");
    }

    [HttpGet("routing")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<List<EmailRoutingRuleResponse>>>> GetRouting(
        CancellationToken cancellationToken = default)
        => Success(await service.GetRoutingAsync(cancellationToken));

    [HttpPut("routing/{emailType}")]
    [Authorize(Roles = "Admin")]
    public async Task<ActionResult<ApiResponse<EmailRoutingRuleResponse>>> UpdateRouting(
        string emailType,
        [FromBody] UpdateEmailRoutingRuleRequest request,
        CancellationToken cancellationToken = default)
        => Success(await service.UpdateRoutingAsync(emailType, request, cancellationToken), "Đã cập nhật định tuyến email.");
}
