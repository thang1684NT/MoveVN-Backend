using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Bookings.Interfaces;

public interface IBookingService
{
    Task<BookingOperationsSummary> GetOperationsSummaryAsync(CancellationToken ct = default)
        => throw new NotSupportedException();
    Task<OwnerFinancialAlerts> GetOwnerFinancialAlertsAsync(long ownerId, CancellationToken ct = default)
        => throw new NotSupportedException();
    Task<BookingResponse> CreateAsync(CreateBookingRequest request, long customerId, CancellationToken cancellationToken = default);
    Task<BookingResponse> GetByIdAsync(long bookingId, long userId, bool isStaffOrAdmin, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetMyBookingsAsync(long userId, BookingListRequest request, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetOwnerBookingsAsync(long ownerId, BookingListRequest request, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetAllBookingsAsync(BookingListRequest request, CancellationToken cancellationToken = default);
    Task<BookingResponse> ResolveRestrictionAsync(long bookingId, long staffId, ResolveRestrictedBookingRequest request, CancellationToken ct);
    Task<BookingResponse> ApproveAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default);
    Task<BookingResponse> RejectAsync(long bookingId, long ownerId, RejectBookingRequest request, CancellationToken cancellationToken = default);
    Task<BookingCancellationQuote> GetCancellationQuoteAsync(long bookingId, long customerId, CancellationToken cancellationToken = default);
    Task<BookingResponse> CancelByCustomerAsync(long bookingId, long customerId, CancelBookingRequest request, CancellationToken cancellationToken = default);
    Task<BookingResponse> CancelByOwnerAsync(long bookingId, long ownerId, CancelBookingRequest request, CancellationToken cancellationToken = default);
    /// <summary>Khách chấp nhận chờ khi xe chuyến trước trả muộn; hệ thống tự bù giờ thuê khi xe được bàn giao.</summary>
    Task<BookingResponse> AcceptLatePickupAsync(long bookingId, long customerId, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    Task<BookingResponse> CustomerReportReturnAsync(long bookingId, long customerId, CancellationToken cancellationToken = default);
    Task<BookingResponse> ReportOwnerNoShowAsync(long bookingId, long customerId, CancellationToken cancellationToken = default);
    [System.Obsolete("Dùng RequestSettlementAsync (giải ngân escrow) để rõ nghĩa. Giữ lại để tương thích client cũ.")]
    Task<BookingResponse> OwnerCompleteAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default);
    /// <summary>Giải ngân escrow sau khi cả 2 bên đã xác nhận + qua 48h chờ tranh chấp. Tên cũ OwnerComplete dễ nhầm với xác nhận trả xe.</summary>
    Task<BookingResponse> RequestSettlementAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default);
    Task<int> AutoReleaseCompletedEscrowAsync(int batchSize, CancellationToken cancellationToken = default);
    Task<int> AutoConfirmOwnerReceiptAsync(int batchSize, CancellationToken cancellationToken = default);
    /// <summary>Tự xác nhận biên bản trả thay khách cho booking Returning sau thời gian chờ (không tranh chấp/yêu cầu hỗ trợ đang mở).</summary>
    Task<int> AutoConfirmCustomerCheckoutAsync(int batchSize, CancellationToken cancellationToken = default);
    Task<bool> AutoConfirmInspectionAsync(long bookingId, string type, int expectedVersion, CancellationToken ct = default) => Task.FromResult(false);
    Task<InspectionReportResponse> CreateCheckInReportAsync(long bookingId, long ownerId, CreateInspectionReportRequest request, CancellationToken cancellationToken = default);
    Task<InspectionReportResponse> CreateCheckOutReportAsync(long bookingId, long ownerId, CreateInspectionReportRequest request, CancellationToken cancellationToken = default, bool staffAssisted = false);
    Task<BookingResponse> ConfirmCheckInAsync(long bookingId, long customerId, CancellationToken cancellationToken = default);
    Task<InspectionReportResponse> RequestCheckInRevisionAsync(long id, long customerId, CheckInReviewRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    Task<InspectionReportResponse> RequestCheckOutRevisionAsync(long id, long customerId, CheckInReviewRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    Task<BookingResponse> ConfirmCheckInVersionAsync(long id, long customerId, int expectedVersion, CancellationToken ct = default) => ConfirmCheckInAsync(id, customerId, ct);
    Task<BookingResponse> StaffConfirmCheckInAsync(long bookingId, long staffId, string overrideReason, CancellationToken cancellationToken = default);
    Task<BookingResponse> StaffConfirmCheckOutAsync(long bookingId, long staffId, StaffConfirmCheckoutRequest request, CancellationToken ct);
    Task<BookingResponse> ConfirmCheckOutAsync(long bookingId, long customerId, CancellationToken cancellationToken = default, int expectedVersion = 1);
    Task<BookingResponse> ConfirmCheckOutWithPaymentAsync(long id, long customerId, ConfirmCheckoutRequest request, CancellationToken ct = default)
        => request.PaymentMethod == "Wallet" ? ConfirmCheckOutAsync(id, customerId, ct, request.ExpectedVersion) : throw new NotSupportedException();
    Task<BookingResponse> SettleCheckoutSurchargesAsync(long id, long actorId, CheckoutPaymentRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    Task<InspectionReportResponse> AmendCheckoutAsync(long bookingId, long ownerId, AmendCheckoutRequest request, CancellationToken ct = default) => throw new NotSupportedException();
    Task<BookingResponse> OwnerConfirmReceiptAsync(long bookingId, long ownerId, CancellationToken cancellationToken = default);
    Task<List<InspectionReportResponse>> GetInspectionReportsAsync(long bookingId, long userId, bool isStaffOrAdmin, CancellationToken cancellationToken = default);
}
