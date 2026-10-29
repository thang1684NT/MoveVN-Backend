using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

public class BookingRepository : IBookingRepository
{
    public async Task AddInspectionRevisionAsync(InspectionReportRevision revision, CancellationToken ct = default)
        => await _context.Set<InspectionReportRevision>().AddAsync(revision, ct);
    public Task<List<InspectionReportRevision>> GetInspectionRevisionsAsync(long reportId, CancellationToken ct = default)
        => _context.Set<InspectionReportRevision>().AsNoTracking().Where(r => r.InspectionReportId == reportId)
            .OrderBy(r => r.Version).ToListAsync(ct);
    private readonly AppDbContext _context;

    public BookingRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<bool> HasOpenSupportAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.SupportTickets.AnyAsync(t => t.BookingId == bookingId && (t.Status == "Open" || t.Status == "InProgress"), cancellationToken);

    public async Task<Booking?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => await _context.Bookings.FirstOrDefaultAsync(b => b.Id == id, cancellationToken);

    public async Task<List<Booking>> FindAsync(System.Linq.Expressions.Expression<Func<Booking, bool>> predicate, CancellationToken cancellationToken = default)
        => await _context.Bookings.Where(predicate).ToListAsync(cancellationToken);

    public async Task AddAsync(Booking booking, CancellationToken cancellationToken = default)
        => await _context.Bookings.AddAsync(booking, cancellationToken);

    public async Task AddSurchargeTermsAsync(IEnumerable<BookingSurchargeTerm> terms, CancellationToken cancellationToken = default)
        => await _context.BookingSurchargeTerms.AddRangeAsync(terms, cancellationToken);

    public async Task<List<VehicleSurchargePolicy>> GetActiveSurchargePoliciesAsync(long vehicleId, CancellationToken cancellationToken = default)
        => await _context.VehicleSurchargePolicies
            .Where(p => p.VehicleId == vehicleId && p.IsActive)
            .ToListAsync(cancellationToken);

    public async Task<List<BookingSurchargeTerm>> GetSurchargeTermsAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.BookingSurchargeTerms
            .Where(t => t.BookingId == bookingId)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public async Task AddSurchargeAsync(BookingSurcharge surcharge, CancellationToken cancellationToken = default)
        => await _context.BookingSurcharges.AddAsync(surcharge, cancellationToken);

    public async Task<List<BookingSurcharge>> GetSurchargesAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.BookingSurcharges
            .Where(s => s.BookingId == bookingId)
            .ToListAsync(cancellationToken);

    public Task<List<BookingPricingDetail>> GetPricingDetailsAsync(long bookingId, CancellationToken cancellationToken = default)
        => _context.BookingPricingDetails.AsNoTracking()
            .Where(x => x.BookingId == bookingId)
            .OrderBy(x => x.RentalDate)
            .ToListAsync(cancellationToken);

    public async Task AddPricingDetailsAsync(IEnumerable<BookingPricingDetail> details, CancellationToken cancellationToken = default)
        => await _context.BookingPricingDetails.AddRangeAsync(details, cancellationToken);

    public async Task<int> RemovePricingDetailsAfterAsync(long bookingId, DateOnly afterDate, CancellationToken cancellationToken = default)
    {
        var toDelete = await _context.BookingPricingDetails
            .Where(x => x.BookingId == bookingId && x.RentalDate > afterDate)
            .ToListAsync(cancellationToken);
        if (toDelete.Count == 0)
            return 0;

        _context.BookingPricingDetails.RemoveRange(toDelete);
        return toDelete.Count;
    }

    public void Update(Booking booking)
        => _context.Bookings.Update(booking);

    public async Task<bool> HasOverlapAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default)
    {
        return await global::MoveVN.Infrastructure.Persistence.Repositories.VehicleAvailabilityQuery
            .UnavailableVehicleIds(_context, startDate, endDate, excludeBookingId)
            .AnyAsync(id => id == vehicleId, cancellationToken);
    }

    public async Task<List<Booking>> GetOverlappingBookingsAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default)
    {
        startDate = RentalAvailabilityRules.PreparationStart(RentalAvailabilityRules.InputToUtc(startDate));
        endDate = RentalAvailabilityRules.ReadyAt(RentalAvailabilityRules.InputToUtc(endDate));
        var query = _context.Bookings
            .Where(b => b.VehicleId == vehicleId
                && (b.Status == "Pending" || b.Status == "Approved")
                && b.StartDate < endDate
                && b.EndDate > startDate);

        if (excludeBookingId.HasValue)
            query = query.Where(b => b.Id != excludeBookingId.Value);

        return await query.ToListAsync(cancellationToken);
    }

    public Task<bool> HasCommittedOverlapAsync(long vehicleId, DateTime startDate, DateTime endDate, long? excludeBookingId = null, CancellationToken cancellationToken = default)
        => global::MoveVN.Infrastructure.Persistence.Repositories.VehicleAvailabilityQuery
            .UnavailableVehicleIds(_context, startDate, endDate, excludeBookingId, includeUnpaid: false)
            .AnyAsync(id => id == vehicleId, cancellationToken);

    public async Task<Vehicle?> GetVehicleByIdAsync(long vehicleId, CancellationToken cancellationToken = default)
        => await _context.Vehicles.FirstOrDefaultAsync(v => v.Id == vehicleId, cancellationToken);

    public async Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default)
        => await _context.CustomerProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

    public async Task<TrustScore?> GetTrustScoreByUserIdAsync(long userId, CancellationToken cancellationToken = default)
        => await _context.TrustScores.FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);

    public async Task BumpTrustPenaltyAsync(long userId, int penaltyCount, CancellationToken cancellationToken = default)
    {
        var trust = await _context.TrustScores.FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (trust is null)
        {
            _context.TrustScores.Add(new TrustScore
            {
                UserId = userId,
                Score = 50m,
                Tier = "New",
                CancellationCount = Math.Max(penaltyCount, 1),
                LastCalculatedAt = DateTime.UtcNow,
            });
        }
        else
        {
            trust.CancellationCount += Math.Max(penaltyCount, 1);
            trust.Score = Math.Max(trust.Score - 10m * Math.Max(penaltyCount, 1), 0m);
            trust.LastCalculatedAt = DateTime.UtcNow;
        }
    }

    public async Task ReturnPromotionUsageAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var usage = await _context.PromotionUsages
            .FirstOrDefaultAsync(u => u.BookingId == bookingId, cancellationToken);
        if (usage is null)
            return;

        var promo = await _context.Promotions
            .FirstOrDefaultAsync(p => p.Id == usage.PromotionId, cancellationToken);
        if (promo is not null)
        {
            if (promo.UsageCount > 0)
                promo.UsageCount--;
            promo.UpdatedAt = DateTime.UtcNow;
            _context.Promotions.Update(promo);
        }

        _context.PromotionUsages.Remove(usage);
    }

    public async Task<BookingCustomerReviewStats> GetOwnerReviewStatsForCustomerAsync(long customerId, CancellationToken cancellationToken = default)
    {
        var recentThreshold = DateTime.UtcNow.AddDays(-90);
        var reviews = await (
                from review in _context.Reviews
                join booking in _context.Bookings on review.BookingId equals booking.Id
                where booking.CustomerId == customerId
                    && booking.OwnerId == review.ReviewerId
                    && review.RevieweeId == customerId
                select new
                {
                    review.Rating,
                    review.CreatedAt
                })
            .ToListAsync(cancellationToken);

        return new BookingCustomerReviewStats
        {
            OwnerReviewCount = reviews.Count,
            OwnerAverageRating = reviews.Count == 0 ? null : reviews.Average(review => (decimal)review.Rating),
            OwnerLowRatingCount = reviews.Count(review => review.Rating <= 2),
            OwnerRecentLowRatingCount90Days = reviews.Count(review => review.Rating <= 2 && review.CreatedAt >= recentThreshold),
        };
    }

    public async Task<int> CountActiveBookingsByCustomerAsync(long customerId, long? excludeBookingId = null, CancellationToken cancellationToken = default)
    {
        var query = _context.Bookings
            .Where(b => b.CustomerId == customerId
                && b.Status != "Rejected"
                && b.Status != "Cancelled"
                && b.Status != "Completed");

        if (excludeBookingId.HasValue)
            query = query.Where(b => b.Id != excludeBookingId.Value);

        return await query.CountAsync(cancellationToken);
    }

    public async Task<int> CountRecentBookingsByCustomerAsync(long customerId, DateTime since, long? excludeBookingId = null, CancellationToken cancellationToken = default)
    {
        var query = _context.Bookings
            .Where(b => b.CustomerId == customerId
                && b.CreatedAt >= since
                && b.Status != "Rejected"
                && b.Status != "Cancelled"
                && b.Status != "Completed");

        if (excludeBookingId.HasValue)
            query = query.Where(b => b.Id != excludeBookingId.Value);

        return await query.CountAsync(cancellationToken);
    }

    public async Task<VehicleModelVariant?> GetVariantByIdAsync(int variantId, CancellationToken cancellationToken = default)
        => await _context.VehicleModelVariant.FirstOrDefaultAsync(v => v.Id == variantId, cancellationToken);

    public async Task<bool> IsLicenseClassCompatibleAsync(string licenseClassCode, int requiredLicenseClassId, CancellationToken cancellationToken = default)
    {
        // Chuỗi hạng lưu lúc xác minh là text thô từ OCR/nhập tay ("B2", "b2", "B2,C"...),
        // trong khi master dùng mã chuẩn ("B2_LEGACY"). Chuẩn hóa + mở rộng alias
        // giống luồng xác minh để không chặn oan (vd bằng B2 cũ thuê xe yêu cầu B2).
        var userCodes = DriverLicenseClassCodes.Expand(DriverLicenseClassCodes.Extract(licenseClassCode));
        if (userCodes.Count == 0)
        {
            return false;
        }

        var classes = await _context.DriverLicenseClasses
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var required = classes.FirstOrDefault(c => c.Id == requiredLicenseClassId);
        if (required is null)
        {
            return false;
        }

        // Cùng mã (kể cả alias cũ/mới) luôn tương thích, kể cả khi thiếu dòng pair trong DB.
        if (userCodes.Contains(DriverLicenseClassCodes.Normalize(required.Code)))
        {
            return true;
        }

        var userClassIds = classes
            .Where(c => userCodes.Contains(DriverLicenseClassCodes.Normalize(c.Code)))
            .Select(c => c.Id)
            .ToList();
        if (userClassIds.Count == 0)
        {
            return false;
        }

        return await _context.DriverLicenseClassCompatibility
            .AnyAsync(c => userClassIds.Contains(c.LicenseClassId) && c.AllowedRequiredLicenseClassId == requiredLicenseClassId, cancellationToken);
    }

    public async Task<string?> GetLicenseClassCodeByIdAsync(int licenseClassId, CancellationToken cancellationToken = default)
        => await _context.DriverLicenseClasses
            .AsNoTracking()
            .Where(lc => lc.Id == licenseClassId)
            .Select(lc => lc.Code)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task AddStatusHistoryAsync(BookingStatusHistory history, CancellationToken cancellationToken = default)
        => await _context.BookingStatusHistory.AddAsync(history, cancellationToken);

    public async Task<List<BookingStatusHistoryDto>> GetStatusHistoryAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.BookingStatusHistory
            .Where(h => h.BookingId == bookingId)
            .OrderBy(h => h.CreatedAt)
            .Select(h => new BookingStatusHistoryDto
            {
                FromStatus = h.FromStatus,
                ToStatus = h.ToStatus,
                ChangedBy = h.ChangedBy,
                Note = h.Note,
                CreatedAt = h.CreatedAt,
            })
            .ToListAsync(cancellationToken);

    public async Task AddInspectionReportAsync(InspectionReport report, CancellationToken cancellationToken = default)
        => await _context.InspectionReports.AddAsync(report, cancellationToken);

    public async Task AddCheckInOutImageAsync(CheckInOutImage image, CancellationToken cancellationToken = default)
        => await _context.CheckInOutImages.AddAsync(image, cancellationToken);

    public async Task<bool> HasInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default)
        => await _context.InspectionReports.AnyAsync(report => report.BookingId == bookingId && report.Type == type, cancellationToken);

    public async Task<InspectionReport?> GetInspectionReportAsync(long bookingId, string type, CancellationToken cancellationToken = default)
        => await _context.InspectionReports
            .Where(report => report.BookingId == bookingId && report.Type == type)
            .OrderByDescending(report => report.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<InspectionReport>> GetInspectionReportsAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.InspectionReports
            .Where(report => report.BookingId == bookingId)
            .OrderByDescending(report => report.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<List<CheckInOutImage>> GetCheckInOutImagesAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.CheckInOutImages
            .Where(image => image.BookingId == bookingId)
            .OrderBy(image => image.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetByCustomerPagedAsync(long customerId, BookingListRequest request, CancellationToken cancellationToken = default)
    {
        var query = _context.Bookings.Where(b => b.CustomerId == customerId);

        query = BookingListFilter.Apply(query, request);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await _context.ToResponse(query)
            .OrderByDescending(b => b.CreatedAt)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        await _context.FillNamesAsync(items, cancellationToken);

        return (items, totalCount);
    }

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetByOwnerPagedAsync(long ownerId, BookingListRequest request, CancellationToken cancellationToken = default)
    {
        var query = _context.Bookings.Where(b => b.OwnerId == ownerId);

        query = BookingListFilter.Apply(query, request);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await _context.ToResponse(query)
            .OrderByDescending(b => b.CreatedAt)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        await _context.FillNamesAsync(items, cancellationToken);

        return (items, totalCount);
    }

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetAllPagedAsync(BookingListRequest request, CancellationToken cancellationToken = default)
    {
        var query = _context.Bookings.AsQueryable();

        query = BookingListFilter.Apply(query, request);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await _context.ToResponse(query)
            .OrderByDescending(b => b.CreatedAt)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        await _context.FillNamesAsync(items, cancellationToken);

        return (items, totalCount);
    }

    public async Task<List<Booking>> GetExpiredPendingAsync(DateTime threshold, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.Status == "Pending" && b.CreatedAt < threshold)
            .ToListAsync(cancellationToken);

    public async Task<List<Booking>> GetExpiredApprovedAsync(DateTime now, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.Status == "Approved"
                && ((b.PaymentDueAt.HasValue && b.PaymentDueAt <= now)
                    || (!b.PaymentDueAt.HasValue && b.StartDate <= now)))
            .OrderBy(b => b.PaymentDueAt)
            .ToListAsync(cancellationToken);

    public async Task<List<Booking>> GetOverdueDepositPaidAsync(DateTime threshold, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.Status == "DepositPaid" && b.StartDate < threshold)
            .OrderBy(b => b.StartDate)
            .ToListAsync(cancellationToken);

    public async Task<List<Booking>> GetCompletedWithHeldEscrowAsync(int batchSize, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.Status == "Completed" && b.EscrowStatus == "Held")
            .OrderBy(b => b.EscrowHeldAt)
            .ThenBy(b => b.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    public async Task<List<Booking>> GetReturnedAwaitingReceiptAsync(DateTime threshold, int batchSize, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.Status == "Returned"
                && b.ReturnedAt.HasValue
                && b.ReturnedAt < threshold
                && !b.CompletedAt.HasValue)
            .OrderBy(b => b.ReturnedAt)
            .ThenBy(b => b.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    public async Task<List<Booking>> GetReturningAwaitingCustomerConfirmAsync(DateTime threshold, int batchSize, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.Status == "Returning" && b.UpdatedAt < threshold)
            .OrderBy(b => b.UpdatedAt)
            .ThenBy(b => b.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    public async Task<string?> GetDepositPaymentMethodAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Payments.AsNoTracking()
            .Where(p => p.BookingId == bookingId && p.Type == "BookingDeposit" && p.Status == PaymentStatus.Paid)
            .OrderByDescending(p => p.PaidAt)
            .Select(p => p.Gateway)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<Booking>> GetSettledWithPendingPlatformFeeAsync(int batchSize, CancellationToken cancellationToken = default)
        => await _context.Bookings
            .Where(b => b.EscrowSettledAt != null
                && b.EscrowStatus != "Held"
                && ((b.EscrowStatus == "Released" && b.PlatformFee > 0)
                    || (b.EscrowStatus != "Released" && b.CancellationPlatformFee > 0))
                && !_context.WalletTransactions.Any(t =>
                    t.IdempotencyKey == "booking_platform_fee_" + b.Id
                    || t.IdempotencyKey == "booking_cancel_platform_fee_" + b.Id))
            .OrderBy(b => b.EscrowSettledAt)
            .ThenBy(b => b.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

    public async Task AddReviewAsync(Review review, CancellationToken cancellationToken = default)
        => await _context.Reviews.AddAsync(review, cancellationToken);

    public async Task<Review?> GetReviewByIdAsync(long reviewId, CancellationToken cancellationToken = default)
        => await _context.Reviews
            .Include(review => review.Reply)
            .FirstOrDefaultAsync(review => review.Id == reviewId, cancellationToken);

    public async Task AddReviewReplyAsync(ReviewReply reply, CancellationToken cancellationToken = default)
        => await _context.ReviewReplies.AddAsync(reply, cancellationToken);

    public async Task SaveReviewReplyAsync(CancellationToken cancellationToken = default)
    {
        try { await _context.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateConcurrencyException)
        {
            throw new MoveVN.Application.Common.Exceptions.AppException(MoveVN.Application.Common.Errors.ErrorCode.REVIEW_REPLY_CONFLICT);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505", ConstraintName: "IX_ReviewReplies_review_id" })
        {
            throw new MoveVN.Application.Common.Exceptions.AppException(MoveVN.Application.Common.Errors.ErrorCode.REVIEW_REPLY_CONFLICT);
        }
    }

    public async Task<List<Review>> GetReviewsByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.Reviews
            .Include(review => review.Reply)
            .Where(r => r.BookingId == bookingId && r.IsPublic)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<List<Review>> GetReviewsByVehicleIdAsync(long vehicleId, CancellationToken cancellationToken = default)
        => await _context.Reviews
            .Include(review => review.Reply)
            .Where(r => r.VehicleId == vehicleId && r.IsPublic)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

    public async Task<(int Total, decimal? AverageRating)> GetPublicReviewStatsByRevieweeIdAsync(long revieweeId, CancellationToken cancellationToken = default)
    {
        var query = _context.Reviews
            .Where(r => r.RevieweeId == revieweeId && r.IsPublic);

        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
        {
            return (0, null);
        }

        var average = await query.AverageAsync(r => (decimal)r.Rating, cancellationToken);
        return (total, Math.Round(average, 1));
    }

    public async Task<(int Total, decimal? AverageRating)> GetPublicReviewStatsByRevieweeIdAndRoleAsync(
        long revieweeId, bool revieweeIsOwner, CancellationToken cancellationToken = default)
    {
        var query = _context.Reviews.Where(r => r.RevieweeId == revieweeId && r.IsPublic);
        query = revieweeIsOwner
            ? query.Where(r => _context.Bookings.Any(b => b.Id == r.BookingId && b.OwnerId == revieweeId))
            : query.Where(r => _context.Bookings.Any(b => b.Id == r.BookingId && b.CustomerId == revieweeId));

        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
            return (0, null);

        var average = await query.AverageAsync(r => (decimal)r.Rating, cancellationToken);
        return (total, Math.Round(average, 1));
    }

    public async Task<List<Review>> GetRecentPublicReviewsByRevieweeIdAsync(long revieweeId, int take, CancellationToken cancellationToken = default)
        => await _context.Reviews
            .Include(review => review.Reply)
            .Where(r => r.RevieweeId == revieweeId && r.IsPublic)
            .OrderByDescending(r => r.CreatedAt)
            .Take(take)
            .ToListAsync(cancellationToken);

    public async Task<Dictionary<int, int>> GetPublicReviewRatingCountsByRevieweeIdAndRoleAsync(
        long revieweeId, bool revieweeIsOwner, CancellationToken cancellationToken = default)
    {
        var query = _context.Reviews.Where(r => r.RevieweeId == revieweeId && r.IsPublic);
        query = revieweeIsOwner
            ? query.Where(r => _context.Bookings.Any(b => b.Id == r.BookingId && b.OwnerId == revieweeId))
            : query.Where(r => _context.Bookings.Any(b => b.Id == r.BookingId && b.CustomerId == revieweeId));

        var groups = await query
            .GroupBy(r => r.Rating)
            .Select(group => new { Rating = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);

        return groups.ToDictionary(group => (int)group.Rating, group => group.Count);
    }

    public async Task<(int Total, List<Review> Reviews)> GetPublicReviewsByRevieweeIdAndRoleAsync(
        long revieweeId, bool revieweeIsOwner, int skip, int take, byte? rating, string sort,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Reviews.Where(r => r.RevieweeId == revieweeId && r.IsPublic);
        query = revieweeIsOwner
            ? query.Where(r => _context.Bookings.Any(b => b.Id == r.BookingId && b.OwnerId == revieweeId))
            : query.Where(r => _context.Bookings.Any(b => b.Id == r.BookingId && b.CustomerId == revieweeId));

        if (rating.HasValue)
            query = query.Where(r => r.Rating == rating.Value);

        var total = await query.CountAsync(cancellationToken);
        IOrderedQueryable<Review> ordered = sort switch
        {
            "highest" => query.OrderByDescending(r => r.Rating).ThenByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id),
            "lowest" => query.OrderBy(r => r.Rating).ThenByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id),
            _ => query.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id),
        };

        var reviews = await ordered
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

        return (total, reviews);
    }

    public Task<bool> HasReviewAsync(long bookingId, long reviewerId, CancellationToken cancellationToken = default)
        => _context.Reviews.AnyAsync(r => r.BookingId == bookingId && r.ReviewerId == reviewerId, cancellationToken);

    public Task<int> CountCompletedTripsAsOwnerAsync(long ownerId, CancellationToken cancellationToken = default)
        => _context.Bookings
            .Where(b => b.OwnerId == ownerId && b.Status == "Completed")
            .CountAsync(cancellationToken);

    public Task<int> CountCompletedTripsAsCustomerAsync(long customerId, CancellationToken cancellationToken = default)
        => _context.Bookings
            .Where(b => b.CustomerId == customerId && b.Status == "Completed")
            .CountAsync(cancellationToken);

    public async Task<DateOnly?> GetNextAvailableDateAsync(long vehicleId, DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default)
    {
        startDate = RentalAvailabilityRules.InputToUtc(startDate);
        endDate = RentalAvailabilityRules.InputToUtc(endDate);
        var (startOnly, endOnly) = RentalAvailabilityRules.OccupiedDates(startDate, endDate);
        var bufferedStart = RentalAvailabilityRules.PreparationStart(startDate);
        var bufferedEnd = RentalAvailabilityRules.ReadyAt(endDate);

        var blockedEnd = await _context.BlockedDates
            .Where(bd => bd.VehicleId == vehicleId && bd.StartDate <= endOnly && bd.EndDate >= startOnly)
            .OrderByDescending(bd => bd.EndDate)
            .Select(bd => (DateOnly?)bd.EndDate)
            .FirstOrDefaultAsync(cancellationToken);

        var bookingEnd = await _context.Bookings
            .Where(b => b.VehicleId == vehicleId)
            .Select(b => new
            {
                b.Status, b.StartDate,
                EndDate = RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status)
                    ? (_context.InspectionReports.Where(r => r.BookingId == b.Id && r.Type == "CheckOut")
                        .Select(r => r.ActualReturnAt).FirstOrDefault() ?? b.EndDate)
                    : b.EndDate
            })
            .Where(b => ((RentalAvailabilityRules.BlockingStatuses.Contains(b.Status)
                        && b.StartDate < bufferedEnd && b.EndDate > bufferedStart)
                    || (RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status)
                        && b.EndDate < endDate && b.EndDate > bufferedStart)))
            .OrderByDescending(b => b.EndDate)
            .Select(b => (DateTime?)b.EndDate)
            .FirstOrDefaultAsync(cancellationToken);

        var blockedReady = blockedEnd?.AddDays(1);
        var bookingReady = bookingEnd.HasValue
            ? (DateOnly?)RentalAvailabilityRules.VietnamDate(RentalAvailabilityRules.ReadyAt(bookingEnd.Value)) : null;
        return blockedReady.HasValue && bookingReady.HasValue
            ? (blockedReady > bookingReady ? blockedReady : bookingReady)
            : blockedReady ?? bookingReady;
    }

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => await _context.SaveChangesAsync(cancellationToken);
}
