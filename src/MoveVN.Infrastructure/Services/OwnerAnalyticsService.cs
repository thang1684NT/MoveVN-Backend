using System.Data;
using System.Globalization;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services;

/// <summary>Owner-scoped, read-only analytics. Money is read from completed wallet postings, never inferred from deposits.</summary>
public sealed class OwnerAnalyticsService(AppDbContext db, TimeProvider clock) : IOwnerAnalyticsService
{
    private static readonly string[] ConfirmedStatuses = ["Approved", "Confirmed", "DepositPaid", "InProgress", "Returning", "Returned", "Completed"];
    private static readonly string[] IncomeTypes = [WalletTransactionType.BookingEarning, WalletTransactionType.SponsorSubsidy, WalletTransactionType.BookingEarningReversal];
    private sealed record Fleet(long Id, string Name, string Plate, string Type, string Status, string? Image, DateTime CreatedAt);
    private sealed record Trip(long Id, long VehicleId, DateTime CreatedAt, DateTime Start, DateTime End, string Status, decimal Value, DateTime? CompletedAt);
    private sealed record Posting(long VehicleId, DateTime CreatedAt, string Type, decimal Amount);
    private sealed record Rating(long VehicleId, DateTime CreatedAt, byte Value);

    private static readonly List<OwnerAnalyticsDefinition> Definitions =
    [
        new("confirmedBookings", "Đơn hợp lệ", "Đơn được tạo trong kỳ và hiện ở trạng thái đã duyệt, đã cọc, đang thuê, đang trả hoặc hoàn tất. Không tính đơn chờ duyệt, hủy, từ chối."),
        new("completedTripValue", "Giá trị chuyến hoàn tất", "Tổng giá trị booking hiện đã hoàn tất, theo CompletedAt hoặc lần đầu chuyển sang Completed trong lịch sử. Đây là giá trị đơn, không phải lợi nhuận hay số tiền đã nhận."),
        new("walletIncome", "Thu nhập ghi nhận qua ví", "Tổng BookingEarning, tài trợ voucher SponsorSubsidy và điều chỉnh BookingEarningReversal có trạng thái Completed trong ví của bạn, theo thời điểm giao dịch. Có thể gồm bồi hoàn hủy đơn. Không gồm nạp/rút ví, tiền cọc đang giữ, thanh toán trực tiếp hay bồi thường tranh chấp."),
        new("utilizationRate", "Tỷ lệ ngày có lịch thuê", "Số ngày lịch Việt Nam có ít nhất một đơn hợp lệ giao với kỳ / số ngày xe đã tồn tại trong kỳ. Không đếm trùng ngày, ngày trả đúng 00:00 không tính thêm. Không loại ngày khóa lịch hoặc chưa duyệt; chỉ số phản ánh lịch thuê, không xác nhận xe đã thực sự vận hành."),
        new("cancellationRate", "Tỷ lệ hủy", "Số đơn được tạo trong kỳ hiện có trạng thái Cancelled / tổng đơn được tạo trong kỳ. Đơn bị từ chối được thống kê riêng."),
        new("averageRating", "Đánh giá trong kỳ", "Chỉ tính đánh giá công khai của khách thuê cho xe của booking tương ứng, được tạo trong kỳ. Chưa có đánh giá hiển thị là chưa có dữ liệu."),
        new("comparison", "So sánh kỳ trước", "Kỳ trước liền kề có cùng số ngày. Tất cả ngày và nhóm ngày/tuần/tháng theo giờ Việt Nam UTC+7. Trạng thái booking và thông tin xe là hiện trạng lúc đọc báo cáo.")
    ];

    public async Task<OwnerAnalyticsResponse> GetAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default)
    {
        if (ownerId <= 0) throw new ArgumentException("Tài khoản không hợp lệ.");
        var now = clock.GetUtcNow().UtcDateTime;
        var period = request.Validate(now);
        var previous = period.Previous;
        await using var tx = db.Database.IsRelational()
            ? await db.Database.BeginTransactionAsync(db.Database.ProviderName?.Contains("Sqlite") == true
                ? IsolationLevel.Serializable : IsolationLevel.RepeatableRead, ct) : null;
        var ownerFleet = db.Vehicles.AsNoTracking().Where(v => v.OwnerId == ownerId);
        if (request.VehicleId.HasValue && !await ownerFleet.AnyAsync(v => v.Id == request.VehicleId, ct))
            throw new KeyNotFoundException();
        var options = await ownerFleet.OrderBy(v => v.Id).Select(v => new OwnerVehicleOption(v.Id,
            v.Brand.Name + " " + v.Model.Name, v.LicensePlate)).ToListAsync(ct);
        var fleet = await ownerFleet.Where(v => v.CreatedAt < period.EndUtc && (!request.VehicleId.HasValue || v.Id == request.VehicleId))
            .Select(v => new Fleet(v.Id, v.Brand.Name + " " + v.Model.Name, v.LicensePlate, v.VehicleType, v.Status,
                db.VehicleImages.Where(i => i.VehicleId == v.Id).OrderByDescending(i => i.IsPrimary).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => i.ImageUrl).FirstOrDefault(), v.CreatedAt))
            .ToListAsync(ct);
        var ids = fleet.Select(v => v.Id).ToArray();
        var scopedTrips = db.Bookings.AsNoTracking().Where(b => b.OwnerId == ownerId && ids.Contains(b.VehicleId));
        var projectedTrips = scopedTrips.Select(b => new { b.Id, b.VehicleId, b.CreatedAt, Start = b.StartDate, End = b.EndDate, b.Status, Value = b.TotalAmount,
            CompletedAt = b.CompletedAt ?? db.BookingStatusHistory.Where(h => h.BookingId == b.Id && h.ToStatus == "Completed").Select(h => (DateTime?)h.CreatedAt).Min() });
        var missingDates = await projectedTrips.CountAsync(b => b.Status == "Completed" && b.CompletedAt == null, ct);
        // Only compact rows that can affect this period or its comparison are loaded; no customer identity is projected.
        var tripRows = await projectedTrips.Where(b => (b.CreatedAt >= previous.StartUtc && b.CreatedAt < period.EndUtc)
                || (b.Status == "Completed" && b.CompletedAt >= previous.StartUtc && b.CompletedAt < period.EndUtc)
                || (ConfirmedStatuses.Contains(b.Status) && b.Start < period.EndUtc && b.End > previous.StartUtc && b.End > b.Start))
            .ToListAsync(ct);
        var trips = tripRows.Select(b => new Trip(b.Id, b.VehicleId, b.CreatedAt, b.Start, b.End, b.Status, b.Value, b.CompletedAt)).ToList();
        var postings = await (from p in db.WalletTransactions.AsNoTracking()
                              join w in db.Wallets.AsNoTracking() on p.WalletId equals w.Id
                              join b in db.Bookings.AsNoTracking() on p.ReferenceId equals (long?)b.Id
                              where w.UserId == ownerId && b.OwnerId == ownerId && ids.Contains(b.VehicleId)
                                && p.Status == "Completed" && IncomeTypes.Contains(p.Type)
                                && p.CreatedAt >= previous.StartUtc && p.CreatedAt < period.EndUtc
                              select new Posting(b.VehicleId, p.CreatedAt, p.Type, p.Amount)).ToListAsync(ct);
        var ratings = await (from r in db.Reviews.AsNoTracking()
                             join b in db.Bookings.AsNoTracking() on r.BookingId equals b.Id
                             where b.OwnerId == ownerId && r.VehicleId == b.VehicleId && r.ReviewerId == b.CustomerId
                                && r.IsPublic && r.Rating >= 1 && r.Rating <= 5 && ids.Contains(b.VehicleId)
                                && r.CreatedAt >= previous.StartUtc && r.CreatedAt < period.EndUtc
                             select new Rating(b.VehicleId, r.CreatedAt, r.Rating)).ToListAsync(ct);
        var rows = fleet.Select(v => VehicleRow(v, period, trips, postings, ratings)).ToList();
        var ordered = request.Sort switch
        {
            "bookings" => rows.OrderByDescending(v => v.ConfirmedBookings).ThenByDescending(v => v.WalletIncome).ThenBy(v => v.VehicleId),
            "utilization" => rows.OrderByDescending(v => v.UtilizationRate).ThenByDescending(v => v.BookedDays).ThenBy(v => v.VehicleId),
            _ => rows.OrderByDescending(v => v.WalletIncome).ThenByDescending(v => v.ConfirmedBookings).ThenBy(v => v.VehicleId)
        };
        var result = new OwnerAnalyticsResponse
        {
            Period = period, ComparisonPeriod = previous, GeneratedAt = now, CompletedWithoutDateCount = missingDates,
            Summary = Metrics(period, fleet, trips, postings, ratings), PreviousSummary = Metrics(previous, fleet, trips, postings, ratings),
            VehicleOptions = options, Trend = Trend(period, trips, postings), Definitions = Definitions,
            TopBookedVehicles = rows.Where(v => v.ConfirmedBookings > 0).OrderByDescending(v => v.ConfirmedBookings).ThenByDescending(v => v.WalletIncome).ThenBy(v => v.VehicleId).Take(5).ToList(),
            TopIncomeVehicles = rows.Where(v => v.WalletIncome > 0).OrderByDescending(v => v.WalletIncome).ThenByDescending(v => v.ConfirmedBookings).ThenBy(v => v.VehicleId).Take(5).ToList(),
            Vehicles = new PagedResult<OwnerVehicleAnalytics> { Items = ordered.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToList(), TotalCount = rows.Count, Page = request.Page, PageSize = request.PageSize },
            AllVehicles = ordered.ToList()
        };
        if (tx is not null) await tx.CommitAsync(ct);
        return result;
    }

    private static bool In(DateTime value, ReportPeriod p) => value >= p.StartUtc && value < p.EndUtc;
    private static DateOnly Local(DateTime value) => DateOnly.FromDateTime(value.AddHours(7));

    private static (int Booked, int Fleet) Days(Fleet vehicle, ReportPeriod p, IEnumerable<Trip> trips)
    {
        var first = Math.Max(p.FromDate.DayNumber, Local(vehicle.CreatedAt).DayNumber);
        var last = p.ToDate.DayNumber;
        if (first > last) return (0, 0);
        var days = new HashSet<int>();
        foreach (var trip in trips.Where(b => b.VehicleId == vehicle.Id && ConfirmedStatuses.Contains(b.Status) && b.End > b.Start
            && b.Start < p.EndUtc && b.End > p.StartUtc))
        {
            var from = Math.Max(first, Local(trip.Start).DayNumber);
            var until = Math.Min(last, Local(trip.End.AddTicks(-1)).DayNumber);
            for (var day = from; day <= until; day++) days.Add(day);
        }
        return (days.Count, last - first + 1);
    }

    private static OwnerAnalyticsMetrics Metrics(ReportPeriod p, List<Fleet> fleet, List<Trip> trips, List<Posting> postings, List<Rating> ratings)
    {
        var created = trips.Where(b => In(b.CreatedAt, p)).ToList();
        var completed = trips.Where(b => b.Status == "Completed" && b.CompletedAt.HasValue && In(b.CompletedAt.Value, p)).ToList();
        var money = postings.Where(x => In(x.CreatedAt, p)).ToList();
        var reviews = ratings.Where(x => In(x.CreatedAt, p)).ToList();
        var days = fleet.Select(v => Days(v, p, trips)).ToList();
        var existing = fleet.Where(v => v.CreatedAt < p.EndUtc).ToList();
        var bookedIds = created.Where(b => ConfirmedStatuses.Contains(b.Status)).Select(b => b.VehicleId).ToHashSet();
        return new()
        {
            Vehicles = existing.Count, BookingsCreated = created.Count, ConfirmedBookings = created.Count(b => ConfirmedStatuses.Contains(b.Status)),
            CancelledBookings = created.Count(b => b.Status == "Cancelled"), RejectedBookings = created.Count(b => b.Status == "Rejected"),
            CompletedTrips = completed.Count, CompletedTripValue = completed.Sum(b => b.Value),
            WalletIncome = money.Sum(x => x.Amount), BookingEarnings = money.Where(x => x.Type == WalletTransactionType.BookingEarning).Sum(x => x.Amount),
            SponsorIncome = money.Where(x => x.Type == WalletTransactionType.SponsorSubsidy).Sum(x => x.Amount),
            IncomeReversals = money.Where(x => x.Type == WalletTransactionType.BookingEarningReversal).Sum(x => x.Amount),
            BookedDays = days.Sum(x => x.Booked), FleetDays = days.Sum(x => x.Fleet), VehiclesWithoutBookings = existing.Count(v => !bookedIds.Contains(v.Id)),
            ReviewCount = reviews.Count, AverageRating = reviews.Count == 0 ? null : Math.Round(reviews.Average(r => (decimal)r.Value), 2)
        };
    }

    private static OwnerVehicleAnalytics VehicleRow(Fleet v, ReportPeriod p, List<Trip> trips, List<Posting> postings, List<Rating> ratings)
    {
        var m = Metrics(p, [v], trips.Where(t => t.VehicleId == v.Id).ToList(), postings.Where(t => t.VehicleId == v.Id).ToList(), ratings.Where(t => t.VehicleId == v.Id).ToList());
        return new()
        {
            VehicleId = v.Id, Name = string.IsNullOrWhiteSpace(v.Name) ? $"Xe #{v.Id}" : v.Name.Trim(), LicensePlate = v.Plate, VehicleType = v.Type, Status = v.Status, ImageUrl = v.Image,
            Vehicles = 1, BookingsCreated = m.BookingsCreated, ConfirmedBookings = m.ConfirmedBookings, CancelledBookings = m.CancelledBookings, RejectedBookings = m.RejectedBookings,
            CompletedTrips = m.CompletedTrips, CompletedTripValue = m.CompletedTripValue, WalletIncome = m.WalletIncome,
            BookingEarnings = m.BookingEarnings, SponsorIncome = m.SponsorIncome, IncomeReversals = m.IncomeReversals,
            BookedDays = m.BookedDays, FleetDays = m.FleetDays, VehiclesWithoutBookings = m.VehiclesWithoutBookings, ReviewCount = m.ReviewCount, AverageRating = m.AverageRating
        };
    }

    private static List<OwnerTrendPoint> Trend(ReportPeriod p, List<Trip> trips, List<Posting> postings)
    {
        return Enumerable.Range(0, p.Days).Select(i => p.Bucket(p.FromDate.AddDays(i))).Distinct().Select(bucket =>
        {
            var created = trips.Where(b => In(b.CreatedAt, p) && p.Bucket(Local(b.CreatedAt)) == bucket).ToList();
            var completed = trips.Where(b => b.Status == "Completed" && b.CompletedAt.HasValue && In(b.CompletedAt.Value, p) && p.Bucket(Local(b.CompletedAt.Value)) == bucket).ToList();
            var label = p.Granularity == "month" ? bucket.ToString("MM/yyyy") : p.Granularity == "week" ? "Tuần " + bucket.ToString("dd/MM") : bucket.ToString("dd/MM");
            return new OwnerTrendPoint(bucket.ToString("yyyy-MM-dd"), label, created.Count, created.Count(b => ConfirmedStatuses.Contains(b.Status)),
                completed.Count, completed.Sum(b => b.Value), postings.Where(x => In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount));
        }).ToList();
    }

    public async Task<byte[]> ExportAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default)
    {
        var report = await GetAsync(ownerId, request, ct);
        using var book = new XLWorkbook();
        book.Properties.Author = "MoveVN"; book.Properties.Title = "Thống kê chủ xe";
        Sheet(book, "Thông tin", ["Thông tin", "Giá trị"], [
            ["Từ ngày", report.Period.FromDate.ToString("dd/MM/yyyy")], ["Đến ngày", report.Period.ToDate.ToString("dd/MM/yyyy")],
            ["Múi giờ", report.TimeZone], ["Tạo lúc", report.GeneratedAt.AddHours(7).ToString("HH:mm dd/MM/yyyy")],
            ["Phạm vi", request.VehicleId.HasValue ? "Xe #" + request.VehicleId : "Toàn bộ đội xe của bạn"],
            ["Kỳ trước", $"{report.ComparisonPeriod.FromDate:dd/MM/yyyy} – {report.ComparisonPeriod.ToDate:dd/MM/yyyy}"],
            ["Chuyến hoàn tất thiếu mốc thời gian (toàn bộ xe đã chọn)", report.CompletedWithoutDateCount],
            .. report.Definitions.Select(d => new object?[] { d.Label, d.Description })]);
        var m = report.Summary; var before = report.PreviousSummary;
        Sheet(book, "Tổng quan", ["Chỉ số", "Kỳ đã chọn", "Kỳ trước"], [
            ["Yêu cầu tạo mới", m.BookingsCreated, before.BookingsCreated], ["Đơn hợp lệ", m.ConfirmedBookings, before.ConfirmedBookings],
            ["Chuyến hoàn tất", m.CompletedTrips, before.CompletedTrips], ["Giá trị chuyến hoàn tất (VND)", m.CompletedTripValue, before.CompletedTripValue],
            ["Thu nhập qua ví (VND)", m.WalletIncome, before.WalletIncome], ["Thu nhập booking (VND)", m.BookingEarnings, before.BookingEarnings],
            ["Tài trợ voucher (VND)", m.SponsorIncome, before.SponsorIncome], ["Điều chỉnh thu nhập (VND)", m.IncomeReversals, before.IncomeReversals],
            ["Đơn hủy", m.CancelledBookings, before.CancelledBookings], ["Tỷ lệ hủy (%)", m.CancellationRate, before.CancellationRate],
            ["Tỷ lệ ngày có lịch thuê (%)", m.UtilizationRate, before.UtilizationRate], ["Xe chưa có đơn hợp lệ", m.VehiclesWithoutBookings, before.VehiclesWithoutBookings],
            ["Đánh giá trung bình", m.AverageRating, before.AverageRating]]);
        Sheet(book, "Xu hướng", ["Kỳ", "Yêu cầu mới", "Đơn hợp lệ", "Chuyến hoàn tất", "Giá trị chuyến hoàn tất (VND)", "Thu nhập qua ví (VND)"],
            report.Trend.Select(t => new object?[] { t.Period, t.BookingsCreated, t.ConfirmedBookings, t.CompletedTrips, t.CompletedTripValue, t.WalletIncome }));
        Sheet(book, "Hiệu quả xe", ["Mã xe", "Tên xe", "Biển số", "Loại xe", "Yêu cầu mới", "Đơn hợp lệ", "Chuyến hoàn tất", "Giá trị chuyến hoàn tất (VND)", "Thu nhập qua ví (VND)", "Ngày có lịch", "Ngày đội xe", "Tỷ lệ lịch thuê (%)", "Đơn hủy", "Đơn từ chối", "Đánh giá", "Số đánh giá"],
            report.AllVehicles.Select(v => new object?[] { v.VehicleId, v.Name, v.LicensePlate, v.VehicleType == "Car" ? "Ô tô" : "Xe máy", v.BookingsCreated, v.ConfirmedBookings, v.CompletedTrips, v.CompletedTripValue, v.WalletIncome, v.BookedDays, v.FleetDays, v.UtilizationRate, v.CancelledBookings, v.RejectedBookings, v.AverageRating, v.ReviewCount }));
        using var stream = new MemoryStream(); book.SaveAs(stream); return stream.ToArray();
    }

    private static void Sheet(XLWorkbook book, string name, string[] headers, IEnumerable<object?[]> rows)
    {
        var sheet = book.Worksheets.Add(name);
        for (var col = 0; col < headers.Length; col++) sheet.Cell(1, col + 1).SetValue(headers[col]);
        var index = 2;
        foreach (var row in rows)
        {
            for (var col = 0; col < row.Length; col++)
            {
                var cell = sheet.Cell(index, col + 1);
                if (row[col] is null) continue;
                if (row[col] is decimal or double or int or long) { cell.SetValue(Convert.ToDouble(row[col], CultureInfo.InvariantCulture)); cell.Style.NumberFormat.Format = "#,##0.##"; }
                else cell.SetValue(Convert.ToString(row[col], CultureInfo.InvariantCulture) ?? "");
            }
            index++;
        }
        sheet.Range(1, 1, 1, headers.Length).Style.Fill.BackgroundColor = XLColor.FromHtml("#6d28d9");
        sheet.Range(1, 1, 1, headers.Length).Style.Font.FontColor = XLColor.White;
        sheet.Range(1, 1, 1, headers.Length).Style.Font.Bold = true;
        sheet.SheetView.FreezeRows(1); sheet.Range(1, 1, Math.Max(1, index - 1), headers.Length).SetAutoFilter();
        sheet.Columns().AdjustToContents(8, 45); sheet.Style.Font.FontName = "Calibri"; sheet.Style.Font.FontSize = 11;
        if (name == "Thông tin") { sheet.Column(2).Width = 100; sheet.Column(2).Style.Alignment.WrapText = true; sheet.RowsUsed().AdjustToContents(); }
    }
}
