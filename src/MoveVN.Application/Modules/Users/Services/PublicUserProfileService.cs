using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Users.DTOs;
using MoveVN.Application.Modules.Users.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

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

        var reviews = await _bookingRepository
            .GetRecentPublicReviewsByRevieweeIdAsync(userId, RecentReviewsLimit, cancellationToken);

        var reviewerIds = reviews.Select(r => r.ReviewerId).Distinct().ToList();
        var reviewers = reviewerIds.Count != 0
            ? await _userRepository.GetUsersByIdsAsync(reviewerIds, cancellationToken)
            : [];
        var reviewerMap = reviewers.ToDictionary(r => r.Id, r => r);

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

            CompletedTripsAsOwner = completedTripsAsOwner,
            CompletedTripsAsCustomer = completedTripsAsCustomer,
            TotalReviewsReceived = totalReviews,
            TotalVehicles = vehicles.Count,

            Vehicles = vehicles,
            Reviews = reviews.Select(r =>
            {
                reviewerMap.TryGetValue(r.ReviewerId, out var rev);
                return new PublicProfileReview
                {
                    Id = r.Id,
                    ReviewerId = r.ReviewerId,
                    ReviewerName = rev?.FullName ?? $"Người dùng #{r.ReviewerId}",
                    ReviewerAvatar = rev?.AvatarUrl,
                    Rating = r.Rating,
                    Comment = r.Comment,
                    CreatedAt = r.CreatedAt,
                    Reply = r.Reply is null ? null : new PublicProfileReviewReply
                    {
                        Id = r.Reply.Id,
                        ReviewId = r.Reply.ReviewId,
                        ReplierId = r.Reply.ReplierId,
                        ReplierName = user.FullName,
                        ReplierAvatar = user.AvatarUrl,
                        Comment = r.Reply.Comment,
                        CreatedAt = r.Reply.CreatedAt,
                        UpdatedAt = r.Reply.UpdatedAt,
                        Version = r.Reply.Version,
                    },
                };
            }).ToList(),
        };
    }

    private async Task<List<PublicProfileVehicle>> GetApprovedVehiclesAsync(long ownerId, CancellationToken cancellationToken)
    {
        var vehiclesQuery = _catalogRepository.Vehicles
            .Where(v => v.OwnerId == ownerId && v.Status == VehicleStatus.Approved);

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
