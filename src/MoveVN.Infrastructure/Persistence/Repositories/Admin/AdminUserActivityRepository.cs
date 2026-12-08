using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Infrastructure.Persistence.Repositories.Admin;

/// <summary>
/// Truy vấn hoạt động của một user (booking + đánh giá) phục vụ màn hình quản trị.
/// Mọi truy vấn đều scope theo user id nên không cần quyền đọc toàn hệ thống.
/// </summary>
public class AdminUserActivityRepository : IAdminUserActivityRepository
{
    private readonly AppDbContext _context;

    public AdminUserActivityRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<AdminUserActivitySummaryDto> GetActivitySummaryAsync(long userId, CancellationToken cancellationToken = default)
    {
        var bookingSummary = await GetBookingSummaryAsync(userId, cancellationToken);

        var ratings = await _context.Reviews.AsNoTracking()
            .Where(r => r.ReviewerId == userId || r.RevieweeId == userId)
            .Select(r => new { r.ReviewerId, r.RevieweeId, r.Rating })
            .ToListAsync(cancellationToken);

        var received = ratings.Where(r => r.RevieweeId == userId).ToList();
        var written = ratings.Where(r => r.ReviewerId == userId).ToList();

        return new AdminUserActivitySummaryDto
        {
            TotalBookingCount = bookingSummary.Total,
            BookingCountAsCustomer = bookingSummary.AsCustomer,
            BookingCountAsOwner = bookingSummary.AsOwner,
            RatingCountReceived = received.Count,
            RatingCountWritten = written.Count,
            AverageRatingReceived = received.Count == 0 ? null : Math.Round(received.Average(r => (decimal)r.Rating), 2),
        };
    }

    public async Task<AdminUserBookingSummaryDto> GetBookingSummaryAsync(long userId, CancellationToken cancellationToken = default)
    {
        // Gom theo (status, customer, owner) để lấy đủ số lượng + trạng thái mà không kéo toàn bộ bảng booking về.
        var groups = await _context.Bookings.AsNoTracking()
            .Where(b => b.CustomerId == userId || b.OwnerId == userId)
            .GroupBy(b => new { b.Status, b.CustomerId, b.OwnerId })
            .Select(g => new { g.Key.Status, g.Key.CustomerId, g.Key.OwnerId, Count = g.Count(), TotalAmount = g.Sum(b => b.TotalAmount) })
            .ToListAsync(cancellationToken);

        var asCustomer = groups.Where(g => g.CustomerId == userId).Sum(g => g.Count);
        var asOwner = groups.Where(g => g.OwnerId == userId).Sum(g => g.Count);
        var selfBookings = groups.Where(g => g.CustomerId == userId && g.OwnerId == userId).Sum(g => g.Count);

        return new AdminUserBookingSummaryDto
        {
            Total = asCustomer + asOwner - selfBookings,
            AsCustomer = asCustomer,
            AsOwner = asOwner,
            Completed = groups.Where(g => g.Status == "Completed").Sum(g => g.Count),
            Cancelled = groups.Where(g => g.Status is "Cancelled" or "Rejected").Sum(g => g.Count),
            TotalAmount = groups
                .Where(g => g.CustomerId == userId && g.Status is not ("Cancelled" or "Rejected"))
                .Sum(g => g.TotalAmount),
        };
    }

    public async Task<List<AdminUserRatingItemDto>> GetRatingsAsync(long userId, CancellationToken cancellationToken = default)
    {
        // Admin xem toàn bộ review liên quan tới user (kể cả review ẩn) và cả review user đi viết.
        // Vai trò reviewer/reviewee được suy ra từ booking vì Review.ReviewType không được lưu trong DB.
        var items = await (
            from review in _context.Reviews.AsNoTracking()
            join booking in _context.Bookings.AsNoTracking() on review.BookingId equals booking.Id
            join reviewer in _context.Users.AsNoTracking() on review.ReviewerId equals reviewer.Id
            join reviewee in _context.Users.AsNoTracking() on review.RevieweeId equals reviewee.Id
            where review.ReviewerId == userId || review.RevieweeId == userId
            orderby review.CreatedAt descending
            select new AdminUserRatingItemDto
            {
                Id = review.Id,
                BookingId = review.BookingId,
                BookingCode = booking.BookingCode,
                ReviewerId = reviewer.Id,
                ReviewerName = reviewer.FullName,
                ReviewerAvatar = reviewer.AvatarUrl,
                RevieweeId = reviewee.Id,
                RevieweeName = reviewee.FullName,
                VehicleId = review.VehicleId,
                Rating = review.Rating,
                CleanlinessScore = review.CleanlinessScore,
                AccuracyScore = review.AccuracyScore,
                SupportScore = review.SupportScore,
                Comment = review.Comment,
                IsPublic = review.IsPublic,
                ReviewerRole = booking.CustomerId == review.ReviewerId ? "Customer" : "Owner",
                RevieweeRole = booking.CustomerId == review.RevieweeId ? "Customer" : "Owner",
                CreatedAt = review.CreatedAt,
            })
            .ToListAsync(cancellationToken);

        await FillVehicleNamesAsync(items, cancellationToken);

        return items;
    }

    public async Task<(List<BookingResponse> Items, int TotalCount)> GetBookingsPagedAsync(long userId, string role, BookingListRequest request, CancellationToken cancellationToken = default)
    {
        IQueryable<Booking> query = role switch
        {
            "customer" => _context.Bookings.Where(b => b.CustomerId == userId),
            "owner" => _context.Bookings.Where(b => b.OwnerId == userId),
            _ => _context.Bookings.Where(b => b.CustomerId == userId || b.OwnerId == userId),
        };

        query = BookingListFilter.Apply(query, request, _context, allowPrivateSearch: true);

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await _context.ToResponse(query)
            .OrderByDescending(b => b.CreatedAt)
            .Skip((request.Page - 1) * request.PageSize)
            .Take(request.PageSize)
            .ToListAsync(cancellationToken);

        await _context.FillNamesAsync(items, cancellationToken, includePrivateVehicleDetails: true);

        return (items, totalCount);
    }

    private async Task FillVehicleNamesAsync(List<AdminUserRatingItemDto> items, CancellationToken cancellationToken)
    {
        var vehicleIds = items
            .Where(i => i.VehicleId.HasValue)
            .Select(i => i.VehicleId!.Value)
            .Distinct()
            .ToList();
        if (vehicleIds.Count == 0)
            return;

        var vehicles = await _context.Vehicles.AsNoTracking()
            .Where(v => vehicleIds.Contains(v.Id))
            .ToListAsync(cancellationToken);
        var brandIds = vehicles.Select(v => v.BrandId).Distinct().ToList();
        var modelIds = vehicles.Select(v => v.ModelId).Distinct().ToList();
        var brands = await _context.VehicleBrand.AsNoTracking()
            .Where(b => brandIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        var models = await _context.VehicleModel.AsNoTracking()
            .Where(m => modelIds.Contains(m.Id))
            .ToDictionaryAsync(m => m.Id, m => m.Name, cancellationToken);

        foreach (var item in items)
        {
            if (!item.VehicleId.HasValue)
                continue;

            var vehicle = vehicles.FirstOrDefault(v => v.Id == item.VehicleId.Value);
            if (vehicle is null)
                continue;

            var name = $"{(brands.TryGetValue(vehicle.BrandId, out var brandName) ? brandName : "")} {(models.TryGetValue(vehicle.ModelId, out var modelName) ? modelName : "")}".Trim();
            item.VehicleName = string.IsNullOrWhiteSpace(name) ? $"Xe #{vehicle.Id}" : name;
        }
    }
}
