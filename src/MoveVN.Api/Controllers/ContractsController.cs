using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/contracts")]
public class ContractsController : BaseApiController
{
    private readonly IContractService _contractService;
    private readonly IBookingRepository _bookingRepository;
    private readonly ICurrentUserContext _currentUser;
    private readonly IContractAuditLogService _contractAuditLogService;

    public ContractsController(
        IContractService contractService,
        IBookingRepository bookingRepository,
        ICurrentUserContext currentUser,
        IContractAuditLogService contractAuditLogService)
    {
        _contractService = contractService;
        _bookingRepository = bookingRepository;
        _currentUser = currentUser;
        _contractAuditLogService = contractAuditLogService;
    }

    [Authorize(Roles = "Owner,Staff,Admin")]
    [EnableRateLimiting("ContractWrite")]
    [HttpPost]
    public async Task<ActionResult<ApiResponse<ContractSummaryDto>>> Create(
        CreateContractRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;

        if (!User.IsInRole("Staff") && !User.IsInRole("Admin"))
        {
            var booking = await _bookingRepository.GetByIdAsync(request.BookingId, cancellationToken);
            if (booking is null || booking.OwnerId != userId)
                throw new ValidationException(["Chỉ chủ xe của booking hoặc nhân viên quản lý được tạo hợp đồng."]);
        }

        var result = await _contractService.CreateAsync(request.BookingId, userId, cancellationToken);
        return Success(ContractSummaryDto.From(result), "Tạo hợp đồng thành công.");
    }

    [Authorize(Roles = "Owner,Staff,Admin")]
    [EnableRateLimiting("ContractWrite")]
    [HttpPost("{id:long}/send-for-signing")]
    public async Task<ActionResult<ApiResponse<object>>> SendForSigning(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;

        if (!User.IsInRole("Staff") && !User.IsInRole("Admin"))
        {
            var contract = await _contractService.GetByIdAsync(id, cancellationToken);
            if (contract is null)
                throw new NotFoundException("Hợp đồng không tồn tại.");

            var booking = await _bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken);
            if (booking is null || booking.OwnerId != userId)
                throw new ValidationException(["Chỉ chủ xe của booking hoặc nhân viên quản lý được gửi hợp đồng để ký."]);
        }

        await _contractService.SendForSigningAsync(id, userId, cancellationToken);
        return Success<object>(null, "Hợp đồng đã được gửi để ký.");
    }

    [Authorize(Roles = "Owner,Staff,Admin")]
    [EnableRateLimiting("ContractWrite")]
    [HttpPost("{id:long}/extend")]
    public async Task<ActionResult<ApiResponse<ContractSummaryDto>>> Extend(
        long id,
        ExtendContractRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;

        if (!User.IsInRole("Staff") && !User.IsInRole("Admin"))
        {
            var contract = await _contractService.GetByIdAsync(id, cancellationToken);
            if (contract is null || contract.OwnerId != userId)
                throw new ValidationException(["Chỉ chủ xe của booking hoặc nhân viên quản lý được gia hạn hợp đồng."]);
        }

        var result = await _contractService.CreateExtensionAsync(id, request.AdditionalDays, userId, cancellationToken);
        return Success(ContractSummaryDto.From(result), "Đã gia hạn hợp đồng. Phiên bản mới cần hai bên ký lại.");
    }

    [Authorize(Roles = "Owner,Staff,Admin")]
    [EnableRateLimiting("ContractWrite")]
    [HttpPost("{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<object>>> CancelContract(
        long id,
        CancelContractRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;

        if (!User.IsInRole("Staff") && !User.IsInRole("Admin"))
        {
            var contract = await _contractService.GetByIdAsync(id, cancellationToken);
            if (contract is null)
                throw new NotFoundException("Hợp đồng không tồn tại.");

            var booking = await _bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken);
            if (booking is null || booking.OwnerId != userId)
                throw new ValidationException(["Chỉ chủ xe của booking hoặc nhân viên quản lý được hủy hợp đồng."]);
        }

        await _contractService.CancelContractAsync(id, userId, request.Reason, cancellationToken);
        return Success<object>(null, "Hợp đồng đã được hủy.");
    }

    [EnableRateLimiting("ContractOtpSend")]
    [HttpPost("{id:long}/request-view-otp")]
    public async Task<ActionResult<ApiResponse<object>>> RequestViewOtp(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        await _contractService.SendViewOtpAsync(id, userId, ipAddress, cancellationToken);
        return Success<object>(null, "OTP xem hợp đồng đã được gửi đến email của bạn.");
    }

    [EnableRateLimiting("ContractOtpVerify")]
    [HttpPost("{id:long}/verify-view-otp")]
    public async Task<ActionResult<ApiResponse<ContractContentDto>>> VerifyViewOtp(
        long id,
        ConfirmContractOtpRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var content = await _contractService.VerifyViewOtpAsync(id, userId, request.Otp, cancellationToken);
        return Success(content, "Xác minh thành công.");
    }

    // Xem hợp đồng bằng mã PIN (không gửi OTP qua email). PIN đúng thì cấp phiếu xem.
    [EnableRateLimiting("ContractPin")]
    [HttpPost("{id:long}/verify-view-pin")]
    public async Task<ActionResult<ApiResponse<ContractContentDto>>> VerifyViewPin(
        long id,
        VerifyContractPinRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var content = await _contractService.VerifyViewPinAsync(id, userId, request.PinCode, cancellationToken);
        return Success(content, "Xác minh thành công.");
    }

    // Xem hợp đồng nhờ phiếu đã cấp sau verify-view-otp trước đó (không phải nhập OTP lại).
    [HttpPost("{id:long}/view")]
    public async Task<ActionResult<ApiResponse<ContractContentDto>>> ViewContent(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var content = await _contractService.GetContentWithGrantAsync(id, userId, cancellationToken);
        return Success(content);
    }

    [EnableRateLimiting("ContractOtpSend")]
    [HttpPost("{id:long}/request-sign-otp")]
    public async Task<ActionResult<ApiResponse<object>>> RequestSignOtp(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        await _contractService.SendSignOtpAsync(id, userId, ipAddress, cancellationToken);
        return Success<object>(null, "OTP ký hợp đồng đã được gửi đến email của bạn.");
    }

    [EnableRateLimiting("ContractOtpVerify")]
    [HttpPost("{id:long}/verify-sign-otp")]
    public async Task<ActionResult<ApiResponse<object>>> VerifySignOtp(
        long id,
        ConfirmContractOtpRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString();
        await _contractService.VerifySignOtpAsync(id, userId, request.Otp, ipAddress, cancellationToken);
        return Success<object>(null, "Ký hợp đồng thành công.");
    }

    [HttpGet("by-booking/{bookingId:long}")]
    public async Task<ActionResult<ApiResponse<List<ContractSummaryDto>>>> GetByBooking(
        long bookingId,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;

        if (!User.IsInRole("Staff") && !User.IsInRole("Admin"))
        {
            var booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken);
            if (booking is null || (booking.OwnerId != userId && booking.CustomerId != userId))
                throw new ValidationException(["Bạn không có quyền xem hợp đồng của booking này."]);
        }

        var result = await _contractService.GetByBookingAsync(bookingId, cancellationToken);
        return Success(ContractSummaryDto.FromRange(result));
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<ContractContentDto>>> GetContent(
        long id,
        CancellationToken cancellationToken)
    {
        var result = await _contractService.GetContentAsync(id, cancellationToken);
        return Success(result);
    }

    [Authorize(Roles = "Staff,Admin")]
    [EnableRateLimiting("ContractPdf")]
    [HttpGet("{id:long}/pdf")]
    public async Task<ActionResult> DownloadPdf(
        long id,
        CancellationToken cancellationToken)
    {
        var contract = await _contractService.GetByIdAsync(id, cancellationToken);
        if (contract is null)
            throw new NotFoundException("Hợp đồng không tồn tại.");

        var pdf = await _contractService.ExportPdfAsync(id, cancellationToken);
        return File(pdf, "application/pdf", $"hop-dong-{contract.ContractNumber}-v{contract.Version}.pdf");
    }

    [EnableRateLimiting("ContractPdf")]
    [HttpPost("{id:long}/pdf")]
    public async Task<ActionResult> DownloadPdfWithOtp(
        long id,
        ConfirmContractOtpRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        await _contractService.VerifyViewOtpAsync(id, userId, request.Otp, cancellationToken);

        var pdf = await _contractService.ExportPdfAsync(id, cancellationToken);
        var contract = await _contractService.GetByIdAsync(id, cancellationToken);
        return File(pdf, "application/pdf", $"hop-dong-{contract!.ContractNumber}-v{contract.Version}.pdf");
    }

    // Tải PDF hợp đồng nhờ phiếu xem (đã verify OTP trong phiên trước đó).
    [EnableRateLimiting("ContractPdf")]
    [HttpPost("{id:long}/pdf/grant")]
    public async Task<ActionResult> DownloadPdfByGrant(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        await _contractService.EnsureViewGrantedAsync(id, userId, cancellationToken);

        var pdf = await _contractService.ExportPdfAsync(id, cancellationToken);
        var contract = await _contractService.GetByIdAsync(id, cancellationToken);
        return File(pdf, "application/pdf", $"hop-dong-{contract!.ContractNumber}-v{contract.Version}.pdf");
    }

    // Lịch sử audit hợp đồng: ai làm gì, khi nào.
    [HttpGet("{id:long}/audit")]
    public async Task<ActionResult<ApiResponse<List<ContractAuditLogItem>>>> GetAudit(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var contract = await _contractService.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        var isParty = contract.OwnerId == userId || contract.CustomerId == userId;
        if (!isParty && !User.IsInRole("Staff") && !User.IsInRole("Admin"))
            throw new ValidationException(["Bạn không có quyền xem lịch sử hợp đồng này."]);

        var items = await _contractAuditLogService.GetByContractIdAsync(id, 100, cancellationToken);
        return Success(items);
    }

    // Tải PDF hợp đồng bằng mã PIN (không gửi OTP qua email). PIN đúng thì cấp phiếu xem.
    [EnableRateLimiting("ContractPin")]
    [HttpPost("{id:long}/pdf/pin")]
    public async Task<ActionResult> DownloadPdfByPin(
        long id,
        VerifyContractPinRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        await _contractService.VerifyViewPinAsync(id, userId, request.PinCode, cancellationToken);

        var pdf = await _contractService.ExportPdfAsync(id, cancellationToken);
        var contract = await _contractService.GetByIdAsync(id, cancellationToken);
        return File(pdf, "application/pdf", $"hop-dong-{contract!.ContractNumber}-v{contract.Version}.pdf");
    }
}