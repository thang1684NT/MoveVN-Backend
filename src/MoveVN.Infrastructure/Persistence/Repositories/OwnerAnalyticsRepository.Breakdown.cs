using System.Data;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed partial class OwnerAnalyticsRepository
{
    public async Task<OwnerAnalyticsBreakdown> ReadBreakdownAsync(long ownerId, OwnerAnalyticsRequest request,
        ReportPeriod period, CancellationToken ct)
    {
        await using var transaction = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(db.Database.ProviderName?.Contains("Sqlite") == true
                ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct) : null;
        var fleet = db.Vehicles.AsNoTracking().Where(v => v.OwnerId == ownerId);
        if (request.VehicleId is long vehicleId && !await fleet.AnyAsync(v => v.Id == vehicleId, ct))
            throw new KeyNotFoundException();

        var bookings = db.Bookings.AsNoTracking().Where(b => b.OwnerId == ownerId
            && fleet.Any(v => v.Id == b.VehicleId) && (!request.VehicleId.HasValue || b.VehicleId == request.VehicleId));
        var created = bookings.Where(b => b.CreatedAt >= period.StartUtc && b.CreatedAt < period.EndUtc);
        var completed = bookings.Where(b => b.Status == "Completed").Select(b => new
        {
            Booking = b,
            At = b.CompletedAt ?? db.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "Completed")
                .Min(h => (DateTime?)h.CreatedAt)
        }).Where(b => b.At >= period.StartUtc && b.At < period.EndUtc);
        var completedBookings = completed.Select(b => b.Booking);

        OwnerAnalyticsBreakdown result;
        if (request.Section == "cancellations")
        {
            result = new() { Cancellations = await ReadCancellationIncomeAsync(bookings.Where(b => b.Status == "Cancelled"
                && fleet.Any(v => v.Id == b.VehicleId && v.CreatedAt < period.EndUtc)), fleet, ownerId, request, period, ct) };
        }
        else if (request.Section == "cash")
        {
            var rentals = await completed.Select(b => new { At = b.At!.Value, Amount = b.Booking.BasePrice }).ToListAsync(ct);
            var deposits = await DepositPayments(bookings).Where(p => p.PaidAt >= period.StartUtc && p.PaidAt < period.EndUtc)
                .Select(p => new { At = p.PaidAt!.Value, p.Amount }).ToListAsync(ct);
            var held = await created.Where(b => b.EscrowStatus == "Held").Select(b => b.EscrowAmount).ToListAsync(ct);
            DateOnly Bucket(DateTime at) => period.Bucket(DateOnly.FromDateTime(at.AddHours(7)));
            var rentalTrend = rentals.GroupBy(r => Bucket(r.At)).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
            var depositTrend = deposits.GroupBy(r => Bucket(r.At)).ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
            var trend = rentalTrend.Keys.Union(depositTrend.Keys).Order()
                .Select(day => new OwnerCashPoint(day.ToString("yyyy-MM-dd"), rentalTrend.GetValueOrDefault(day),
                    depositTrend.GetValueOrDefault(day))).ToList();
            result = new() { Cash = new(rentals.Sum(r => r.Amount), deposits.Sum(r => r.Amount), held.Sum(), trend) };
        }
        else if (request.Section == "promotions")
        {
            var usages = await (from usage in db.PromotionUsages.AsNoTracking()
                join booking in completedBookings on usage.BookingId equals booking.Id
                join promo in db.Promotions.AsNoTracking() on usage.PromotionId equals promo.Id
                where !usage.IsReleased
                select new { BookingId = booking.Id, PromotionId = promo.Id, promo.Name, promo.Code, usage.DiscountAmount,
                    usage.OwnerPaidAmount, usage.SystemPaidAmount }).ToListAsync(ct);
            result = new()
            {
                Promotions = usages.GroupBy(u => new { u.PromotionId, u.Name, u.Code })
                    .Select(g => new OwnerPromotionFinancials(g.Key.PromotionId, g.Key.Name, g.Key.Code,
                        g.Select(u => u.BookingId).Distinct().Count(), g.Sum(u => u.DiscountAmount),
                        g.Sum(u => u.OwnerPaidAmount), g.Sum(u => u.SystemPaidAmount)))
                    .OrderByDescending(p => p.Discount).ThenBy(p => p.PromotionId).ToList()
            };
        }
        else
        {
            var cohort = request.PromotionId is long promotionId
                ? completedBookings.Where(b => db.PromotionUsages.Any(u => u.BookingId == b.Id && u.PromotionId == promotionId && !u.IsReleased))
                : created;
            result = new() { Bookings = await ReadBookingFinancialsAsync(cohort, fleet, ownerId, request, ct) };
        }

        if (transaction is not null) await transaction.CommitAsync(ct);
        return result;
    }

    private IQueryable<Payment> DepositPayments(IQueryable<Booking> bookings) =>
        from payment in db.Payments.AsNoTracking()
        join booking in bookings on payment.BookingId equals (long?)booking.Id
        where payment.PaidAt != null
            && (payment.Status == PaymentStatus.Paid || payment.Status == PaymentStatus.Refunded
                || payment.Status == PaymentStatus.PartiallyRefunded)
            && (payment.Type == "BookingDeposit" || payment.Type == PaymentService.BookingDepositTopUpType)
        select payment;

    private async Task<PagedResult<OwnerBookingFinancials>> ReadBookingFinancialsAsync(IQueryable<Booking> bookings,
        IQueryable<Vehicle> fleet, long ownerId, OwnerAnalyticsRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(request.BookingStatus))
            bookings = bookings.Where(b => b.Status == request.BookingStatus);
        if (!string.IsNullOrWhiteSpace(request.BookingKeyword))
        {
            var keyword = request.BookingKeyword.Trim().ToLowerInvariant();
            bookings = bookings.Where(b => b.BookingCode.ToLower().Contains(keyword) || fleet.Any(v => v.Id == b.VehicleId
                && (v.LicensePlate.ToLower().Contains(keyword) || (v.Brand.Name + " " + v.Model.Name).ToLower().Contains(keyword))));
        }

        var count = await bookings.CountAsync(ct);
        var page = Math.Min(request.BookingPage, Math.Max(1, (count + request.PageSize - 1) / request.PageSize));
        var rows = await bookings.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id)
            .Skip((page - 1) * request.PageSize).Take(request.PageSize).ToListAsync(ct);
        var ids = rows.Select(b => b.Id).ToArray();
        var items = new List<OwnerBookingFinancials>();
        if (ids.Length > 0)
        {
            var pageBookings = bookings.Where(b => ids.Contains(b.Id));
            var deposits = await DepositPayments(pageBookings).Select(p => new { Id = p.BookingId!.Value, p.Amount }).ToListAsync(ct);
            var directLogs = await (from log in BookingFinanceHistory.DirectReceipts(db)
                join b in pageBookings on log.EntityId equals (long?)b.Id select log).ToListAsync(ct);
            var surcharges = (await BookingFinanceHistory.ReadSurchargesAsync(db, pageBookings, ct)).ToLookup(r => r.BookingId);
            var wallet = await (from entry in db.WalletTransactions.AsNoTracking()
                join account in db.Wallets.AsNoTracking() on entry.WalletId equals account.Id
                join booking in pageBookings on entry.ReferenceId equals (long?)booking.Id
                where account.UserId == ownerId && entry.Status == "Completed" && IncomeTypes.Contains(entry.Type)
                    && entry.Type != WalletTransactionType.PlatformFeeRevenue
                select new { BookingId = booking.Id, entry.Type, entry.Amount }).ToListAsync(ct);
            var vouchers = await db.PromotionUsages.AsNoTracking().Where(u => ids.Contains(u.BookingId) && !u.IsReleased)
                .Select(u => new { u.BookingId, u.OwnerPaidAmount, u.SystemPaidAmount }).ToListAsync(ct);
            var depositsByBooking = deposits.ToLookup(p => p.Id);
            var directByBooking = directLogs.Select(BookingFinanceHistory.ReadDirect).ToLookup(r => r.BookingId);
            var walletByBooking = wallet.ToLookup(w => w.BookingId);
            var vouchersByBooking = vouchers.ToLookup(v => v.BookingId);
            foreach (var b in rows)
            {
                var entries = walletByBooking[b.Id];
                var fees = surcharges[b.Id];
                var promo = vouchersByBooking[b.Id];
                var walletAdjustments = fees.Where(f => f.Type == "WalletSurchargeAdjustment").Sum(f => f.Amount);
                var direct = directByBooking[b.Id];
                var planned = AnalyticsTrip.CalculateDirectPlanned(b.TotalAmount, b.DepositAmount);
                items.Add(new(b.Id, b.BookingCode, b.VehicleId, b.CreatedAt, b.StartDate, b.EndDate, b.Status,
                    b.BasePrice, b.TotalAmount, b.DepositAmount, depositsByBooking[b.Id].Sum(p => p.Amount),
                    b.EscrowStatus == "Held" ? b.EscrowAmount : 0m, b.SecurityDepositAmount, planned,
                    direct.Any() ? direct.Sum(d => d.Amount) : null, entries.Sum(w => w.Amount) + walletAdjustments,
                    entries.Where(w => w.Type == WalletTransactionType.Penalty).Sum(w => w.Amount) + walletAdjustments,
                    fees.Where(f => f.Type == "ExternalSurcharge").Sum(f => f.Amount),
                    b.PromotionCode, b.PromotionDiscount, promo.Any() ? promo.Sum(p => p.OwnerPaidAmount) : null,
                    promo.Any() ? promo.Sum(p => p.SystemPaidAmount) : null,
                    entries.Where(w => w.Type == WalletTransactionType.SponsorSubsidy).Sum(w => w.Amount), b.PlatformFee));
            }
        }

        return new() { Items = items, TotalCount = count, Page = page, PageSize = request.PageSize };
    }
}
