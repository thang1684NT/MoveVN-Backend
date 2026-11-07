using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/extension-requests")]
public class ExtensionRequestsController : BaseApiController
{
    private readonly IExtensionRequestService _extensionRequestService;
    private readonly ICurrentUserContext _currentUser;

    public ExtensionRequestsController(
        IExtensionRequestService extensionRequestService,
        ICurrentUserContext currentUser)
    {
        _extensionRequestService = extensionRequestService;
        _currentUser = currentUser;
    }

    [Authorize(Roles = "Customer")]
    [HttpPost]
    public async Task<ActionResult<ApiResponse<ExtensionRequestResponse>>> Create(
        CreateExtensionRequestRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _extensionRequestService.CreateAsync(
            request.BookingId, request.AdditionalDays, request.Note, _currentUser.UserId!.Value, cancellationToken);
        return Success(result, "Yêu cầu gia hạn đã được gửi cho chủ xe.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpGet]
    public async Task<ActionResult<ApiResponse<List<ExtensionRequestResponse>>>> GetByBooking(
        [FromQuery] long bookingId,
        CancellationToken cancellationToken)
    {
        var result = await _extensionRequestService.GetByBookingAsync(bookingId, _currentUser.UserId!.Value, cancellationToken);
        return Success(result, "Danh sách yêu cầu gia hạn.");
    }

    [Authorize(Roles = "Owner")]
    [HttpPost("{id:long}/approve")]
    public async Task<ActionResult<ApiResponse<ExtensionRequestResponse>>> Approve(
        long id,
        CancellationToken cancellationToken)
    {
        var result = await _extensionRequestService.ApproveAsync(id, _currentUser.UserId!.Value, cancellationToken);
        return Success(result, "Đã duyệt yêu cầu gia hạn. Hợp đồng mới đang chờ hai bên ký lại.");
    }

    [Authorize(Roles = "Owner")]
    [HttpPost("{id:long}/reject")]
    public async Task<ActionResult<ApiResponse<ExtensionRequestResponse>>> Reject(
        long id,
        RejectExtensionRequestRequest request,
        CancellationToken cancellationToken)
    {
        var result = await _extensionRequestService.RejectAsync(id, _currentUser.UserId!.Value, request.Reason, cancellationToken);
        return Success(result, "Đã từ chối yêu cầu gia hạn.");
    }
}
