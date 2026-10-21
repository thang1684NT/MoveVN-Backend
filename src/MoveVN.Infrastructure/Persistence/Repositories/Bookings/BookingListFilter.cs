using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

/// <summary>
/// Bộ lọc danh sách booking dùng chung cho các luồng: khách hàng, chủ xe, toàn hệ thống và trang quản trị.
/// </summary>
public static class BookingListFilter
{
    public static IQueryable<Booking> Apply(IQueryable<Booking> query, BookingListRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.Status))
            query = query.Where(b => b.Status == request.Status);

        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var keyword = request.Keyword.Trim().ToLower();
            if (long.TryParse(keyword, out var numericKeyword))
            {
                query = query.Where(b =>
                    b.BookingCode.ToLower().Contains(keyword) ||
                    b.PickupAddress.ToLower().Contains(keyword) ||
                    b.CustomerId == numericKeyword ||
                    b.VehicleId == numericKeyword);
            }
            else
            {
                query = query.Where(b =>
                    b.BookingCode.ToLower().Contains(keyword) ||
                    b.PickupAddress.ToLower().Contains(keyword));
            }
        }

        if (request.FromDate.HasValue)
        {
            var fromDate = request.FromDate.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(b => b.EndDate >= fromDate);
        }

        if (request.ToDate.HasValue)
        {
            var exclusiveEnd = request.ToDate.Value.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            query = query.Where(b => b.StartDate < exclusiveEnd);
        }

        return query;
    }
}
