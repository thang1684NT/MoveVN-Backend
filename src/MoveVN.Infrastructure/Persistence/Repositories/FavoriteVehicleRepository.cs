using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class FavoriteVehicleRepository(AppDbContext context) : IFavoriteVehicleRepository
{
    private readonly AppDbContext _context = context;

    public Task<List<long>> GetIdsAsync(long customerId, CancellationToken ct)
        => _context.FavoriteVehicles.AsNoTracking().Where(f => f.CustomerId == customerId)
            .OrderByDescending(f => f.CreatedAt).ThenByDescending(f => f.VehicleId)
            .Select(f => f.VehicleId).ToListAsync(ct);

    public async Task<PagedResult<VehicleListItemResponse>> GetPagedAsync(long customerId, int page, int pageSize, CancellationToken cancellationToken)
    {
        var query =
            from favorite in _context.FavoriteVehicles.AsNoTracking()
            join vehicle in _context.Vehicles.AsNoTracking() on favorite.VehicleId equals vehicle.Id
            where favorite.CustomerId == customerId && vehicle.Status == VehicleStatus.Approved && vehicle.ModerationHoldReportId == null
            orderby favorite.CreatedAt descending, favorite.VehicleId descending
            select new { favorite, vehicle };

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new VehicleListItemResponse
            {
                Id = item.vehicle.Id,
                BrandName = item.vehicle.Brand.Name,
                ModelName = item.vehicle.Model.Name,
                VariantName = item.vehicle.Variant != null ? item.vehicle.Variant.Name : null,
                Transmission = item.vehicle.Variant != null ? item.vehicle.Variant.Transmission : null,
                FuelType = item.vehicle.Variant != null ? item.vehicle.Variant.FuelType : null,
                SeatCount = item.vehicle.Variant != null ? item.vehicle.Variant.SeatCount : null,
                BikeType = item.vehicle.Variant != null ? item.vehicle.Variant.BikeType : null,
                VehicleType = item.vehicle.VehicleType,
                Year = item.vehicle.Year,
                LicensePlate = item.vehicle.LicensePlate,
                PricePerDay = item.vehicle.PricePerDay,
                DepositPercent = item.vehicle.DepositPercent,
                SecurityRequiresDeposit = item.vehicle.SecurityRequiresDeposit,
                SecurityDepositAmount = item.vehicle.SecurityDepositAmount,
                AreaName = item.vehicle.Area != null ? item.vehicle.Area.Province + " - " + item.vehicle.Area.District : null,
                PricingMode = item.vehicle.Pricing != null ? item.vehicle.Pricing.PricingMode : null,
                FixedPricePerDay = item.vehicle.Pricing != null ? item.vehicle.Pricing.FixedPricePerDay : null,
                AutoMinPrice = item.vehicle.Pricing != null ? item.vehicle.Pricing.AutoMinPrice : null,
                AutoMaxPrice = item.vehicle.Pricing != null ? item.vehicle.Pricing.AutoMaxPrice : null,
                CurrentPricePerDay = item.vehicle.Pricing != null ? item.vehicle.Pricing.CurrentPricePerDay : null,
                Status = item.vehicle.Status,
                FeaturedImage = _context.VehicleImages
                    .Where(image => image.VehicleId == item.vehicle.Id)
                    .OrderByDescending(image => image.IsPrimary)
                    .ThenBy(image => image.SortOrder)
                    .Select(image => image.ImageUrl)
                    .FirstOrDefault(),
                AverageRating = _context.Reviews
                    .Where(review => review.VehicleId == item.vehicle.Id && review.IsPublic)
                    .Select(review => (double?)review.Rating)
                    .Average() ?? 0,
                ReviewCount = _context.Reviews.Count(review => review.VehicleId == item.vehicle.Id && review.IsPublic),
                CreatedAt = item.vehicle.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<VehicleListItemResponse>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<bool> AddAsync(long customerId, long vehicleId, CancellationToken ct)
    {
        if (!await _context.Vehicles.AnyAsync(v => v.Id == vehicleId && v.Status == VehicleStatus.Approved
            && v.ModerationHoldReportId == null, ct)) return false;
        await _context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "FavoriteVehicles" (customer_id, vehicle_id, created_at)
            VALUES ({customerId}, {vehicleId}, {DateTime.UtcNow})
            ON CONFLICT (customer_id, vehicle_id) DO NOTHING
            """, ct);
        return true;
    }

    public async Task RemoveAsync(long customerId, long vehicleId, CancellationToken ct)
        => await _context.FavoriteVehicles.Where(f => f.CustomerId == customerId && f.VehicleId == vehicleId)
            .ExecuteDeleteAsync(ct);
}
