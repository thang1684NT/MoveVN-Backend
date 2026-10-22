using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Bookings.DTOs;

namespace MoveVN.Application.Modules.Admin.Interfaces;

public interface IAdminUserActivityService
{
    Task<AdminUserRatingsDto> GetRatingsAsync(long userId, CancellationToken cancellationToken = default);
    Task<AdminUserBookingsDto> GetBookingsAsync(long userId, string? role, BookingListRequest request, CancellationToken cancellationToken = default);
}
