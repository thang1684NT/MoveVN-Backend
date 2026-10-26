using System.Data;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public sealed class OwnerAnalyticsRepository(AppDbContext db) : IOwnerAnalyticsRepository
{
    private static readonly string[] ConfirmedStatuses = ["Approved", "Confirmed", "DepositPaid", "InProgress", "Returning", "Returned", "Completed"];
    private static readonly string[] IncomeTypes = [WalletTransactionType.BookingEarning, WalletTransactionType.SponsorSubsidy, WalletTransactionType.BookingEarningReversal, WalletTransactionType.PlatformFeeRevenue];

    public async Task<OwnerAnalyticsData> ReadAsync(long? ownerId, OwnerAnalyticsRequest request, ReportPeriod period, CancellationToken ct)
    {
        var previous = period.Previous;
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(db.Database.ProviderName?.Contains("Sqlite") == true
                ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct) : null;
        var ownerFleet = db.Vehicles.AsNoTracking().Where(v => (!ownerId.HasValue || v.OwnerId == ownerId.Value));
        if (request.VehicleId.HasValue && !await ownerFleet.AnyAsync(v => v.Id == request.VehicleId, ct))
            throw new KeyNotFoundException();
        var options = await ownerFleet.OrderBy(v => v.Id).Select(v => new OwnerVehicleOption(v.Id,
            v.Brand.Name + " " + v.Model.Name, v.LicensePlate)).ToListAsync(ct);
        var fleet = await ownerFleet.Where(v => v.CreatedAt < period.EndUtc && (!request.VehicleId.HasValue || v.Id == request.VehicleId))
            .Select(v => new AnalyticsFleet(v.Id, v.Brand.Name + " " + v.Model.Name, v.LicensePlate, v.VehicleType, v.Status,
                db.VehicleImages.Where(i => i.VehicleId == v.Id).OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => i.ImageUrl).FirstOrDefault(), v.CreatedAt))
            .ToListAsync(ct);
        var ids = fleet.Select(v => v.Id).ToArray();
        var scopedTrips = db.Bookings.AsNoTracking().Where(b => (!ownerId.HasValue || b.OwnerId == ownerId.Value) && ids.Contains(b.VehicleId));
        var projectedTrips = scopedTrips.Select(b => new { b.Id, b.VehicleId, b.CreatedAt, Start = b.StartDate, End = b.EndDate, b.Status, Value = b.TotalAmount,
            CompletedAt = b.CompletedAt ?? db.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "Completed").Select(h => (DateTime?)h.CreatedAt).Min() });
        var missingDates = await projectedTrips.CountAsync(b => b.Status == "Completed" && b.CompletedAt == null, ct);
        // Only compact rows that can affect this period or its comparison are loaded; no customer identity is projected.
        var tripRows = await projectedTrips.Where(b => (b.CreatedAt >= previous.StartUtc && b.CreatedAt < period.EndUtc)
                || (b.Status == "Completed" && b.CompletedAt >= previous.StartUtc && b.CompletedAt < period.EndUtc)
                || (ConfirmedStatuses.Contains(b.Status) && b.Start < period.EndUtc && b.End > previous.StartUtc && b.End > b.Start))
            .ToListAsync(ct);
        var trips = tripRows.Select(b => new AnalyticsTrip(b.Id, b.VehicleId, b.CreatedAt, b.Start, b.End, b.Status, b.Value, b.CompletedAt)).ToList();
        var postings = await (from p in db.WalletTransactions.AsNoTracking()
                              join w in db.Wallets.AsNoTracking() on p.WalletId equals w.Id
                              join b in db.Bookings.AsNoTracking() on p.ReferenceId equals (long?)b.Id
                              where (w.UserId == b.OwnerId || p.Type == WalletTransactionType.PlatformFeeRevenue) && (!ownerId.HasValue || b.OwnerId == ownerId.Value) && ids.Contains(b.VehicleId)
                                && p.Status == "Completed" && IncomeTypes.Contains(p.Type)
                                && p.CreatedAt >= previous.StartUtc && p.CreatedAt < period.EndUtc
                              select new AnalyticsPosting(b.VehicleId, p.CreatedAt, p.Type, p.Amount)).ToListAsync(ct);
        var ratings = await (from r in db.Reviews.AsNoTracking()
                             join b in db.Bookings.AsNoTracking() on r.BookingId equals b.Id
                             where (!ownerId.HasValue || b.OwnerId == ownerId.Value) && r.VehicleId == b.VehicleId && r.ReviewerId == b.CustomerId
                                && r.IsPublic && r.Rating >= 1 && r.Rating <= 5 && ids.Contains(b.VehicleId)
                                && r.CreatedAt >= previous.StartUtc && r.CreatedAt < period.EndUtc
                             select new AnalyticsRating(b.VehicleId, r.CreatedAt, r.Rating)).ToListAsync(ct);

        var disputeQuery = from d in db.Disputes.AsNoTracking()
            join b in scopedTrips on d.BookingId equals b.Id
            where d.CreatedAt < period.EndUtc
            select new { d.Id, b.VehicleId, d.BookingId, b.BookingCode, d.CreatedAt, d.Status, d.ResolvedAt, d.IsTrafficFine };
        var disputes = await disputeQuery.Select(d => new AnalyticsDispute(d.VehicleId, d.BookingId, d.CreatedAt, d.Status)).ToListAsync(ct);
        var bookingHistory = new PagedResult<VehicleAnalyticsBooking>();
        var disputeHistory = new PagedResult<VehicleAnalyticsDispute>();
        if (request.VehicleId.HasValue)
        {
            var history = scopedTrips.Where(b => b.CreatedAt >= period.StartUtc && b.CreatedAt < period.EndUtc);
            bookingHistory = new() { Page = request.BookingPage, PageSize = request.PageSize, TotalCount = await history.CountAsync(ct),
                Items = await history.OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id)
                    .Skip((request.BookingPage - 1) * request.PageSize).Take(request.PageSize)
                    .Select(b => new VehicleAnalyticsBooking(b.Id, b.BookingCode, b.CreatedAt, b.StartDate, b.EndDate, b.Status, b.TotalAmount)).ToListAsync(ct) };
            var cases = disputeQuery.Where(d => d.CreatedAt >= period.StartUtc);
            disputeHistory = new() { Page = request.DisputePage, PageSize = request.PageSize, TotalCount = await cases.CountAsync(ct),
                Items = await cases.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
                    .Skip((request.DisputePage - 1) * request.PageSize).Take(request.PageSize)
                    .Select(d => new VehicleAnalyticsDispute(d.Id, d.BookingId, d.BookingCode, d.CreatedAt, d.Status, d.ResolvedAt, d.IsTrafficFine)).ToListAsync(ct) };
        }
        if (tx is not null) await tx.CommitAsync(ct);
        return new() { Options = options, Fleet = fleet, Trips = trips, Postings = postings, Ratings = ratings,
            MissingCompletionDates = missingDates, Disputes = disputes, BookingHistory = bookingHistory, DisputeHistory = disputeHistory };
    }
}
