using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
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
            EscrowHeldAt = b.EscrowHeldAt,
            EscrowSettledAt = b.EscrowSettledAt,
            PaidAmount = b.EscrowStatus == "None" ? 0m : Math.Max(b.EscrowAmount, 0m),
            RemainingAmount = Math.Max(b.TotalAmount - (b.EscrowStatus == "None" ? 0m : Math.Max(b.EscrowAmount, 0m)), 0m),
            VerifiedRentalPaidAmount = context.Payments.Where(p => p.BookingId == b.Id
                && (p.Type == "BookingDeposit" || p.Type == "BookingDepositTopUp" || p.Type == "BookingBalance")
                && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.PartiallyRefunded))
                .Sum(p => (decimal?)(p.Amount > p.RefundedAmount ? p.Amount - p.RefundedAmount : 0m)) ?? 0m,
            PickupConfirmedAt = context.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "InProgress")
                .Select(h => (DateTime?)h.CreatedAt).Min(),
            PickupAutomaticallyConfirmed = context.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "InProgress")
                .OrderBy(h => h.CreatedAt).ThenBy(h => h.Id).Select(h => h.ChangedBy == null).FirstOrDefault(),
            ActualReturnAt = context.InspectionReports.Where(r => r.BookingId == b.Id && r.Type == "CheckOut")
                .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Select(r => r.ActualReturnAt).FirstOrDefault(),
            CustomerReportedReturnAt = b.CustomerReportedReturnAt,
            ReturnedAt = b.ReturnedAt,
            CompletedAt = b.CompletedAt,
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

    public static async Task FillNamesAsync(this AppDbContext context, List<BookingResponse> items, CancellationToken cancellationToken = default, bool includePrivateVehicleDetails = false)
    {
        var vehicleIds = items.Select(i => i.VehicleId).Distinct().ToList();
        if (vehicleIds.Count == 0)
            return;

        var userIds = items.SelectMany(i => new[] { i.OwnerId, i.CustomerId }).Distinct().ToList();
        var users = await context.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => new { u.FullName, u.Status }, cancellationToken);
        var vehicles = await context.Vehicles.Where(v => vehicleIds.Contains(v.Id)).ToListAsync(cancellationToken);
        var byId = vehicles.ToDictionary(v => v.Id);
        var pendingIds = vehicles.Where(v => v.Status == VehicleStatus.Pending).Select(v => v.Id).ToArray();
        var documents = pendingIds.Length == 0 ? [] : await context.VehicleDocuments.AsNoTracking()
            .Where(d => pendingIds.Contains(d.VehicleId) && d.IsCurrent && d.Verified
                && d.VerificationStatus == VehicleDocumentVerificationStatus.Verified)
            .Select(d => new { d.VehicleId, d.ExpiryDate }).ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var pastPickupIds = items.Where(b => b.StartDate <= now && b.Status is ("Pending" or "Approved" or "DepositPaid" or "Confirmed"))
            .Select(b => b.Id).ToArray();
        var disputedPickups = pastPickupIds.Length == 0 ? [] : await context.SupportTickets.AsNoTracking()
            .Where(t => t.BookingId.HasValue && pastPickupIds.Contains(t.BookingId.Value)
                && (t.Status == "Open" || t.Status == "InProgress")
                && t.Subject.EndsWith(BookingModeration.PickupReviewTicketSubject))
            .Select(t => t.BookingId!.Value).Distinct().ToListAsync(cancellationToken);
        foreach (var item in items)
        {
            var owner = users.GetValueOrDefault(item.OwnerId);
            var customer = users.GetValueOrDefault(item.CustomerId);
            item.OwnerName = owner?.FullName;
            item.CustomerName = customer?.FullName;
            var beforePickup = item.Status is "Pending" or "Approved" or "DepositPaid" or "Confirmed";
            if (!beforePickup && item.Status is not ("InProgress" or "Returning" or "Returned")) continue;
            var verified = documents.Any(d => d.VehicleId == item.VehicleId
                && (d.ExpiryDate == null || d.ExpiryDate >= DateOnly.FromDateTime(item.EndDate.AddHours(7))));
            var restriction = byId.TryGetValue(item.VehicleId, out var vehicle)
                ? BookingModeration.Evaluate(vehicle, owner?.Status == "Active", customer?.Status == "Active", verified, false)
                : BookingRestriction.Vehicle;
            if (restriction == BookingRestriction.None && disputedPickups.Contains(item.Id))
                restriction = BookingRestriction.ReviewRequired;
            item.RestrictionReason = restriction.Message();
            item.RestrictionCode = restriction == BookingRestriction.None ? null : restriction.ToString();
            item.CanCancelForRestriction = beforePickup && restriction.AllowsFullRefund();
        }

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
            if (byId.TryGetValue(item.VehicleId, out var vehicle))
            {
                item.VehicleType = vehicle.VehicleType;
                // Preserve the same pre-deposit plate visibility as the booking detail.
                if (includePrivateVehicleDetails || item.EscrowHeldAt.HasValue
                    || item.Status is "DepositPaid" or "Confirmed" or "InProgress" or "Returning" or "Returned" or "Completed")
                    item.VehicleLicensePlate = vehicle.LicensePlate;
            }
        }
        if (includePrivateVehicleDetails)
        {
            var ids = items.Select(i => i.Id).ToArray();
            var directLogs = await BookingFinanceHistory.DirectReceipts(context)
                .Where(log => ids.Contains(log.EntityId!.Value)).ToListAsync(cancellationToken);
            var direct = directLogs.Select(BookingFinanceHistory.ReadDirect).ToLookup(r => r.BookingId);
            foreach (var item in items)
                item.DirectRentalReceivedAmount = direct.Contains(item.Id) ? direct[item.Id].Sum(r => r.Amount) : null;
        }

        // Normalize legacy bookings where minute-truncated ActualReturnAt was saved earlier than PickupConfirmedAt.
        var invertedIds = items
            .Where(i => i.PickupConfirmedAt.HasValue && i.ActualReturnAt.HasValue && i.ActualReturnAt.Value < i.PickupConfirmedAt.Value)
            .Select(i => i.Id)
            .ToArray();
        if (invertedIds.Length > 0)
        {
            var checkOutCreatedByBooking = await context.InspectionReports.AsNoTracking()
                .Where(r => invertedIds.Contains(r.BookingId) && r.Type == "CheckOut")
                .GroupBy(r => r.BookingId)
                .Select(g => new
                {
                    BookingId = g.Key,
                    CreatedAt = g.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).Select(r => (DateTime?)r.CreatedAt).FirstOrDefault(),
                })
                .ToDictionaryAsync(x => x.BookingId, x => x.CreatedAt, cancellationToken);
            foreach (var item in items)
            {
                if (item.PickupConfirmedAt.HasValue && item.ActualReturnAt.HasValue && item.ActualReturnAt.Value < item.PickupConfirmedAt.Value)
                {
                    checkOutCreatedByBooking.TryGetValue(item.Id, out var checkOutCreatedAt);
                    item.ActualReturnAt = MoveVN.Application.Modules.Bookings.Services.CheckoutReportService.ResolveReturnAt(
                        item.ActualReturnAt, item.PickupConfirmedAt, checkOutCreatedAt);
                }
            }
        }
    }
}
