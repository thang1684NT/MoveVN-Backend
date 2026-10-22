using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Admin.Services;

public class AdminUserActivityService : IAdminUserActivityService
{
    private const int MaxPageSize = 50;

    private readonly IAdminUserActivityRepository _activityRepository;
    private readonly IUserRepository _userRepository;

    public AdminUserActivityService(IAdminUserActivityRepository activityRepository, IUserRepository userRepository)
    {
        _activityRepository = activityRepository;
        _userRepository = userRepository;
    }

    public async Task<AdminUserRatingsDto> GetRatingsAsync(long userId, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        var ratings = await _activityRepository.GetRatingsAsync(userId, cancellationToken);

        var result = new AdminUserRatingsDto
        {
            UserId = user.Id,
            UserFullName = user.FullName,
            UserEmail = user.Email,
        };

        foreach (var rating in ratings)
        {
            var isReviewer = rating.ReviewerId == userId;
            if (isReviewer)
            {
                // Review.ReviewType không lưu trong DB nên vai trò được suy ra lại từ booking.
                if (rating.ReviewerRole == "Owner")
                    result.WrittenAsOwner.Add(rating);
                else
                    result.WrittenAsCustomer.Add(rating);
            }
            else
            {
                if (rating.RevieweeRole == "Owner")
                    result.ReceivedAsOwner.Add(rating);
                else
                    result.ReceivedAsCustomer.Add(rating);
            }
        }

        result.TotalReceived = result.ReceivedAsOwner.Count + result.ReceivedAsCustomer.Count;
        result.TotalWritten = result.WrittenAsOwner.Count + result.WrittenAsCustomer.Count;
        result.AverageReceivedRating = result.TotalReceived == 0
            ? null
            : Math.Round(result.ReceivedAsOwner.Concat(result.ReceivedAsCustomer).Average(r => (decimal)r.Rating), 2);
        result.AverageWrittenRating = result.TotalWritten == 0
            ? null
            : Math.Round(result.WrittenAsOwner.Concat(result.WrittenAsCustomer).Average(r => (decimal)r.Rating), 2);

        return result;
    }

    public async Task<AdminUserBookingsDto> GetBookingsAsync(long userId, string? role, BookingListRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _userRepository.GetByIdAsync(userId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        var normalizedRole = NormalizeRole(role);

        var page = request.Page <= 0 ? 1 : request.Page;
        var pageSize = request.PageSize <= 0 ? 10 : Math.Min(request.PageSize, MaxPageSize);
        var normalizedRequest = new BookingListRequest
        {
            Status = request.Status,
            Keyword = request.Keyword,
            FromDate = request.FromDate,
            ToDate = request.ToDate,
            Page = page,
            PageSize = pageSize,
        };

        var (items, totalCount) = await _activityRepository.GetBookingsPagedAsync(userId, normalizedRole, normalizedRequest, cancellationToken);
        var summary = await _activityRepository.GetBookingSummaryAsync(userId, cancellationToken);

        return new AdminUserBookingsDto
        {
            UserId = user.Id,
            UserFullName = user.FullName,
            UserEmail = user.Email,
            Summary = summary,
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    private static string NormalizeRole(string? role)
    {
        if (string.IsNullOrWhiteSpace(role))
            return "all";

        var normalized = role.Trim().ToLowerInvariant();
        return normalized switch
        {
            "all" => "all",
            "customer" => "customer",
            "owner" => "owner",
            _ => throw new AppException(ErrorCode.ADMIN_USER_BOOKINGS_INVALID_ROLE),
        };
    }
}
