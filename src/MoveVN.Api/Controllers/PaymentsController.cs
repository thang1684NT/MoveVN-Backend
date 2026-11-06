using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Payments.DTOs;
using MoveVN.Application.Modules.Payments.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
public class PaymentsController : BaseApiController
{
    private readonly IPaymentService _paymentService;
    private readonly ICurrentUserContext _currentUser;

    public PaymentsController(IPaymentService paymentService, ICurrentUserContext currentUser)
    {
        _paymentService = paymentService;
        _currentUser = currentUser;
    }

    [HttpPost("booking/{bookingId}")]
    [Authorize(Roles = "Customer")]
    public async Task<ActionResult<ApiResponse<CreatePaymentLinkResponse>>> CreatePaymentLink(
        long bookingId, 
        [FromQuery] string? returnUrl,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.CreatePaymentLinkAsync(bookingId, userId, returnUrl, cancellationToken);
        return Success(response);
    }

    [HttpPost("wallet/deposit/{bookingId:long}")]
    [Authorize(Roles = "Customer")]
    public async Task<ActionResult<ApiResponse<WalletDepositPaymentResponse>>> PayDepositWithWallet(
        long bookingId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.PayDepositWithWalletAsync(bookingId, userId, cancellationToken);
        return Success(response, "Thanh toán cọc bằng ví thành công.");
    }

    /// <summary>Thu nốt phần tiền thuê còn lại của booking qua PayOS.</summary>
    [HttpPost("booking/{bookingId:long}/remaining")]
    [Authorize(Roles = "Customer")]
    public async Task<ActionResult<ApiResponse<CreatePaymentLinkResponse>>> CreateRemainingPaymentLink(
        long bookingId,
        [FromQuery] string? returnUrl,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.CreateRemainingPaymentLinkAsync(bookingId, userId, returnUrl, cancellationToken);
        return Success(response);
    }

    /// <summary>Thu nốt phần tiền thuê còn lại bằng số dư ví MoveVN.</summary>
    [HttpPost("wallet/remaining/{bookingId:long}")]
    [Authorize(Roles = "Customer")]
    public async Task<ActionResult<ApiResponse<WalletDepositPaymentResponse>>> PayRemainingWithWallet(
        long bookingId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.PayRemainingWithWalletAsync(bookingId, userId, cancellationToken);
        return Success(response, "Thanh toán phần còn lại bằng ví thành công.");
    }

    /// <summary>Số đã thu / còn phải thu, tính từ payment đã đối soát.</summary>
    [HttpGet("booking/{bookingId:long}/summary")]
    public async Task<ActionResult<ApiResponse<BookingPaymentSummaryResponse>>> GetBookingPaymentSummary(
        long bookingId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.GetBookingPaymentSummaryAsync(bookingId, userId, cancellationToken);
        return Success(response);
    }

    [HttpPost("booking/{bookingId:long}/topup-link")]
    [Authorize(Roles = "Customer")]
    public async Task<ActionResult<ApiResponse<CreatePaymentLinkResponse>>> CreateBookingTopUpLink(
        long bookingId,
        [FromQuery] string? returnUrl,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.CreateBookingTopUpLinkAsync(bookingId, userId, returnUrl, cancellationToken);
        return Success(response);
    }

    [HttpGet("booking/{bookingId:long}/pending-topup")]
    public async Task<ActionResult<ApiResponse<BookingTopUpPendingResponse?>>> GetPendingTopUp(
        long bookingId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.GetPendingTopUpAsync(bookingId, userId, cancellationToken);
        return Success(response);
    }

    [HttpPost("wallet/topup")]
    public async Task<ActionResult<ApiResponse<CreatePaymentLinkResponse>>> CreateTopUpPaymentLink([FromBody] TopUpRequest request, [FromQuery] string? returnUrl, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var response = await _paymentService.CreateTopUpPaymentLinkAsync(userId, request.Amount, returnUrl, cancellationToken);
        return Success(response);
    }

    /// <summary>
    /// Kiểm tra trạng thái thanh toán từ PayOS (polling thay webhook).
    /// Frontend gọi endpoint này sau khi user được redirect về từ PayOS.
    /// Nếu PayOS xác nhận PAID → hệ thống tự động xử lý (tương đương webhook).
    /// </summary>
    [HttpGet("check/{orderCode:long}")]
    [EnableRateLimiting("PaymentCheck")]
    public async Task<ActionResult<ApiResponse<PaymentStatusResponse>>> CheckPaymentStatus(
        long orderCode, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var isStaffOrAdmin = User.IsInRole("Staff") || User.IsInRole("Admin");
        var response = await _paymentService.CheckPaymentStatusAsync(orderCode, userId, isStaffOrAdmin, cancellationToken);
        return Success(response, response.Message);
    }
}

public class TopUpRequest
{
    public decimal Amount { get; set; }
}
