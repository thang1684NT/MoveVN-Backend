using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Admin.Interfaces;

public interface IAdminUserActivityRepository
{
    Task<AdminUserActivitySummaryDto> GetActivitySummaryAsync(long userId, CancellationToken cancellationToken = default);
    Task<List<AdminUserRatingItemDto>> GetRatingsAsync(long userId, CancellationToken cancellationToken = default);
    Task<(List<BookingResponse> Items, int TotalCount)> GetBookingsPagedAsync(long userId, string role, BookingListRequest request, CancellationToken cancellationToken = default);
    Task<AdminUserBookingSummaryDto> GetBookingSummaryAsync(long userId, CancellationToken cancellationToken = default);
}
