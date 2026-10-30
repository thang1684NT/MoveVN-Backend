using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Persistence.Repositories.Bookings;

/// <summary>
/// Ánh xạ Booking -> BookingResponse và bổ sung tên khách/chủ xe/tên xe dùng chung cho các màn danh sách booking.
/// </summary>
public static class BookingProjection
{
    public static IQueryable<BookingResponse> ToResponse(this AppDbContext context, IQueryable<Booking> query)
    {
        return query.Select(b => new BookingResponse
        {
            OutstandingSurchargeAmount = context.BookingSurcharges
                .Where(f => f.BookingId == b.Id && (f.Status == "Unpaid" || f.Status == "ExternalPending"))
                .Sum(f => (decimal?)f.Amount) ?? 0m,
            Id = b.Id,
            BookingCode = b.BookingCode,
            CustomerId = b.CustomerId,
            VehicleId = b.VehicleId,
            OwnerId = b.OwnerId,
            StartDate = b.StartDate,
            EndDate = b.EndDate,
            TotalDays = b.TotalDays,
            BasePrice = b.BasePrice,
            PlatformFee = b.PlatformFee,
            PlatformFeeType = b.PlatformFeeType,
            PlatformFeeValue = b.PlatformFeeValue,
            DepositAmount = b.DepositAmount,
            DepositPaymentMethod = context.Payments
                .Where(p => p.BookingId == b.Id && p.Type == "BookingDeposit" && p.Status == PaymentStatus.Paid)
                .OrderByDescending(p => p.PaidAt)
                .Select(p => p.Gateway)
                .FirstOrDefault(),
            TotalAmount = b.TotalAmount,
            EscrowAmount = b.EscrowAmount,
            EscrowStatus = b.EscrowStatus,
            PaymentDueAt = b.PaymentDueAt,
            PickupAddress = b.PickupAddress,
            ReturnAddress = b.ReturnAddress,
            RiskScore = b.RiskScore,
            Status = b.Status,
            CustomerNote = b.CustomerNote,
            SecurityDepositAmount = b.SecurityDepositAmount,
            PromotionId = b.PromotionId,
            PromotionCode = b.PromotionCode,
            PromotionDiscount = b.PromotionDiscount,
            CreatedAt = b.CreatedAt,
            UpdatedAt = b.UpdatedAt,
        });
    }

    public static async Task FillNamesAsync(this AppDbContext context, List<BookingResponse> items, CancellationToken cancellationToken = default)
    {
        var vehicleIds = items.Select(i => i.VehicleId).Distinct().ToList();
        if (vehicleIds.Count == 0)
            return;

        var userIds = items.SelectMany(i => new[] { i.OwnerId, i.CustomerId }).Distinct().ToList();
        var userNames = await context.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, cancellationToken);
        foreach (var item in items)
        {
            item.OwnerName = userNames.GetValueOrDefault(item.OwnerId);
            item.CustomerName = userNames.GetValueOrDefault(item.CustomerId);
        }

        var vehicles = await context.Vehicles.Where(v => vehicleIds.Contains(v.Id)).ToListAsync(cancellationToken);
        var brandIds = vehicles.Select(v => v.BrandId).Distinct().ToList();
        var modelIds = vehicles.Select(v => v.ModelId).Distinct().ToList();
        var brands = await context.VehicleBrand.Where(b => brandIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        var models = await context.VehicleModel.Where(m => modelIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Name, cancellationToken);

        var names = new Dictionary<long, string>();
        foreach (var vehicle in vehicles)
        {
            var name = $"{(brands.TryGetValue(vehicle.BrandId, out var brandName) ? brandName : "")} {(models.TryGetValue(vehicle.ModelId, out var modelName) ? modelName : "")}".Trim();
            names[vehicle.Id] = string.IsNullOrWhiteSpace(name) ? $"Xe #{vehicle.Id}" : name;
        }

        // Ảnh đại diện xe cho card list mobile (4 card thoáng/màn).
        // Chỉ lấy ảnh primary để nhẹ query; thiếu ảnh thì giữ null để FE fallback icon.
        var images = await context.VehicleImages.AsNoTracking()
            .Where(img => vehicleIds.Contains(img.VehicleId) && img.IsPrimary)
            .ToDictionaryAsync(img => img.VehicleId, img => img.ImageUrl, cancellationToken);

        foreach (var item in items)
        {
            if (names.TryGetValue(item.VehicleId, out var name))
                item.VehicleName = name;
            item.VehicleImage = images.GetValueOrDefault(item.VehicleId);
        }
    }
}
