using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Reviews.DTOs;
using MoveVN.Application.Modules.Reviews.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;

namespace MoveVN.Application.Modules.Reviews.Services;

public class ReviewService : IReviewService
{
    private readonly IBookingRepository _repo;
    private readonly IUserRepository _userRepo;
    private readonly INotificationService _notificationService;
    private readonly ILogger<ReviewService> _logger;

    public ReviewService(IBookingRepository repo, IUserRepository userRepo, INotificationService notificationService, ILogger<ReviewService> logger)
    {
        _repo = repo;
        _userRepo = userRepo;
        _notificationService = notificationService;
        _logger = logger;
    }

    public Task<AccountReviewPageResponse> GetMineAsync(long userId, AccountReviewQuery query, CancellationToken cancellationToken = default)
    {
        if (query.Direction is not ("received" or "written"))
            throw new ValidationException(new[] { "Loại danh sách đánh giá không hợp lệ." });
        if (query.Role is not (null or "owner" or "customer"))
            throw new ValidationException(new[] { "Vai trò đánh giá không hợp lệ." });
        if (query.Rating is < 1 or > 5)
            throw new ValidationException(new[] { "Điểm đánh giá phải từ 1 đến 5." });

        return _repo.GetAccountReviewsAsync(userId, new AccountReviewQuery
        {
            Direction = query.Direction,
            Role = query.Role,
            Rating = query.Rating,
            Page = Math.Max(1, query.Page),
            PageSize = Math.Clamp(query.PageSize, 1, 20),
        }, cancellationToken);
    }

    public async Task<ReviewResponse> CreateCustomerReviewAsync(long bookingId, long customerId, CreateReviewRequest request, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(new[] { "Bạn không có quyền đánh giá booking này." });

        if (booking.Status != "Completed")
            throw new ValidationException(new[] { "Chỉ có thể đánh giá sau khi chuyến đi hoàn thành." });

        if (request.Rating < 1 || request.Rating > 5)
            throw new ValidationException(new[] { "Điểm đánh giá phải từ 1 đến 5." });

        var alreadyReviewed = await _repo.HasReviewAsync(bookingId, customerId, cancellationToken);
        if (alreadyReviewed)
            throw new ValidationException(new[] { "Bạn đã đánh giá booking này rồi." });

        var review = new Review
        {
            BookingId = bookingId,
            ReviewerId = customerId,
            RevieweeId = booking.OwnerId,
            VehicleId = booking.VehicleId,
            Rating = request.Rating,
            CleanlinessScore = request.CleanlinessScore,
            AccuracyScore = request.AccuracyScore,
            SupportScore = request.SupportScore,
            Comment = request.Comment,
            IsPublic = true,
            CreatedAt = DateTime.UtcNow,
        };

        await _repo.AddReviewAsync(review, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        return await MapAsync(review, "Customer", cancellationToken);
    }

    public async Task<ReviewResponse> CreateOwnerReviewAsync(long bookingId, long ownerId, CreateReviewRequest request, CancellationToken cancellationToken = default)
    {
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(new[] { "Bạn không có quyền đánh giá booking này." });

        if (booking.Status != "Completed")
            throw new ValidationException(new[] { "Chỉ có thể đánh giá sau khi chuyến đi hoàn thành." });

        if (request.Rating < 1 || request.Rating > 5)
            throw new ValidationException(new[] { "Điểm đánh giá phải từ 1 đến 5." });

        var alreadyReviewed = await _repo.HasReviewAsync(bookingId, ownerId, cancellationToken);
        if (alreadyReviewed)
            throw new ValidationException(new[] { "Bạn đã đánh giá booking này rồi." });

        var review = new Review
        {
            BookingId = bookingId,
            ReviewerId = ownerId,
            RevieweeId = booking.CustomerId,
            VehicleId = null,
            Rating = request.Rating,
            Comment = request.Comment,
            IsPublic = true,
            CreatedAt = DateTime.UtcNow,
        };

        await _repo.AddReviewAsync(review, cancellationToken);
        await _repo.SaveChangesAsync(cancellationToken);

        return await MapAsync(review, "Owner", cancellationToken);
    }

    public async Task<List<ReviewResponse>> GetBookingReviewsAsync(long bookingId, CancellationToken cancellationToken = default)
    {
        var reviews = await _repo.GetReviewsByBookingIdAsync(bookingId, cancellationToken);
        if (reviews.Count == 0) return [];
        var booking = await _repo.GetByIdAsync(bookingId, cancellationToken);
        return await MapManyAsync(reviews, review => booking?.CustomerId == review.ReviewerId ? "Customer" : "Owner", cancellationToken);
    }

    public async Task<List<ReviewResponse>> GetVehicleReviewsAsync(long vehicleId, CancellationToken cancellationToken = default)
    {
        var reviews = await _repo.GetReviewsByVehicleIdAsync(vehicleId, cancellationToken);
        return await MapManyAsync(reviews, _ => "Customer", cancellationToken);
    }

    public async Task<bool> HasReviewedAsync(long bookingId, long userId, CancellationToken cancellationToken = default)
        => await _repo.HasReviewAsync(bookingId, userId, cancellationToken);

    public async Task<ReviewResponse> ReplyAsync(long reviewId, long userId, ReviewReplyRequest request, CancellationToken cancellationToken = default)
    {
        var review = await _repo.GetReviewByIdAsync(reviewId, cancellationToken)
            ?? throw new NotFoundException("Đánh giá không tồn tại.");

        if (!review.IsPublic)
            throw new ValidationException(new[] { "Chỉ có thể phản hồi đánh giá công khai." });

        if (review.RevieweeId != userId)
            throw new AppException(ErrorCode.FORBIDDEN, ["Bạn chỉ có thể phản hồi đánh giá dành cho mình."]);

        var booking = await _repo.GetByIdAsync(review.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.Status != "Completed")
            throw new ValidationException(["Chỉ có thể phản hồi sau khi chuyến đi hoàn thành."]);
        var isCustomerReview = booking.CustomerId == review.ReviewerId && booking.OwnerId == review.RevieweeId;
        var isOwnerReview = booking.OwnerId == review.ReviewerId && booking.CustomerId == review.RevieweeId;
        if (review.ReviewerId == userId || (!isCustomerReview && !isOwnerReview))
            throw new AppException(ErrorCode.FORBIDDEN);

        var comment = request.Comment?.Trim() ?? string.Empty;
        if (comment.Length is < 1 or > 1000)
            throw new ValidationException(new[] { "Phản hồi phải có từ 1 đến 1000 ký tự." });

        var now = DateTime.UtcNow;
        var existingReply = review.Reply;
        if ((existingReply is null && request.Version is not null) ||
            (existingReply is not null && request.Version != existingReply.Version))
            throw new AppException(ErrorCode.REVIEW_REPLY_CONFLICT);
        if (existingReply is null)
        {
            review.Reply = new ReviewReply
            {
                ReviewId = review.Id,
                ReplierId = userId,
                Comment = comment,
                CreatedAt = now,
                UpdatedAt = now,
            };
            await _repo.AddReviewReplyAsync(review.Reply, cancellationToken);
        }
        else
        {
            existingReply.Comment = comment;
            existingReply.UpdatedAt = now;
            existingReply.Version++;
        }

        await _repo.SaveReviewReplyAsync(cancellationToken);

        // Retry notification creation on subsequent saves if delivery previously failed.
        // The deduplication key prevents edits or retries from producing duplicate alerts.
        try
        {
            var replier = await _userRepo.GetByIdAsync(userId, cancellationToken);
            await _notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = review.ReviewerId,
                Type = "ReviewReply",
                Title = "Có phản hồi mới cho đánh giá của bạn",
                Body = $"{replier?.FullName ?? "Người dùng MoveVN"} đã phản hồi đánh giá của bạn.",
                DataJson = JsonSerializer.Serialize(new
                {
                    targetPath = $"/booking/{review.BookingId}",
                    reviewId = review.Id,
                    bookingId = review.BookingId,
                }),
                Channel = "InApp",
                DeduplicationKey = $"review-reply:{review.Id}",
            }, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Review {ReviewId} reply was saved, but its notification could not be delivered", review.Id);
        }

        var reviewType = isCustomerReview ? "Customer" : "Owner";
        return await MapAsync(review, reviewType, cancellationToken);
    }

    private async Task<ReviewResponse> MapAsync(Review r, string reviewType, CancellationToken cancellationToken)
        => (await MapManyAsync([r], _ => reviewType, cancellationToken))[0];

    private async Task<List<ReviewResponse>> MapManyAsync(List<Review> reviews, Func<Review, string> reviewType, CancellationToken ct)
    {
        if (reviews.Count == 0) return [];
        var ids = reviews.SelectMany(r => r.Reply is null
            ? new[] { r.ReviewerId } : new[] { r.ReviewerId, r.Reply.ReplierId }).Distinct().ToArray();
        var users = (await _userRepo.GetUsersByIdsAsync(ids, ct)).ToDictionary(u => u.Id);
        return reviews.Select(r => Map(r, reviewType(r), users.GetValueOrDefault(r.ReviewerId),
            r.Reply is null ? null : users.GetValueOrDefault(r.Reply.ReplierId))).ToList();
    }

    private static ReviewResponse Map(Review r, string reviewType, User? reviewer, User? replier)
    {
        return new ReviewResponse
        {
            Id = r.Id,
            BookingId = r.BookingId,
            ReviewerId = r.ReviewerId,
            ReviewerName = reviewer?.FullName ?? "Người dùng",
            ReviewerAvatar = reviewer?.AvatarUrl,
            RevieweeId = r.RevieweeId,
            VehicleId = r.VehicleId,
            Rating = r.Rating,
            CleanlinessScore = r.CleanlinessScore,
            AccuracyScore = r.AccuracyScore,
            SupportScore = r.SupportScore,
            Comment = r.Comment,
            ReviewType = reviewType,
            CreatedAt = r.CreatedAt,
            Reply = r.Reply is null ? null : new ReviewReplyResponse
            {
                Id = r.Reply.Id,
                ReviewId = r.Reply.ReviewId,
                ReplierId = r.Reply.ReplierId,
                ReplierName = replier?.FullName ?? "Người dùng MoveVN",
                ReplierAvatar = replier?.AvatarUrl,
                Comment = r.Reply.Comment,
                CreatedAt = r.Reply.CreatedAt,
                UpdatedAt = r.Reply.UpdatedAt,
                Version = r.Reply.Version,
            },
        };
    }
}
