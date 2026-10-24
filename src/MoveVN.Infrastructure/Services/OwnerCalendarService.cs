using System.Data;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Calendar;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

/// <summary>Read-only owner operations view. No booking status, availability or money is changed.</summary>
public sealed class OwnerCalendarService(AppDbContext db, TimeProvider clock) : IOwnerCalendarService
{
    private static readonly string[] HandedOver = ["InProgress", "Returning"];
    private static readonly string[] Confirmed = ["Approved", "DepositPaid", "Confirmed"];
    private sealed record Trip(long Id, long VehicleId, string Code, string Status, DateTime Start, DateTime End, DateTime? ActualStart, DateTime? ActualReturn);

    public async Task<OwnerCalendarResponse> GetAsync(long ownerId, OwnerCalendarRequest request, CancellationToken ct = default)
    {
        if (ownerId <= 0) throw new ArgumentException("Phiên đăng nhập không hợp lệ.");
        var now = clock.GetUtcNow().UtcDateTime;
        var (from, to) = request.Validate(now);
        var start = RentalAvailabilityRules.InputToUtc(from.ToDateTime(TimeOnly.MinValue));
        var end = RentalAvailabilityRules.InputToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue));
        var buffer = TimeSpan.FromMinutes(RentalAvailabilityRules.TurnaroundMinutes);
        var searchStart = (start < now ? start : now) - buffer;
        var tomorrow = now.AddDays(1);
        var searchEnd = (end > tomorrow ? end : tomorrow) + buffer;
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(db.Database.ProviderName?.Contains("Sqlite") == true ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct) : null;
        var vehicles = db.Vehicles.AsNoTracking().Where(v => v.OwnerId == ownerId);
        if (!string.IsNullOrEmpty(request.VehicleType)) vehicles = vehicles.Where(v => v.VehicleType == request.VehicleType);
        var keyword = request.Keyword?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(keyword)) vehicles = vehicles.Where(v => v.LicensePlate.ToLower().Contains(keyword)
            || (v.Brand.Name + " " + v.Model.Name).ToLower().Contains(keyword));
        var fleet = await vehicles.OrderBy(v => v.LicensePlate).ThenBy(v => v.Id)
            .Select(v => new { v.Id, Name = v.Brand.Name + " " + v.Model.Name, v.LicensePlate, v.VehicleType, v.Status }).ToListAsync(ct);
        var ids = fleet.Select(v => v.Id).ToArray();
        // Require both vehicle ownership and booking ownership, even for inconsistent legacy data.
        var trips = await db.Bookings.AsNoTracking().Where(b => b.OwnerId == ownerId && ids.Contains(b.VehicleId)
                && (RentalAvailabilityRules.BlockingStatuses.Contains(b.Status) || RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status)))
            .Select(b => new { b.Id, b.VehicleId, b.BookingCode, b.Status, Start = b.StartDate, End = b.EndDate,
                ActualStart = db.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "InProgress").Select(h => (DateTime?)h.CreatedAt).Min(),
                ActualReturn = db.InspectionReports.Where(r => r.BookingId == b.Id && r.Type == "CheckOut").Select(r => r.ActualReturnAt).FirstOrDefault() })
            .Where(b => HandedOver.Contains(b.Status) || ((b.ActualStart ?? b.Start) < searchEnd && b.End > searchStart)
                || (b.ActualReturn >= searchStart && b.ActualReturn < searchEnd))
            .Select(b => new Trip(b.Id, b.VehicleId, b.BookingCode, b.Status, b.Start, b.End, b.ActualStart, b.ActualReturn)).ToListAsync(ct);
        var today = RentalAvailabilityRules.VietnamDate(now);
        var minDay = from < today ? from : today;
        var maxDay = to > today ? to : today;
        var blocked = await db.BlockedDates.AsNoTracking().Where(b => ids.Contains(b.VehicleId) && b.StartDate <= maxDay && b.EndDate >= minDay).ToListAsync(ct);
        var byVehicle = trips.ToLookup(b => b.VehicleId);
        var blocksByVehicle = blocked.ToLookup(b => b.VehicleId);
        var rows = fleet.Select(v =>
        {
            var bookings = byVehicle[v.Id].ToList();
            var events = new List<OwnerCalendarEvent>();
            void Add(OwnerCalendarEvent item) { if (item.StartAt < item.EndAt && item.StartAt < end && item.EndAt > start) events.Add(item); }
            foreach (var b in bookings)
            {
                var occupiedStart = b.ActualStart.HasValue && b.ActualStart < b.Start ? b.ActualStart.Value : b.Start;
                var returned = RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status);
                var returnAt = returned ? b.ActualReturn ?? b.End : b.End;
                var kind = b.Status == "Pending" ? "Pending" : returned ? "Finished" : "Booking";
                Add(new($"booking-{b.Id}", kind, occupiedStart, returnAt, b.Id, b.Code, b.Status, b.Code, returned && b.ActualReturn == null));
                if (!returned) Add(new($"before-{b.Id}", "Preparation", occupiedStart - buffer, occupiedStart, b.Id, b.Code, b.Status, "Chuẩn bị giao xe"));
                Add(new($"after-{b.Id}", "Preparation", returnAt, returnAt + buffer, b.Id, b.Code, b.Status,
                    returned ? "Kiểm tra, vệ sinh sau chuyến" : "Dự kiến chuẩn bị sau chuyến", returned && b.ActualReturn == null));
                if (HandedOver.Contains(b.Status) && b.End < now)
                    Add(new($"overdue-{b.Id}", "Overdue", b.End, now.AddMinutes(1), b.Id, b.Code, b.Status, "Quá giờ trả, chưa xác nhận nhận lại xe"));
            }
            foreach (var b in blocksByVehicle[v.Id]) Add(new($"blocked-{b.Id}", "Blocked",
                RentalAvailabilityRules.InputToUtc(b.StartDate.ToDateTime(TimeOnly.MinValue)),
                RentalAvailabilityRules.InputToUtc(b.EndDate.AddDays(1).ToDateTime(TimeOnly.MinValue)), null, null, null, b.Reason ?? "Chủ xe chặn lịch"));
            var active = bookings.Where(b => HandedOver.Contains(b.Status)).OrderBy(b => b.End).FirstOrDefault();
            bool Overlaps(DateTime a, DateTime z) => a <= now && z > now;
            var liveBooking = bookings.FirstOrDefault(b => !RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status) && Overlaps(b.Start, b.End));
            var preparing = bookings.Any(b =>
            {
                var returned = RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status);
                var actualStart = b.ActualStart.HasValue && b.ActualStart < b.Start ? b.ActualStart.Value : b.Start;
                var finish = returned ? b.ActualReturn ?? b.End : b.End;
                return (!returned && Overlaps(actualStart - buffer, actualStart)) || Overlaps(finish, finish + buffer);
            });
            var state = active != null ? active.End < now ? "Overdue" : "Rented"
                : blocksByVehicle[v.Id].Any(b => b.StartDate <= today && b.EndDate >= today) ? "Blocked"
                : v.Status != "Approved" ? "Unavailable"
                : liveBooking != null ? liveBooking.Status == "Pending" ? "Pending" : "Reserved"
                : preparing ? "Preparing" : "Available";
            var current = active ?? liveBooking;
            return new OwnerCalendarVehicle { VehicleId = v.Id, Name = v.Name, LicensePlate = v.LicensePlate, VehicleType = v.VehicleType,
                ListingStatus = v.Status, NowState = state, ActiveBookingId = current?.Id, ActiveBookingCode = current?.Code,
                Events = events.OrderBy(e => e.StartAt).ThenBy(e => e.Id).ToList() };
        }).ToList();
        var summary = new OwnerCalendarSummary(rows.Count, rows.Count(r => r.NowState == "Available"), rows.Count(r => r.NowState == "Rented"),
            rows.Count(r => r.NowState == "Blocked"), rows.Count(r => r.NowState == "Overdue"),
            trips.Count(b => Confirmed.Contains(b.Status) && b.Start >= now && b.Start < tomorrow),
            trips.Count(b => HandedOver.Contains(b.Status) && b.End >= now && b.End < tomorrow));
        var filtered = rows.Where(v => string.IsNullOrEmpty(request.State) || v.NowState == request.State).ToList();
        if (tx != null) await tx.CommitAsync(ct);
        return new() { FromDate = from, ToDate = to, GeneratedAt = now, Summary = summary,
            Vehicles = new() { Page = request.Page, PageSize = request.PageSize, TotalCount = filtered.Count,
                Items = filtered.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToList() } };
    }
}
