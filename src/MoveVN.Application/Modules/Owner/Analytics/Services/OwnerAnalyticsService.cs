using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Owner.Analytics;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Owner.Analytics.Services;

/// <summary>Read-only vehicle analytics with an explicit owner or system scope. Deposits are never income.</summary>
public sealed class OwnerAnalyticsService(IOwnerAnalyticsRepository repository, IOwnerAnalyticsWorkbookWriter workbook, TimeProvider clock)
    : IOwnerAnalyticsService, IAdminVehicleAnalyticsService
{
    private static readonly string[] ConfirmedStatuses = ["Approved", "Confirmed", "DepositPaid", "InProgress", "Returning", "Returned", "Completed"];
    private static readonly List<OwnerAnalyticsDefinition> Definitions =
    [
        new("confirmedBookings", "Đơn hợp lệ", "Đơn được tạo trong kỳ và hiện ở trạng thái đã duyệt, đã cọc, đang thuê, đang trả hoặc hoàn tất. Không tính đơn chờ duyệt, hủy, từ chối."),
        new("completedTripValue", "Giá trị chuyến hoàn tất", "Tổng giá trị booking hiện đã hoàn tất, theo CompletedAt hoặc lần đầu chuyển sang Completed trong lịch sử. Đây là giá trị đơn, không phải lợi nhuận hay số tiền đã nhận."),
        new("walletIncome", "Thu nhập chủ xe ghi nhận qua ví", "Tổng BookingEarning, tài trợ voucher SponsorSubsidy và điều chỉnh BookingEarningReversal có trạng thái Completed trong ví của chủ xe tương ứng, theo thời điểm giao dịch. Có thể gồm bồi hoàn hủy đơn. Không gồm phí nền tảng, nạp/rút ví, tiền cọc đang giữ, thanh toán trực tiếp hay bồi thường tranh chấp."),
        new("utilizationRate", "Tỷ lệ ngày có lịch thuê", "Số ngày lịch Việt Nam có ít nhất một đơn hợp lệ giao với kỳ / số ngày xe đã tồn tại trong kỳ. Không đếm trùng ngày, ngày trả đúng 00:00 không tính thêm. Không loại ngày khóa lịch hoặc chưa duyệt; chỉ số phản ánh lịch thuê, không xác nhận xe đã thực sự vận hành."),
        new("cancellationRate", "Tỷ lệ hủy", "Số đơn được tạo trong kỳ hiện có trạng thái Cancelled / tổng đơn được tạo trong kỳ. Đơn bị từ chối được thống kê riêng."),
        new("averageRating", "Đánh giá trong kỳ", "Chỉ tính đánh giá công khai của khách thuê cho xe của booking tương ứng, được tạo trong kỳ. Chưa có đánh giá hiển thị là chưa có dữ liệu."),
        new("disputesCreated", "Tranh chấp theo xe", "Đếm hồ sơ tranh chấp tạo trong kỳ, nối qua booking của xe; gồm cả hồ sơ phạt nguội. Đang xử lý và đã xử lý là trạng thái hiện tại của chính nhóm hồ sơ này. Nhiều hồ sơ trên cùng booking vẫn đếm riêng; số chuyến có tranh chấp được đếm theo booking không trùng."),
        new("lifetimeDisputes", "Tranh chấp lũy kế", "Tất cả hồ sơ của xe được tạo trước cuối kỳ đang chọn, kể cả hồ sơ ngoài kỳ. Chủ xe chỉ xem hồ sơ gắn với booking của chính mình."),
        new("platformRevenue", "Phí nền tảng đã ghi nhận", "Chỉ giao dịch PlatformFeeRevenue đã Completed gắn với booking của xe, theo ngày giao dịch. Tách riêng khỏi thu nhập chủ xe; không lấy tiền cọc hay ước tính từ tổng giá trị đơn."),
        new("comparison", "So sánh kỳ trước", "Kỳ trước liền kề có cùng số ngày. Tất cả ngày và nhóm ngày/tuần/tháng theo giờ Việt Nam UTC+7. Trạng thái booking và thông tin xe là hiện trạng lúc đọc báo cáo.")
    ];

    private async Task<OwnerAnalyticsResponse> ReadAsync(long? ownerId, OwnerAnalyticsRequest request, CancellationToken ct)
    {
        if (ownerId is <= 0) throw new ArgumentException("Tài khoản không hợp lệ.");
        var now = clock.GetUtcNow().UtcDateTime;
        var period = request.Validate(now);
        var previous = period.Previous;
        var data = await repository.ReadAsync(ownerId, request, period, ct);
        var fleet = data.Fleet; var trips = data.Trips; var postings = data.Postings; var ratings = data.Ratings;
        var disputes = data.Disputes;
        var rows = fleet.Select(v => VehicleRow(v, period, trips, postings, ratings, disputes)).ToList();
        var ordered = request.Sort switch
        {
            "disputes" => rows.OrderByDescending(v => v.DisputesCreated).ThenByDescending(v => v.OpenDisputes).ThenBy(v => v.VehicleId),
            "platformRevenue" => rows.OrderByDescending(v => v.PlatformRevenue).ThenBy(v => v.VehicleId),
            "bookings" => rows.OrderByDescending(v => v.ConfirmedBookings).ThenByDescending(v => v.WalletIncome).ThenBy(v => v.VehicleId),
            "utilization" => rows.OrderByDescending(v => v.UtilizationRate).ThenByDescending(v => v.BookedDays).ThenBy(v => v.VehicleId),
            _ => rows.OrderByDescending(v => v.WalletIncome).ThenByDescending(v => v.ConfirmedBookings).ThenBy(v => v.VehicleId)
        };
        var result = new OwnerAnalyticsResponse
        {
            Period = period, ComparisonPeriod = previous, GeneratedAt = now, CompletedWithoutDateCount = data.MissingCompletionDates,
            Summary = Metrics(period, fleet, trips, postings, ratings, disputes), PreviousSummary = Metrics(previous, fleet, trips, postings, ratings, disputes),
            IsSystemScope = ownerId is null, BookingHistory = data.BookingHistory, Disputes = data.DisputeHistory,
            VehicleOptions = data.Options, Trend = Trend(period, trips, postings), Definitions = Definitions,
            TopBookedVehicles = rows.Where(v => v.ConfirmedBookings > 0).OrderByDescending(v => v.ConfirmedBookings).ThenByDescending(v => v.WalletIncome).ThenBy(v => v.VehicleId).Take(5).ToList(),
            TopIncomeVehicles = rows.Where(v => v.WalletIncome > 0).OrderByDescending(v => v.WalletIncome).ThenByDescending(v => v.ConfirmedBookings).ThenBy(v => v.VehicleId).Take(5).ToList(),
            Vehicles = new PagedResult<OwnerVehicleAnalytics> { Items = ordered.Skip((request.Page - 1) * request.PageSize).Take(request.PageSize).ToList(), TotalCount = rows.Count, Page = request.Page, PageSize = request.PageSize },
            AllVehicles = ordered.ToList()
        };
        return result;
    }

    private static bool In(DateTime value, ReportPeriod p) => value >= p.StartUtc && value < p.EndUtc;
    private static DateOnly Local(DateTime value) => DateOnly.FromDateTime(value.AddHours(7));

    private static (int Booked, int Fleet) Days(AnalyticsFleet vehicle, ReportPeriod p, IEnumerable<AnalyticsTrip> trips)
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

    private static OwnerAnalyticsMetrics Metrics(ReportPeriod p, List<AnalyticsFleet> fleet, List<AnalyticsTrip> trips, List<AnalyticsPosting> postings, List<AnalyticsRating> ratings, List<AnalyticsDispute> disputes)
    {
        var created = trips.Where(b => In(b.CreatedAt, p)).ToList();
        var completed = trips.Where(b => b.Status == "Completed" && b.CompletedAt.HasValue && In(b.CompletedAt.Value, p)).ToList();
        var money = postings.Where(x => In(x.CreatedAt, p)).ToList();
        var cases = disputes.Where(x => In(x.CreatedAt, p)).ToList();
        var reviews = ratings.Where(x => In(x.CreatedAt, p)).ToList();
        var days = fleet.Select(v => Days(v, p, trips)).ToList();
        var existing = fleet.Where(v => v.CreatedAt < p.EndUtc).ToList();
        var bookedIds = created.Where(b => ConfirmedStatuses.Contains(b.Status)).Select(b => b.VehicleId).ToHashSet();
        return new()
        {
            Vehicles = existing.Count, BookingsCreated = created.Count, ConfirmedBookings = created.Count(b => ConfirmedStatuses.Contains(b.Status)),
            CancelledBookings = created.Count(b => b.Status == "Cancelled"), RejectedBookings = created.Count(b => b.Status == "Rejected"),
            CompletedTrips = completed.Count, CompletedTripValue = completed.Sum(b => b.Value),
            WalletIncome = money.Where(x => x.Type != WalletTransactionType.PlatformFeeRevenue).Sum(x => x.Amount),
            PlatformRevenue = money.Where(x => x.Type == WalletTransactionType.PlatformFeeRevenue).Sum(x => x.Amount),
            DisputesCreated = cases.Count, OpenDisputes = cases.Count(x => x.Status != "Resolved"),
            ResolvedDisputes = cases.Count(x => x.Status == "Resolved"),
            LifetimeDisputes = disputes.Count(x => x.CreatedAt < p.EndUtc),
            DisputedBookings = cases.Select(x => x.BookingId).Distinct().Count(),
            BookingEarnings = money.Where(x => x.Type == WalletTransactionType.BookingEarning).Sum(x => x.Amount),
            SponsorIncome = money.Where(x => x.Type == WalletTransactionType.SponsorSubsidy).Sum(x => x.Amount),
            IncomeReversals = money.Where(x => x.Type == WalletTransactionType.BookingEarningReversal).Sum(x => x.Amount),
            BookedDays = days.Sum(x => x.Booked), FleetDays = days.Sum(x => x.Fleet), VehiclesWithoutBookings = existing.Count(v => !bookedIds.Contains(v.Id)),
            ReviewCount = reviews.Count, AverageRating = reviews.Count == 0 ? null : Math.Round(reviews.Average(r => (decimal)r.Value), 2)
        };
    }

    private static OwnerVehicleAnalytics VehicleRow(AnalyticsFleet v, ReportPeriod p, List<AnalyticsTrip> trips, List<AnalyticsPosting> postings, List<AnalyticsRating> ratings, List<AnalyticsDispute> disputes)
    {
        var m = Metrics(p, [v], trips.Where(t => t.VehicleId == v.Id).ToList(), postings.Where(t => t.VehicleId == v.Id).ToList(), ratings.Where(t => t.VehicleId == v.Id).ToList(), disputes.Where(t => t.VehicleId == v.Id).ToList());
        return new()
        {
            VehicleId = v.Id, Name = string.IsNullOrWhiteSpace(v.Name) ? $"Xe #{v.Id}" : v.Name.Trim(), LicensePlate = v.Plate, VehicleType = v.Type, Status = v.Status, ImageUrl = v.Image,
            Vehicles = 1, BookingsCreated = m.BookingsCreated, ConfirmedBookings = m.ConfirmedBookings, CancelledBookings = m.CancelledBookings, RejectedBookings = m.RejectedBookings,
            CompletedTrips = m.CompletedTrips, CompletedTripValue = m.CompletedTripValue, WalletIncome = m.WalletIncome,
            PlatformRevenue = m.PlatformRevenue, DisputesCreated = m.DisputesCreated, OpenDisputes = m.OpenDisputes,
            ResolvedDisputes = m.ResolvedDisputes, LifetimeDisputes = m.LifetimeDisputes, DisputedBookings = m.DisputedBookings,
            BookingEarnings = m.BookingEarnings, SponsorIncome = m.SponsorIncome, IncomeReversals = m.IncomeReversals,
            BookedDays = m.BookedDays, FleetDays = m.FleetDays, VehiclesWithoutBookings = m.VehiclesWithoutBookings, ReviewCount = m.ReviewCount, AverageRating = m.AverageRating
        };
    }

    private static List<OwnerTrendPoint> Trend(ReportPeriod p, List<AnalyticsTrip> trips, List<AnalyticsPosting> postings)
    {
        return Enumerable.Range(0, p.Days).Select(i => p.Bucket(p.FromDate.AddDays(i))).Distinct().Select(bucket =>
        {
            var created = trips.Where(b => In(b.CreatedAt, p) && p.Bucket(Local(b.CreatedAt)) == bucket).ToList();
            var completed = trips.Where(b => b.Status == "Completed" && b.CompletedAt.HasValue && In(b.CompletedAt.Value, p) && p.Bucket(Local(b.CompletedAt.Value)) == bucket).ToList();
            var label = p.Granularity == "month" ? bucket.ToString("MM/yyyy") : p.Granularity == "week" ? "Tuần " + bucket.ToString("dd/MM") : bucket.ToString("dd/MM");
            return new OwnerTrendPoint(bucket.ToString("yyyy-MM-dd"), label, created.Count, created.Count(b => ConfirmedStatuses.Contains(b.Status)),
                completed.Count, completed.Sum(b => b.Value), postings.Where(x => x.Type != WalletTransactionType.PlatformFeeRevenue && In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount));
        }).ToList();
    }

    public Task<OwnerAnalyticsResponse> GetAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default) => ReadAsync(ownerId, request, ct);
    public Task<OwnerAnalyticsResponse> GetAsync(OwnerAnalyticsRequest request, CancellationToken ct = default) => ReadAsync(null, request, ct);
    public async Task<byte[]> ExportAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default) =>
        workbook.Write(await GetAsync(ownerId, request, ct), request.VehicleId);
    public async Task<byte[]> ExportAsync(OwnerAnalyticsRequest request, CancellationToken ct = default) =>
        workbook.Write(await GetAsync(request, ct), request.VehicleId);
}
