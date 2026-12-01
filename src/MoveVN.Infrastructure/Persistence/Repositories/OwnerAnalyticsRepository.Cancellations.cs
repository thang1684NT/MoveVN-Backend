using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed partial class OwnerAnalyticsRepository
{
    private sealed record CancellationEntry(long BookingId, DateTime RecordedAt, string Type, decimal Amount);

    private async Task<OwnerCancellationBreakdown> ReadCancellationIncomeAsync(IQueryable<Booking> bookings,
        IQueryable<Vehicle> fleet, long ownerId, OwnerAnalyticsRequest request, ReportPeriod period, CancellationToken ct)
    {
        // Use the same completed owner-wallet entries and confirmed surcharge history as the summary.
        // The cohort is determined by receipt date, even when the booking was created in an older period.
        var entries = await (from entry in db.WalletTransactions.AsNoTracking()
            join wallet in db.Wallets.AsNoTracking() on entry.WalletId equals wallet.Id
            join booking in bookings on entry.ReferenceId equals (long?)booking.Id
            where wallet.UserId == ownerId && entry.Status == "Completed" && CancellationIncomeTypes.Contains(entry.Type)
                && entry.CreatedAt >= period.StartUtc && entry.CreatedAt < period.EndUtc
            select new CancellationEntry(booking.Id, entry.CreatedAt, entry.Type, entry.Amount)).ToListAsync(ct);
        entries.AddRange((await BookingFinanceHistory.ReadSurchargesAsync(db, bookings, ct))
            .Where(r => r.CreatedAt >= period.StartUtc && r.CreatedAt < period.EndUtc)
            .Select(r => new CancellationEntry(r.BookingId, r.CreatedAt, r.Type, r.Amount)));

        var groups = entries.Where(e => e.Amount != 0).GroupBy(e => e.BookingId)
            .OrderByDescending(g => g.Max(e => e.RecordedAt)).ThenByDescending(g => g.Key).ToList();
        var count = groups.Count;
        var page = Math.Min(request.BookingPage, Math.Max(1, (count + request.PageSize - 1) / request.PageSize));
        var selected = groups.Skip((page - 1) * request.PageSize).Take(request.PageSize).ToList();
        var ids = selected.Select(g => g.Key).ToArray();
        var metadata = await (from booking in bookings
            join vehicle in fleet on booking.VehicleId equals vehicle.Id
            where ids.Contains(booking.Id)
            select new { booking.Id, booking.BookingCode, booking.VehicleId,
                VehicleName = vehicle.Brand.Name + " " + vehicle.Model.Name, vehicle.LicensePlate }).ToDictionaryAsync(b => b.Id, ct);
        var items = selected.Select(group =>
        {
            var booking = metadata[group.Key];
            return new OwnerCancellationBooking(booking.Id, booking.BookingCode, booking.VehicleId,
                booking.VehicleName, booking.LicensePlate, group.Max(e => e.RecordedAt),
                group.Where(e => e.Amount > 0 && e.Type == WalletTransactionType.BookingEarning).Sum(e => e.Amount),
                group.Where(e => e.Amount > 0 && e.Type is WalletTransactionType.Penalty or "WalletSurchargeAdjustment").Sum(e => e.Amount),
                group.Where(e => e.Amount > 0 && e.Type == "ExternalSurcharge").Sum(e => e.Amount),
                group.Where(e => e.Amount < 0 || (e.Amount > 0 && e.Type is not (WalletTransactionType.BookingEarning
                    or WalletTransactionType.Penalty or "WalletSurchargeAdjustment" or "ExternalSurcharge"))).Sum(e => e.Amount),
                group.OrderByDescending(e => e.RecordedAt).ThenBy(e => e.Type).ThenBy(e => e.Amount)
                    .Select(e => new OwnerCancellationTransaction(e.RecordedAt, e.Type, e.Amount)).ToList());
        }).ToList();
        return new(entries.Sum(e => e.Amount), new PagedResult<OwnerCancellationBooking>
            { Items = items, TotalCount = count, Page = page, PageSize = request.PageSize });
    }
}
