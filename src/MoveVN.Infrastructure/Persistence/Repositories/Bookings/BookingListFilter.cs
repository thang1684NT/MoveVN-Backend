using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Application.Common;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

/// <summary>
/// Bộ lọc danh sách booking dùng chung cho các luồng: khách hàng, chủ xe, toàn hệ thống và trang quản trị.
/// </summary>
public static class BookingListFilter
{
    public static IQueryable<Booking> Apply(IQueryable<Booking> query, BookingListRequest request, AppDbContext? db = null, bool allowPrivateSearch = false, DateTime? asOfUtc = null)
    {
        if (request.Status == "ReturnQueue")
            query = query.Where(b => b.Status == "Returning" || b.Status == "Returned");
        else if (!string.IsNullOrWhiteSpace(request.Status))
            query = query.Where(b => b.Status == request.Status);

        query = request.Stage switch
        {
            "Pending" => query.Where(b => b.Status == "Pending"),
            "Upcoming" => query.Where(b => b.Status == "Approved" || b.Status == "DepositPaid" || b.Status == "Confirmed"),
            "OnTrip" => query.Where(b => b.Status == "InProgress"),
            "ReturnQueue" => query.Where(b => b.Status == "Returning" || b.Status == "Returned"),
            "Closed" => query.Where(b => b.Status == "Completed" || b.Status == "Cancelled" || b.Status == "Rejected"),
            _ => query,
        };

        if (!string.IsNullOrWhiteSpace(request.Keyword))
        {
            var keyword = request.Keyword.Trim().ToLower();
            var originalQuery = query;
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
            if (db is not null)
            {
                var normalizedPlate = VehicleLicensePlate.Normalize(keyword);
                var ids = query.Select(b => b.Id);
                query = originalQuery.Where(b => ids.Contains(b.Id)
                    || db.Users.Any(u => (u.Id == b.CustomerId || u.Id == b.OwnerId) && u.FullName.ToLower().Contains(keyword))
                    || db.Vehicles.Any(v => v.Id == b.VehicleId && (
                        allowPrivateSearch && normalizedPlate != "" && v.LicensePlate.Replace(" ", "").Replace("-", "").Replace(".", "").Replace("/", "").ToUpper().Contains(normalizedPlate)
                        || db.VehicleBrand.Any(brand => brand.Id == v.BrandId && brand.Name.ToLower().Contains(keyword))
                        || db.VehicleModel.Any(model => model.Id == v.ModelId && model.Name.ToLower().Contains(keyword))
                        || (from brand in db.VehicleBrand join model in db.VehicleModel on brand.Id equals model.BrandId
                            where brand.Id == v.BrandId && model.Id == v.ModelId && (brand.Name + " " + model.Name).ToLower().Contains(keyword) select model.Id).Any())));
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

        if (db is not null)
        {
            if (!string.IsNullOrEmpty(request.VehicleType)) query = query.Where(b => db.Vehicles.Any(v => v.Id == b.VehicleId && v.VehicleType == request.VehicleType));
            if (request.FromAt.HasValue || request.ToAt.HasValue || request.DateBasis == BookingDateBasis.RecordedRental
                || !string.IsNullOrEmpty(request.Queue) || !string.IsNullOrEmpty(request.DepositStatus))
            {
                var now = asOfUtc ?? DateTime.UtcNow;
                var rows = BookingOperationsQuery.InTimeRange(BookingOperationsQuery.Rows(db, query), request, now);
                rows = BookingOperationsQuery.InQueue(rows, request.Queue, now);
                rows = request.DepositStatus switch
                {
                    "Paid" => rows.Where(r => r.VerifiedPaid >= r.Booking.DepositAmount),
                    "Partial" => rows.Where(r => r.VerifiedPaid > 0 && r.VerifiedPaid < r.Booking.DepositAmount),
                    "Unpaid" => rows.Where(r => r.Booking.DepositAmount > 0 && r.VerifiedPaid == 0),
                    _ => rows,
                };
                query = rows.Select(r => r.Booking);
            }
        }

        return query;
    }

    public static Task<IQueryable<Booking>> ApplyFinanceAsync(IQueryable<Booking> query, string? status, AppDbContext db, CancellationToken ct = default)
    {
        return Task.FromResult(status switch {
            null or "" => query,
            "EscrowHeld" => query.Where(b => b.Status == "Completed" && b.EscrowStatus == "Held"),
            "SurchargeOutstanding" => query.Where(b => db.BookingSurcharges.Any(s => s.BookingId == b.Id && (s.Status == "Unpaid" || s.Status == "ExternalPending"))),
            _ => throw new MoveVN.Application.Common.Exceptions.ValidationException(["Bộ lọc đối soát tiền không hợp lệ."])
        });
    }
}
