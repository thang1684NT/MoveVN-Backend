using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Reviews.DTOs;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

public partial class BookingRepository
{
    public async Task<AccountReviewPageResponse> GetAccountReviewsAsync(
        long userId, AccountReviewQuery query, CancellationToken cancellationToken = default)
    {
        var written = query.Direction == "written";
        var reviews = from review in _context.Reviews.AsNoTracking()
                      join booking in _context.Bookings.AsNoTracking() on review.BookingId equals booking.Id
                      where review.IsPublic && booking.Status == "Completed"
                          && (written ? review.ReviewerId == userId : review.RevieweeId == userId)
                          && ((review.ReviewerId == booking.CustomerId && review.RevieweeId == booking.OwnerId)
                              || (review.ReviewerId == booking.OwnerId && review.RevieweeId == booking.CustomerId))
                      select new { Review = review, Booking = booking };

        if (query.Role == "owner")
            reviews = reviews.Where(item => item.Booking.OwnerId == userId);
        else if (query.Role == "customer")
            reviews = reviews.Where(item => item.Booking.CustomerId == userId);

        var ratingGroups = await reviews
            .GroupBy(item => item.Review.Rating)
            .Select(group => new { Rating = group.Key, Count = group.Count() })
            .ToListAsync(cancellationToken);
        var ratingCounts = Enumerable.Range(1, 5).ToDictionary(
            star => star, star => ratingGroups.FirstOrDefault(group => group.Rating == star)?.Count ?? 0);
        var totalReviews = ratingGroups.Sum(group => group.Count);
        decimal? averageRating = totalReviews == 0 ? null
            : Math.Round(ratingGroups.Sum(group => (decimal)group.Rating * group.Count) / totalReviews, 1);

        if (query.Rating.HasValue)
            reviews = reviews.Where(item => item.Review.Rating == query.Rating.Value);

        var total = query.Rating.HasValue ? ratingCounts.GetValueOrDefault(query.Rating.Value) : totalReviews;
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 20);
        var skip = (int)Math.Min((long)(page - 1) * pageSize, int.MaxValue);
        var pageQuery = reviews.OrderByDescending(item => item.Review.CreatedAt)
            .ThenByDescending(item => item.Review.Id).Skip(skip).Take(pageSize);

        var items = await (
            from item in pageQuery
            join reviewer in _context.Users on item.Review.ReviewerId equals reviewer.Id into reviewers
            from reviewer in reviewers.DefaultIfEmpty()
            join reviewee in _context.Users on item.Review.RevieweeId equals reviewee.Id into reviewees
            from reviewee in reviewees.DefaultIfEmpty()
            join vehicle in _context.Vehicles on item.Booking.VehicleId equals vehicle.Id into vehicles
            from vehicle in vehicles.DefaultIfEmpty()
            join replier in _context.Users on (item.Review.Reply == null ? (long?)null : item.Review.Reply!.ReplierId) equals (long?)replier.Id into repliers
            from replier in repliers.DefaultIfEmpty()
            orderby item.Review.CreatedAt descending, item.Review.Id descending
            select new AccountReviewResponse
            {
                Id = item.Review.Id,
                BookingId = item.Booking.Id,
                BookingCode = item.Booking.BookingCode,
                BookingRole = item.Booking.OwnerId == userId ? "Owner" : "Customer",
                ReviewerId = item.Review.ReviewerId,
                ReviewerName = reviewer == null ? "Người dùng MoveVN" : reviewer.FullName,
                ReviewerAvatar = reviewer == null ? null : reviewer.AvatarUrl,
                RevieweeId = item.Review.RevieweeId,
                RevieweeName = reviewee == null ? "Người dùng MoveVN" : reviewee.FullName,
                RevieweeAvatar = reviewee == null ? null : reviewee.AvatarUrl,
                VehicleId = item.Booking.VehicleId,
                VehicleName = vehicle == null ? null : vehicle.Brand.Name + " " + vehicle.Model.Name + " " + vehicle.Year,
                ReviewType = item.Review.ReviewerId == item.Booking.CustomerId ? "Customer" : "Owner",
                Rating = item.Review.Rating,
                CleanlinessScore = item.Review.CleanlinessScore,
                AccuracyScore = item.Review.AccuracyScore,
                SupportScore = item.Review.SupportScore,
                Comment = item.Review.Comment,
                CreatedAt = item.Review.CreatedAt,
                Reply = item.Review.Reply == null ? null : new ReviewReplyResponse
                {
                    Id = item.Review.Reply!.Id,
                    ReviewId = item.Review.Id,
                    ReplierId = item.Review.Reply!.ReplierId,
                    ReplierName = replier == null ? "Người dùng MoveVN" : replier.FullName,
                    ReplierAvatar = replier == null ? null : replier.AvatarUrl,
                    Comment = item.Review.Reply!.Comment,
                    CreatedAt = item.Review.Reply!.CreatedAt,
                    UpdatedAt = item.Review.Reply!.UpdatedAt,
                    Version = item.Review.Reply!.Version,
                },
            }).ToListAsync(cancellationToken);

        return new AccountReviewPageResponse
        {
            Items = items,
            TotalCount = total,
            Page = page,
            PageSize = pageSize,
            TotalReviews = totalReviews,
            AverageRating = averageRating,
            RatingCounts = ratingCounts,
        };
    }
}
