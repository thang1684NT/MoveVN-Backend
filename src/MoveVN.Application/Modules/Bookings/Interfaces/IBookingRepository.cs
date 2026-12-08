using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Reviews.DTOs;

namespace MoveVN.Application.Modules.Bookings.Interfaces;


public interface IBookingRepository
{
    Task<AccountReviewPageResponse> GetAccountReviewsAsync(long userId, AccountReviewQuery query, CancellationToken cancellationToken = default)
        => throw new NotSupportedException();
    Task<BookingOperationsSummary> GetOperationsSummaryAsync(DateTime asOfUtc, CancellationToken ct = default)
        => throw new NotSupportedException();
    Task<BookingRestriction> GetRestrictionAsync(Booking booking, CancellationToken ct);
    Task<Booking?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<OwnerFinancialAlerts> GetOwnerFinancialAlertsAsync(long ownerId, CancellationToken ct = default)
        => Task.FromResult(new OwnerFinancialAlerts(0, 0, 0));
    Task<List<Booking>> FindAsync(System.Linq.Expressions.Expression<Func<Booking, bool>> predicate, CancellationToken cancellationToken = default);
    Task AddAsync(Booking booking, CancellationToken cancellationToken = default);
    Task AddSurchargeTermsAsync(IEnumerable<BookingSurchargeTerm> terms, CancellationToken cancellationToken = default);
    Task<List<VehicleSurchargePolicy>> GetActiveSurchargePoliciesAsync(long vehicleId, CancellationToken cancellationToken = default);
    Task<List<BookingSurchargeTerm>> GetSurchargeTermsAsync(long bookingId, CancellationToken cancellationToken = default);
    Task AddSurchargeAsync(BookingSurcharge surcharge, CancellationToken cancellationToken = default);
    Task<List<BookingSurcharge>> GetSurchargesAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<BookingPricingDetail>> GetPricingDetailsAsync(long bookingId, CancellationToken cancellationToken = default);
    Task AddPricingDetailsAsync(IEnumerable<BookingPricingDetail> details, CancellationToken cancellationToken = default);
    Task<int> RemovePricingDetailsAfterAsync(long bookingId, DateOnly afterDate, CancellationToken cancellationToken = default);
    void Update(Booking booking);
    Task<bool> HasOverlapAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default);
    Task<bool> HasCommittedOverlapAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default)
        => HasOverlapAsync(vehicleId, startDate, endDate, excludeBookingId, cancellationToken);
    Task<List<Booking>> GetOverlappingBookingsAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default);
    Task<Vehicle?> GetVehicleByIdAsync(long vehicleId, CancellationToken cancellationToken = default);
    Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<TrustScore?> GetTrustScoreByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    Task BumpTrustPenaltyAsync(long userId, int penaltyCount, CancellationToken cancellationToken = default);
    Task ReturnPromotionUsageAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<BookingCustomerReviewStats> GetOwnerReviewStatsForCustomerAsync(long customerId, CancellationToken cancellationToken = default);
    Task<int> CountActiveBookingsByCustomerAsync(long customerId, long? excludeBookingId = null, CancellationToken cancellationToken = default);
    Task<int> CountRecentBookingsByCustomerAsync(long customerId, DateTime since, long? excludeBookingId = null, CancellationToken cancellationToken = default);
    Task<VehicleModelVariant?> GetVariantByIdAsync(int variantId, CancellationToken cancellationToken = default);
    Task<bool> IsLicenseClassCompatibleAsync(string licenseClassCode, int requiredLicenseClassId, CancellationToken cancellationToken = default);
    Task<string?> GetLicenseClassCodeByIdAsync(int licenseClassId, CancellationToken cancellationToken = default);
    Task AddStatusHistoryAsync(BookingStatusHistory history, CancellationToken cancellationToken = default);
    Task<List<BookingStatusHistoryDto>> GetStatusHistoryAsync(long bookingId, CancellationToken cancellationToken = default);
    Task AddInspectionReportAsync(InspectionReport report, CancellationToken cancellationToken = default);
    Task AddInspectionRevisionAsync(InspectionReportRevision revision, CancellationToken ct = default) => throw new NotSupportedException();
    Task<List<InspectionReportRevision>> GetInspectionRevisionsAsync(long reportId, CancellationToken ct = default) => Task.FromResult(new List<InspectionReportRevision>());
    Task AddCheckInOutImageAsync(CheckInOutImage image, CancellationToken cancellationToken = default);
    Task<bool> HasInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default);
    Task<InspectionReport?> GetInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default);
    Task<List<InspectionReport>> GetInspectionReportsAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<CheckInOutImage>> GetCheckInOutImagesAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetByCustomerPagedAsync(long customerId, BookingListRequest request, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetByOwnerPagedAsync(long ownerId, BookingListRequest request, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetAllPagedAsync(BookingListRequest request, CancellationToken cancellationToken = default);
    Task<List<Booking>> GetExpiredPendingAsync(DateTime threshold, CancellationToken cancellationToken = default);
    Task<List<Booking>> GetExpiredApprovedAsync(DateTime now, CancellationToken cancellationToken = default);
    Task<List<Booking>> GetOverdueDepositPaidAsync(DateTime threshold, CancellationToken cancellationToken = default);
    Task<List<Booking>> GetCompletedWithHeldEscrowAsync(int batchSize, CancellationToken cancellationToken = default);
        Task<List<Booking>> GetReturnedAwaitingReceiptAsync(DateTime threshold, int batchSize, CancellationToken cancellationToken = default);

    /// <summary>
    /// Booking Returning (đã có biên bản trả) nhưng khách không xác nhận, không có thay đổi
    /// nào trong khoảng thời gian chờ. Dùng cho job tự xác nhận biên bản trả thay khách.
    /// </summary>
    Task<List<Booking>> GetReturningAwaitingCustomerConfirmAsync(DateTime threshold, int batchSize, CancellationToken cancellationToken = default)
        => Task.FromResult(new List<Booking>());

    /// <summary>
    /// Gateway của giao dịch cọc hoàn tất gần nhất ("PayOS"/"Wallet"); null nếu chưa thanh toán cọc.
    /// </summary>
    Task<string?> GetDepositPaymentMethodAsync(long bookingId, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    /// <summary>
    /// Booking đã quyết toán escrow (không còn Held) nhưng phí nền tảng chưa ghi được vào ví sàn
    /// (ví nền tảng lỗi cấu hình, job chết giữa chừng...). Dùng cho job đối soát thu lại phí.
    /// </summary>
    Task<List<Booking>> GetSettledWithPendingPlatformFeeAsync(int batchSize, CancellationToken cancellationToken = default)
        => Task.FromResult(new List<Booking>());
    Task AddReviewAsync(Review review, CancellationToken cancellationToken = default);
    Task<Review?> GetReviewByIdAsync(long reviewId, CancellationToken cancellationToken = default);
    Task AddReviewReplyAsync(ReviewReply reply, CancellationToken cancellationToken = default);
    Task SaveReviewReplyAsync(CancellationToken cancellationToken = default);
    Task<List<Review>> GetReviewsByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<Review>> GetReviewsByVehicleIdAsync(long vehicleId, CancellationToken cancellationToken = default);
    Task<(int Total, decimal? AverageRating)> GetPublicReviewStatsByRevieweeIdAsync(long revieweeId, CancellationToken cancellationToken = default);
    Task<(int Total, decimal? AverageRating)> GetPublicReviewStatsByRevieweeIdAndRoleAsync(long revieweeId, bool revieweeIsOwner, CancellationToken cancellationToken = default)
        => Task.FromResult<(int Total, decimal? AverageRating)>((0, null));
    Task<List<Review>> GetRecentPublicReviewsByRevieweeIdAsync(long revieweeId, int take, CancellationToken cancellationToken = default);
    Task<Dictionary<int, int>> GetPublicReviewRatingCountsByRevieweeIdAndRoleAsync(long revieweeId, bool revieweeIsOwner, CancellationToken cancellationToken = default)
        => Task.FromResult(new Dictionary<int, int>());
    Task<(int Total, List<Review> Reviews)> GetPublicReviewsByRevieweeIdAndRoleAsync(
        long revieweeId, bool revieweeIsOwner, int skip, int take, byte? rating, string sort,
        CancellationToken cancellationToken = default)
        => Task.FromResult<(int Total, List<Review> Reviews)>((0, []));
    Task<bool> HasReviewAsync(long bookingId, long reviewerId, CancellationToken cancellationToken = default);
    Task<int> CountCompletedTripsAsOwnerAsync(long ownerId, CancellationToken cancellationToken = default);
    Task<int> CountCompletedTripsAsCustomerAsync(long customerId, CancellationToken cancellationToken = default);
    Task<DateOnly?> GetNextAvailableDateAsync(long vehicleId, DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default);
    Task<bool> HasOpenSupportAsync(long bookingId, CancellationToken cancellationToken = default) => Task.FromResult(false);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
