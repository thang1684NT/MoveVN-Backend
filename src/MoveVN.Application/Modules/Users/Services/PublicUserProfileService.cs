using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Users.DTOs;
using MoveVN.Application.Modules.Users.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

using MoveVN.Application.Modules.Vehicles.Services;

namespace MoveVN.Application.Modules.Users.Services;

public class PublicUserProfileService : IPublicUserProfileService
{
    private const int RecentReviewsLimit = 20;

    private readonly IUserRepository _userRepository;
    private readonly IVehicleCatalogRepository _catalogRepository;
    private readonly IBookingRepository _bookingRepository;

    public PublicUserProfileService(
        IUserRepository userRepository,
        IVehicleCatalogRepository catalogRepository,
        IBookingRepository bookingRepository)
    {
        _userRepository = userRepository;
        _catalogRepository = catalogRepository;
        _bookingRepository = bookingRepository;
    }

    public async Task<PublicUserProfileResponse> GetProfileAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);

        // Deleted accounts must not be publicly resolvable.
        if (user is null || user.Status == UserStatus.Deleted.ToString())
        {
            throw new Common.Exceptions.NotFoundException("Người dùng không tồn tại.");
        }

        var ownerProfile = await _userRepository.GetOwnerProfileByUserIdAsync(userId, cancellationToken);

        // An OwnerProfile row is created during registration flows too (before approval),
        // so its existence alone must not be treated as an approved owner. Only a verified
        // profile on a non-suspended account is publicly presented as an owner.
        var isPublicOwner = ownerProfile is { IsVerified: true }
            && user.Status != UserStatus.Suspended.ToString();

        var vehicles = isPublicOwner
            ? await GetApprovedVehiclesAsync(userId, cancellationToken)
            : [];

        var (totalReviews, averageRating) = await _bookingRepository
            .GetPublicReviewStatsByRevieweeIdAsync(userId, cancellationToken);

        var ownerReviewStats = await _bookingRepository
            .GetPublicReviewStatsByRevieweeIdAndRoleAsync(userId, revieweeIsOwner: true, cancellationToken);
        var customerReviewStats = await _bookingRepository
            .GetPublicReviewStatsByRevieweeIdAndRoleAsync(userId, revieweeIsOwner: false, cancellationToken);

        var reviews = await _bookingRepository
            .GetRecentPublicReviewsByRevieweeIdAsync(userId, RecentReviewsLimit, cancellationToken);

        var publicReviews = await MapReviewsAsync(reviews, user, cancellationToken);

        var completedTripsAsOwner = isPublicOwner
            ? await _bookingRepository.CountCompletedTripsAsOwnerAsync(userId, cancellationToken)
            : 0;
        var completedTripsAsCustomer = await _bookingRepository
            .CountCompletedTripsAsCustomerAsync(userId, cancellationToken);

        return new PublicUserProfileResponse
        {
            UserId = user.Id,
            FullName = user.FullName,
            AvatarUrl = user.AvatarUrl,
            IsOnline = user.IsOnline,
            CreatedAt = user.CreatedAt,
            LastSeenAt = user.LastSeenAt,

            IsOwner = isPublicOwner,
            IsVerified = isPublicOwner,
            AverageRating = averageRating,
            OwnerReviewCount = ownerReviewStats.Total,
            OwnerAverageRating = ownerReviewStats.AverageRating,
            CustomerReviewCount = customerReviewStats.Total,
            CustomerAverageRating = customerReviewStats.AverageRating,

            CompletedTripsAsOwner = completedTripsAsOwner,
            CompletedTripsAsCustomer = completedTripsAsCustomer,
            TotalReviewsReceived = totalReviews,
            TotalVehicles = vehicles.Count,

            Vehicles = vehicles,
            Reviews = publicReviews,
        };
    }

    public async Task<PublicProfileReviewsPageResponse> GetReviewsAsync(
        long userId, bool revieweeIsOwner, int page, int pageSize, byte? rating, string sort,
        CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
        if (user is null || user.Status == UserStatus.Deleted.ToString())
            throw new Common.Exceptions.NotFoundException("Người dùng không tồn tại.");

        var safePage = Math.Max(1, page);
        var safePageSize = Math.Clamp(pageSize, 1, 20);
        var skip = (int)Math.Min((long)(safePage - 1) * safePageSize, int.MaxValue);

        var ratingCounts = await _bookingRepository
            .GetPublicReviewRatingCountsByRevieweeIdAndRoleAsync(userId, revieweeIsOwner, cancellationToken);
        var (total, reviews) = await _bookingRepository.GetPublicReviewsByRevieweeIdAndRoleAsync(
            userId, revieweeIsOwner, skip, safePageSize, rating, sort, cancellationToken);

        return new PublicProfileReviewsPageResponse
        {
            Reviews = await MapReviewsAsync(reviews, user, cancellationToken),
            Total = total,
            Page = safePage,
            PageSize = safePageSize,
            RatingCounts = ratingCounts,
        };
    }

    private async Task<List<PublicProfileReview>> MapReviewsAsync(
        List<Review> reviews, User profileUser, CancellationToken cancellationToken)
    {
        var reviewerIds = reviews.Select(r => r.ReviewerId).Distinct().ToList();
        var reviewers = reviewerIds.Count != 0
            ? await _userRepository.GetUsersByIdsAsync(reviewerIds, cancellationToken)
            : [];
        var reviewerMap = reviewers.ToDictionary(r => r.Id, r => r);

        var vehicleIds = reviews.Where(r => r.VehicleId.HasValue).Select(r => r.VehicleId!.Value).Distinct().ToList();
        var publicVehicles = vehicleIds.Count != 0
            ? await _catalogRepository.Vehicles
                .PublicListings().Where(v => vehicleIds.Contains(v.Id))
                .Select(v => new
                {
                    v.Id,
                    v.Brand.Name,
                    ModelName = v.Model.Name,
                    VariantName = v.Variant != null ? v.Variant.Name : null,
                })
                .ToListAsync(cancellationToken)
            : [];
        var vehicleMap = publicVehicles.ToDictionary(
            v => v.Id,
            v => string.Join(" ", new[] { v.Name, v.ModelName, v.VariantName }.Where(part => !string.IsNullOrWhiteSpace(part))));

        return reviews.Select(review =>
        {
            reviewerMap.TryGetValue(review.ReviewerId, out var reviewer);
            string? vehicleName = null;
            var vehicleIsPublic = review.VehicleId.HasValue
                && vehicleMap.TryGetValue(review.VehicleId.Value, out vehicleName);
            return new PublicProfileReview
            {
                Id = review.Id,
                ReviewerId = review.ReviewerId,
                ReviewerName = reviewer?.FullName ?? $"Người dùng #{review.ReviewerId}",
                ReviewerAvatar = reviewer?.AvatarUrl,
                Rating = review.Rating,
                Comment = review.Comment,
                CreatedAt = review.CreatedAt,
                RevieweeRole = review.VehicleId.HasValue ? "Owner" : "Customer",
                VehicleId = vehicleIsPublic ? review.VehicleId : null,
                VehicleName = vehicleIsPublic ? vehicleName : null,
                Reply = review.Reply is null ? null : new PublicProfileReviewReply
                {
                    Id = review.Reply.Id,
                    ReviewId = review.Reply.ReviewId,
                    ReplierId = review.Reply.ReplierId,
                    ReplierName = profileUser.FullName,
                    ReplierAvatar = profileUser.AvatarUrl,
                    Comment = review.Reply.Comment,
                    CreatedAt = review.Reply.CreatedAt,
                    UpdatedAt = review.Reply.UpdatedAt,
                    Version = review.Reply.Version,
                },
            };
        }).ToList();
    }

    private async Task<List<PublicProfileVehicle>> GetApprovedVehiclesAsync(long ownerId, CancellationToken cancellationToken)
    {
        var vehiclesQuery = _catalogRepository.Vehicles
            .PublicListings().Where(v => v.OwnerId == ownerId);

        var primaryImages = await _catalogRepository.VehicleImages
            .Where(img => vehiclesQuery.Any(v => v.Id == img.VehicleId) && img.IsPrimary)
            .ToDictionaryAsync(img => img.VehicleId, img => img.ImageUrl, cancellationToken);

        var vehicles = await vehiclesQuery
            .OrderByDescending(v => v.CreatedAt)
            .Select(v => new PublicProfileVehicle
            {
                Id = v.Id,
                BrandName = v.Brand.Name,
                ModelName = v.Model.Name,
                VariantName = v.Variant != null ? v.Variant.Name : null,
                VehicleType = v.VehicleType,
                Year = v.Year,
                PricePerDay = v.PricePerDay,
                Address = v.Address,
                PrimaryImage = null,
            })
            .ToListAsync(cancellationToken);

        foreach (var v in vehicles)
        {
            if (primaryImages.TryGetValue(v.Id, out var url))
                v.PrimaryImage = url;
        }

        return vehicles;
    }
}
