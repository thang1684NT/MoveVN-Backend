using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using System.Globalization;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;

namespace MoveVN.Api.Controllers;

[Authorize]
[Route("api/bookings")]
public class BookingsController : BaseApiController
{
    private readonly IBookingService _bookingService;
    private readonly ICurrentUserContext _currentUser;
    private readonly IDisputeService _disputeService;
    private readonly ILogger<BookingsController> _logger;

    public BookingsController(
        IBookingService bookingService,
        ICurrentUserContext currentUser,
        IDisputeService disputeService,
        ILogger<BookingsController> logger)
    {
        _bookingService = bookingService;
        _currentUser = currentUser;
        _disputeService = disputeService;
        _logger = logger;
    }

    [Authorize(Roles = "Customer")]
    [HttpPost]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> Create(
        CreateBookingRequest request,
        CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.CreateAsync(request, customerId, cancellationToken);
        return Success(result, "Tạo booking thành công.");
    }

    [HttpGet("{id:long}")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> GetById(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var result = await _bookingService.GetByIdAsync(id, userId, IsStaffOrAdmin(), cancellationToken);
        return Success(result);
    }

    [HttpGet("{id:long}/inspection-reports/{reportId:long}/pdf")]
    public async Task<IActionResult> DownloadInspectionPdf(long id, long reportId,
        [FromServices] IInspectionPdfGenerator generator, [FromServices] IInspectionPdfImageLoader imageLoader, CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var reports = await _bookingService.GetInspectionReportsAsync(id, userId, IsStaffOrAdmin(), cancellationToken);
        var report = reports.SingleOrDefault(r => r.Id == reportId);
        if (report is null) return NotFound();
        var booking = await _bookingService.GetByIdAsync(id, userId, IsStaffOrAdmin(), cancellationToken);
        var images = await imageLoader.LoadAsync(report, cancellationToken);
        return File(generator.Generate(booking, report, images), "application/pdf", $"MoveVN-{id}-{report.Type}-v{report.DisplayVersion ?? report.Version}.pdf");
    }

    [HttpGet("my-bookings")]
    public async Task<IActionResult> GetMyBookings(
        [FromQuery] BookingListRequest request,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var (items, totalCount) = await _bookingService.GetMyBookingsAsync(userId, request, cancellationToken);
        return Ok(ApiResponse<object>.Succeeded(new { items, totalCount, page = request.Page, pageSize = request.PageSize }));
    }

    [Authorize(Roles = "Owner")]
    [HttpGet("owner/financial-alerts")]
    public async Task<ActionResult<ApiResponse<OwnerFinancialAlerts>>> GetOwnerFinancialAlerts(CancellationToken ct)
        => Success(await _bookingService.GetOwnerFinancialAlertsAsync(_currentUser.UserId!.Value, ct));

    [Authorize(Roles = "Owner")]
    [HttpPost("{id:long}/check-in")]
    [RequestSizeLimit(105 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 105 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<InspectionReportResponse>>> CreateCheckInReport(
        long id,
        [FromForm] int expectedVersion,
        [FromForm] int? odometerKm,
        [FromForm] string? fuelLevel,
        [FromForm] bool damageNoted,
        [FromForm] string? damageDescription,
        [FromForm] List<IFormFile> images,
        [FromForm] List<string>? capturedAts,
        [FromForm] List<string>? photoCategories,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateInspectionImages(images) ?? ValidatePhotoCategories(images.Count, photoCategories);
        if (validationError is not null)
        {
            return BadRequest(ApiResponse<InspectionReportResponse>.Failed("BOOKING_CHECKIN_9001", validationError));
        }

        var streams = new List<Stream>();
        try
        {
            foreach (var image in images)
            {
                streams.Add(image.OpenReadStream());
            }

            var request = new CreateInspectionReportRequest
            {
                ExpectedVersion = expectedVersion == 0 ? 1 : expectedVersion,
                OdometerKm = odometerKm,
                FuelLevel = fuelLevel,
                DamageNoted = damageNoted,
                DamageDescription = damageDescription,
                Images = images.Select((image, index) => new InspectionImageUpload
                {
                    Content = streams[index],
                    FileName = image.FileName,
                    CapturedAt = ParseCapturedAt(capturedAts, index),
                    PhotoCategory = photoCategories is { Count: > 0 } ? photoCategories[index] : null,
                }).ToList(),
            };

            var ownerId = _currentUser.UserId!.Value;
            var result = await _bookingService.CreateCheckInReportAsync(id, ownerId, request, cancellationToken);
            return Success(result, "Đã tạo biên bản check-in.");
        }
        finally
        {
            foreach (var stream in streams)
            {
                await stream.DisposeAsync();
            }
        }
    }

    [Authorize(Roles = "Owner,Staff,Admin")]
    [HttpPost("{id:long}/check-out")]
    [RequestSizeLimit(105 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 105 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<InspectionReportResponse>>> CreateCheckOutReport(
        long id,
        [FromForm] DateTime? actualReturnAt,
        [FromForm] int? odometerKm,
        [FromForm] string? fuelLevel,
        [FromForm] bool damageNoted,
        [FromForm] string? damageDescription,
        [FromForm] List<CheckoutSurchargeSelection>? additionalSurcharges,
        [FromForm] List<IFormFile> images,
        [FromForm] List<string>? capturedAts,
        [FromForm] List<string>? photoCategories,
        CancellationToken cancellationToken)
    {
        var validationError = ValidateInspectionImages(images) ?? ValidatePhotoCategories(images.Count, photoCategories);
        if (validationError is not null)
        {
            return BadRequest(ApiResponse<InspectionReportResponse>.Failed("BOOKING_CHECKOUT_9001", validationError));
        }

        var streams = new List<Stream>();
        try
        {
            foreach (var image in images)
            {
                streams.Add(image.OpenReadStream());
            }

            var request = new CreateInspectionReportRequest
            {
                AdditionalSurcharges = additionalSurcharges ?? [],
                ActualReturnAt = actualReturnAt,
                OdometerKm = odometerKm,
                FuelLevel = fuelLevel,
                DamageNoted = damageNoted,
                DamageDescription = damageDescription,
                Images = images.Select((image, index) => new InspectionImageUpload
                {
                    Content = streams[index],
                    FileName = image.FileName,
                    CapturedAt = ParseCapturedAt(capturedAts, index),
                    PhotoCategory = photoCategories is { Count: > 0 } ? photoCategories[index] : null,
                }).ToList(),
            };

            var ownerId = _currentUser.UserId!.Value;
            var result = await _bookingService.CreateCheckOutReportAsync(id, ownerId, request, cancellationToken, IsStaffOrAdmin());
            return Success(result, "Da tao bien ban check-out.");
        }
        finally
        {
            foreach (var stream in streams)
            {
                await stream.DisposeAsync();
            }
        }
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/check-in/confirm")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ConfirmCheckIn(long id, CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.ConfirmCheckInAsync(id, customerId, cancellationToken);
        return Success(result, "Đã xác nhận nhận xe.");
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/check-in/revision-request")]
    public async Task<ActionResult<ApiResponse<InspectionReportResponse>>> RequestCheckInRevision(long id, CheckInReviewRequest request, CancellationToken ct)
        => Success(await _bookingService.RequestCheckInRevisionAsync(id, _currentUser.UserId!.Value, request, ct), "Đã yêu cầu chủ xe lập lại biên bản nhận xe.");

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/check-out/revision-request")]
    public async Task<ActionResult<ApiResponse<InspectionReportResponse>>> RequestCheckOutRevision(long id, CheckInReviewRequest request, CancellationToken ct)
        => Success(await _bookingService.RequestCheckOutRevisionAsync(id, _currentUser.UserId!.Value, request, ct), "Đã yêu cầu chủ xe lập lại biên bản trả xe.");

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/check-in/confirm-version")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ConfirmCheckInVersion(long id, CheckInReviewRequest request, CancellationToken ct)
        => Success(await _bookingService.ConfirmCheckInVersionAsync(id, _currentUser.UserId!.Value, request.ExpectedVersion, ct), "Đã xác nhận nhận xe.");

    [Authorize(Roles = "Staff,Admin")]
    [HttpPost("{id:long}/check-in/confirm/override")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> StaffConfirmCheckIn(
        long id,
        StaffCheckInRequest request,
        CancellationToken cancellationToken)
    {
        var staffId = _currentUser.UserId!.Value;
        var result = await _bookingService.StaffConfirmCheckInAsync(id, staffId, request.Reason, cancellationToken);
        return Success(result, "Nhân viên đã xác nhận check-in.");
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/no-show/report")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ReportOwnerNoShow(long id, CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.ReportOwnerNoShowAsync(id, customerId, cancellationToken);
        return Success(result, "Đã báo cáo chủ xe không giao xe. Booking bị hủy và tiền cọc được hoàn cho bạn.");
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/check-out/report-return")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ReportReturn(long id, CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.CustomerReportReturnAsync(id, customerId, cancellationToken);
        return Success(result, "Đã ghi nhận bạn trả xe. Chờ chủ xe xác nhận.");
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/check-out/confirm")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ConfirmCheckOut(long id, [FromBody(EmptyBodyBehavior = Microsoft.AspNetCore.Mvc.ModelBinding.EmptyBodyBehavior.Allow)] ConfirmCheckoutRequest? request, CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.ConfirmCheckOutWithPaymentAsync(id, customerId, request ?? new ConfirmCheckoutRequest(), cancellationToken);
        return Success(result, "Da xac nhan tra xe.");
    }

    [Authorize(Roles = "Customer,Owner")]
    [HttpPost("{id:long}/surcharges/payment")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> SurchargePayment(long id, CheckoutPaymentRequest request, CancellationToken ct)
    {
        var result = await _bookingService.SettleCheckoutSurchargesAsync(id, _currentUser.UserId!.Value, request, ct);
        return Success(result, "Đã cập nhật thanh toán phụ thu.");
    }

    [Authorize(Roles = "Owner")]
    [HttpPatch("{id:long}/check-out")]
    public async Task<ActionResult<ApiResponse<InspectionReportResponse>>> AmendCheckout(long id, [FromBody] AmendCheckoutRequest request, CancellationToken ct)
        => Success(await _bookingService.AmendCheckoutAsync(id, _currentUser.UserId!.Value, request, ct), "Đã sửa biên bản, khách cần kiểm tra phiên bản mới.");

    [Authorize(Roles = "Owner")]
    [HttpPost("{id:long}/check-out/confirm-receipt")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ConfirmReceipt(
        long id,
        OwnerReceiptRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        var ownerId = _currentUser.UserId!.Value;
        var result = await _bookingService.OwnerConfirmReceiptAsync(id, ownerId, cancellationToken);

        if (request?.HasDamages == true)
        {
            try
            {
                await _disputeService.CreateAsync(new CreateDisputeRequest
                {
                    BookingId = id,
                    ReportType = "Damage",
                    Description = string.IsNullOrWhiteSpace(request.DamageNote)
                        ? "Chủ xe phát hiện hư hại xe tại thời điểm nhận lại xe."
                        : $"Chủ xe phát hiện hư hại xe tại thời điểm nhận lại xe: {request.DamageNote}",
                }, ownerId, "Owner", cancellationToken);
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Failed to auto-create damage dispute for booking {BookingId}.", id);
            }
        }

        return Success(result, "Đã xác nhận nhận xe.");
    }

    [HttpGet("{id:long}/inspection-reports")]
    public async Task<ActionResult<ApiResponse<List<InspectionReportResponse>>>> GetInspectionReports(
        long id,
        CancellationToken cancellationToken)
    {
        var userId = _currentUser.UserId!.Value;
        var result = await _bookingService.GetInspectionReportsAsync(id, userId, IsStaffOrAdmin(), cancellationToken);
        return Success(result);
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpGet("operations-summary")]
    public async Task<ActionResult<ApiResponse<BookingOperationsSummary>>> GetOperationsSummary(CancellationToken ct)
        => Success(await _bookingService.GetOperationsSummaryAsync(ct));

    [Authorize(Roles = "Staff,Admin")]
    [HttpGet("all")]
    public async Task<IActionResult> GetAllBookings(
        [FromQuery] BookingListRequest request,
        CancellationToken cancellationToken)
    {
        var (items, totalCount) = await _bookingService.GetAllBookingsAsync(request, cancellationToken);
        return Ok(ApiResponse<object>.Succeeded(new { items, totalCount, page = request.Page, pageSize = request.PageSize }));
    }

    [Authorize(Roles = "Owner")]
    [HttpGet("owner")]
    public async Task<IActionResult> GetOwnerBookings(
        [FromQuery] BookingListRequest request,
        CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId!.Value;
        var (items, totalCount) = await _bookingService.GetOwnerBookingsAsync(ownerId, request, cancellationToken);
        return Ok(ApiResponse<object>.Succeeded(new { items, totalCount, page = request.Page, pageSize = request.PageSize }));
    }

    [Authorize(Roles = "Owner")]
    [HttpPut("{id:long}/approve")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> Approve(
        long id,
        CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId!.Value;
        var result = await _bookingService.ApproveAsync(id, ownerId, cancellationToken);
        return Success(result, "Đã duyệt booking.");
    }

    [Authorize(Roles = "Customer")]
    [HttpGet("{id:long}/cancellation-quote")]
    public async Task<ActionResult<ApiResponse<BookingCancellationQuote>>> GetCancellationQuote(
        long id,
        CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.GetCancellationQuoteAsync(id, customerId, cancellationToken);
        return Success(result);
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> CancelByCustomer(
        long id,
        CancelBookingRequest request,
        CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.CancelByCustomerAsync(id, customerId, request, cancellationToken);
        return Success(result, "Đã hủy booking và xử lý tiền cọc theo chính sách.");
    }

    [Authorize(Roles = "Customer")]
    [HttpPost("{id:long}/accept-late-pickup")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> AcceptLatePickup(
        long id,
        CancellationToken cancellationToken)
    {
        var customerId = _currentUser.UserId!.Value;
        var result = await _bookingService.AcceptLatePickupAsync(id, customerId, cancellationToken);
        return Success(result, "Đã đăng ký chờ. Hệ thống sẽ tự bù giờ thuê nếu xe chuyến trước trả muộn.");
    }

    [Authorize(Roles = "Staff,Admin")]
    [HttpPost("{id:long}/staff-confirm-checkout")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> StaffConfirmCheckOut(
        long id, StaffConfirmCheckoutRequest request, CancellationToken ct)
        => Success(await _bookingService.StaffConfirmCheckOutAsync(id, _currentUser.UserId!.Value, request, ct));

    [Authorize(Roles = "Staff,Admin")]
    [HttpPost("{id:long}/resolve-restriction")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> ResolveRestriction(
        long id, ResolveRestrictedBookingRequest request, CancellationToken ct)
        => Success(await _bookingService.ResolveRestrictionAsync(id, _currentUser.UserId!.Value, request, ct));

    [Authorize(Roles = "Owner")]
    [HttpPost("{id:long}/owner-cancel")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> CancelByOwner(
        long id,
        CancelBookingRequest request,
        CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId!.Value;
        var result = await _bookingService.CancelByOwnerAsync(id, ownerId, request, cancellationToken);
        return Success(result, "Đã hủy booking và hoàn 100% tiền cọc cho khách hàng.");
    }

    [Authorize(Roles = "Owner")]
    [HttpPut("{id:long}/reject")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> Reject(
        long id,
        RejectBookingRequest request,
        CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId!.Value;
        var result = await _bookingService.RejectAsync(id, ownerId, request, cancellationToken);
        return Success(result, "Đã từ chối booking.");
    }

    [Authorize(Roles = "Owner")]
    [HttpPut("{id:long}/owner-complete")]
    [Obsolete("Dùng POST {id}/settlement (giải ngân escrow) để rõ nghĩa. Giữ lại để tương thích client cũ.")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> OwnerComplete(
        long id,
        CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId!.Value;
        var result = await _bookingService.RequestSettlementAsync(id, ownerId, cancellationToken);
        return Success(result, "Da giai ngan escrow booking.");
    }

    /// <summary>Giải ngân escrow sau Completed + 48h (tên rõ nghĩa, thay OwnerComplete dễ nhầm với xác nhận trả xe).</summary>
    [Authorize(Roles = "Owner")]
    [HttpPost("{id:long}/settlement")]
    public async Task<ActionResult<ApiResponse<BookingResponse>>> RequestSettlement(
        long id,
        CancellationToken cancellationToken)
    {
        var ownerId = _currentUser.UserId!.Value;
        var result = await _bookingService.RequestSettlementAsync(id, ownerId, cancellationToken);
        return Success(result, "Da giai ngan escrow booking.");
    }

    private bool IsStaffOrAdmin()
        => User.IsInRole("Staff") || User.IsInRole("Admin");

    private static string? ValidateInspectionImages(List<IFormFile>? images)
    {
        if (images is null || images.Count == 0)
        {
            return "Cần tải lên ít nhất 1 ảnh bàn giao.";
        }

        if (images.Count > InspectionPhotoRules.MaxPhotos)
        {
            return "Chỉ được tải tối đa 20 ảnh bàn giao.";
        }

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
        const int maxSize = 5 * 1024 * 1024;

        foreach (var image in images)
        {
            if (image.Length == 0)
            {
                return "Ảnh bàn giao không được rỗng.";
            }

            if (image.Length > maxSize)
            {
                return "Mỗi ảnh bàn giao phải dưới 5MB.";
            }

            var extension = Path.GetExtension(image.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(extension))
            {
                return "Chỉ hỗ trợ ảnh JPG, PNG hoặc WebP.";
            }
        }

        return null;
    }

    private static string? ValidatePhotoCategories(int imageCount, List<string>? categories)
    {
        if (categories is null || categories.Count == 0) return null;
        if (categories.Count != imageCount) return "Nhãn góc chụp phải khớp số lượng ảnh.";
        return categories.Any(category => !InspectionPhotoRules.PhotoCategories.Contains(category))
            ? "Góc chụp ảnh không hợp lệ." : null;
    }

    private static DateTime? ParseCapturedAt(List<string>? values, int index)
    {
        if (values is null || index >= values.Count) return null;
        return DateTime.TryParse(values[index], null, DateTimeStyles.RoundtripKind, out var parsed) ? parsed : null;
    }
}

public sealed record OwnerReceiptRequest(bool HasDamages = false, string? DamageNote = null);
