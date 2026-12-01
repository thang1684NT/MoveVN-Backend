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
        new("walletIncome", "Thu nhập chủ xe ghi nhận qua ví", "Tổng BookingEarning, phụ thu Penalty, tài trợ voucher SponsorSubsidy và điều chỉnh BookingEarningReversal đã Completed trong ví chủ xe, theo ngày giao dịch. Có thể gồm bồi hoàn hủy đơn. Không gồm nạp/rút ví, tiền cọc đang giữ hay tiền nhận trực tiếp."),
        new("directRentalIncome", "Tiền thuê trực tiếp đã xác nhận", "Tổng khoản chủ xe xác nhận nhận trực tiếp và điều chỉnh theo ngày ghi nhận. Booking cũ chưa xác nhận không được tính là đã thu. Không cộng vào số dư ví."),
        new("externalSurchargeIncome", "Phụ thu trực tiếp đã nhận", "Lịch sử xác nhận phụ thu trực tiếp và khoản hoàn giảm theo ngày ghi nhận. Khoản cũ chưa có lịch sử riêng dùng ngày cập nhật của khoản đã xác nhận; không suy đoán ngày nhận tiền. Phụ thu qua ví nằm trong thu nhập ví; khoản chờ xác nhận hoặc chưa thu không phải thực nhận."),
        new("totalReceived", "Tổng thực nhận đã ghi nhận", "Thu nhập qua ví đã gồm phụ thu qua ví, cộng tiền thuê đã xác nhận thu trực tiếp và phụ thu đã thu trực tiếp theo ngày ghi nhận."),
        new("revenue", "Doanh thu chủ xe sau phí", "Tính cho các chuyến hoàn tất trong kỳ, theo ngày hoàn tất. Tiền thuê nhận trực tiếp = giá trị đơn sau giảm trừ cọc đặt xe, không cần xác nhận thu riêng. Phần qua ví = cọc đặt xe trừ phí hệ thống cộng phụ thu qua ví. Nhận trực tiếp = tiền thuê trực tiếp cộng phụ thu trực tiếp đã ghi nhận. Tổng doanh thu = phần qua ví cộng nhận trực tiếp; phí chỉ trừ một lần. Đây là phân bổ theo đơn, không phải số dư ví hay xác nhận đã giải ngân."),
        new("cancellationIncome", "Thu từ đơn hủy", "Thu nhập booking, phụ thu qua ví và phụ thu trực tiếp đã ghi nhận của đơn hiện ở trạng thái Cancelled, theo ngày giao dịch. Chỉ lấy giao dịch đã hoàn tất trong ví chủ xe và phụ thu trực tiếp đã xác nhận, có tính các điều chỉnh giảm. Không lấy toàn bộ giá trị đơn, tiền cọc, khoản chưa thu, tài trợ voucher hay phí của nền tảng; không trừ phí hệ thống thêm lần nữa."),
        new("totalOwnerIncome", "Tổng thu nhập chủ xe", "Doanh thu sau phí của chuyến hoàn tất trong kỳ cộng thu từ đơn hủy theo ngày giao dịch trong kỳ. Hai nhóm đơn tách biệt; không cộng lại thu nhập giao dịch ví. Đây là chỉ số tổng hợp, không phải số dư ví hoặc lợi nhuận sau mọi chi phí."),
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
        var rows = fleet.Select(v => VehicleRow(v, period, trips, postings, ratings, disputes, ownerId.HasValue)).ToList();
        decimal Income(OwnerVehicleAnalytics vehicle) => ownerId.HasValue ? vehicle.Revenue?.AfterFee ?? 0m : vehicle.TotalReceived;
        var ordered = request.Sort switch
        {
            "disputes" => rows.OrderByDescending(v => v.DisputesCreated).ThenByDescending(v => v.OpenDisputes).ThenBy(v => v.VehicleId),
            "platformRevenue" => rows.OrderByDescending(v => v.PlatformRevenue).ThenBy(v => v.VehicleId),
            "bookings" => rows.OrderByDescending(v => v.ConfirmedBookings).ThenByDescending(Income).ThenBy(v => v.VehicleId),
            "utilization" => rows.OrderByDescending(v => v.UtilizationRate).ThenByDescending(v => v.BookedDays).ThenBy(v => v.VehicleId),
            _ => rows.OrderByDescending(Income).ThenByDescending(v => v.ConfirmedBookings).ThenBy(v => v.VehicleId)
        };
        var result = new OwnerAnalyticsResponse
        {
            Period = period, ComparisonPeriod = previous, GeneratedAt = now, CompletedWithoutDateCount = data.MissingCompletionDates,
            Summary = Metrics(period, fleet, trips, postings, ratings, disputes, ownerId.HasValue),
            PreviousSummary = Metrics(previous, fleet, trips, postings, ratings, disputes, ownerId.HasValue),
            IsSystemScope = ownerId is null, BookingHistory = data.BookingHistory, Disputes = data.DisputeHistory,
            RecentBookings = ownerId is null ? [] : trips.Where(b => In(b.CreatedAt, period))
                .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.Id).Take(3)
                .Select(b => new OwnerRecentBooking(b.Id, b.VehicleId, b.BookingCode, b.CreatedAt, b.Status,
                    b.Value, b.DepositRequired, b.DirectPlanned)).ToList(),
            VehicleOptions = data.Options, Trend = Trend(period, trips, postings, ownerId.HasValue),
            Definitions = ownerId.HasValue ? Definitions.Where(d => d.Key is not ("walletIncome" or "directRentalIncome" or "externalSurchargeIncome" or "totalReceived" or "platformRevenue")).ToList() : Definitions,
            TopBookedVehicles = rows.Where(v => v.ConfirmedBookings > 0).OrderByDescending(v => v.ConfirmedBookings).ThenByDescending(Income).ThenBy(v => v.VehicleId).Take(5).ToList(),
            TopIncomeVehicles = rows.Where(v => Income(v) > 0).OrderByDescending(Income).ThenByDescending(v => v.ConfirmedBookings).ThenBy(v => v.VehicleId).Take(5).ToList(),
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

    private static OwnerTripRevenue SumRevenue(List<AnalyticsTrip> completed) => new(
        completed.Sum(b => b.Value), completed.Sum(b => b.PlatformFee), completed.Sum(b => b.DirectPlanned),
        completed.Sum(b => b.WalletSurcharge), completed.Sum(b => b.ExternalSurcharge));

    private static OwnerAnalyticsMetrics Metrics(ReportPeriod p, List<AnalyticsFleet> fleet, List<AnalyticsTrip> trips,
        List<AnalyticsPosting> postings, List<AnalyticsRating> ratings, List<AnalyticsDispute> disputes, bool includeRevenue)
    {
        var created = trips.Where(b => In(b.CreatedAt, p)).ToList();
        var completed = trips.Where(b => b.Status == "Completed" && b.CompletedAt.HasValue && In(b.CompletedAt.Value, p)).ToList();
        var money = postings.Where(x => In(x.CreatedAt, p)).ToList();
        var cases = disputes.Where(x => In(x.CreatedAt, p)).ToList();
        var reviews = ratings.Where(x => In(x.CreatedAt, p)).ToList();
        var days = fleet.Select(v => Days(v, p, trips)).ToList();
        var existing = fleet.Where(v => v.CreatedAt < p.EndUtc).ToList();
        var confirmed = created.Where(b => ConfirmedStatuses.Contains(b.Status)).ToList();
        var bookedIds = confirmed.Select(b => b.VehicleId).ToHashSet();
        return new()
        {
            Vehicles = existing.Count, BookingsCreated = created.Count, ConfirmedBookings = confirmed.Count,
            CancelledBookings = created.Count(b => b.Status == "Cancelled"), RejectedBookings = created.Count(b => b.Status == "Rejected"),
            CompletedTrips = completed.Count, CompletedTripValue = completed.Sum(b => b.Value),
            Revenue = includeRevenue ? SumRevenue(completed) : null,
            CancellationIncome = money.Where(x => x.IsCancellationIncome).Sum(x => x.Amount),
            WalletIncome = money.Where(IsWalletIncome).Sum(x => x.Amount),
            WalletSurchargeIncome = money.Where(x => x.Type is WalletTransactionType.Penalty or "WalletSurchargeAdjustment").Sum(x => x.Amount),
            DirectRentalIncome = money.Where(x => x.Type == "DirectRental").Sum(x => x.Amount),
            DirectRentalPlanned = confirmed.Sum(b => b.DirectPlanned),
            ExternalSurchargeIncome = money.Where(x => x.Type == "ExternalSurcharge").Sum(x => x.Amount),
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

    private static OwnerVehicleAnalytics VehicleRow(AnalyticsFleet v, ReportPeriod p, List<AnalyticsTrip> trips,
        List<AnalyticsPosting> postings, List<AnalyticsRating> ratings, List<AnalyticsDispute> disputes, bool includeRevenue)
    {
        var m = Metrics(p, [v], trips.Where(t => t.VehicleId == v.Id).ToList(), postings.Where(t => t.VehicleId == v.Id).ToList(), ratings.Where(t => t.VehicleId == v.Id).ToList(), disputes.Where(t => t.VehicleId == v.Id).ToList(), includeRevenue);
        return new()
        {
            VehicleId = v.Id, Name = string.IsNullOrWhiteSpace(v.Name) ? $"Xe #{v.Id}" : v.Name.Trim(), LicensePlate = v.Plate, VehicleType = v.Type, Status = v.Status, ImageUrl = v.Image,
            Vehicles = 1, BookingsCreated = m.BookingsCreated, ConfirmedBookings = m.ConfirmedBookings, CancelledBookings = m.CancelledBookings, RejectedBookings = m.RejectedBookings,
            CompletedTrips = m.CompletedTrips, CompletedTripValue = m.CompletedTripValue, WalletIncome = m.WalletIncome,
            Revenue = m.Revenue,
            CancellationIncome = m.CancellationIncome,
            WalletSurchargeIncome = m.WalletSurchargeIncome, DirectRentalIncome = m.DirectRentalIncome, ExternalSurchargeIncome = m.ExternalSurchargeIncome,
            DirectRentalPlanned = m.DirectRentalPlanned,
            PlatformRevenue = m.PlatformRevenue, DisputesCreated = m.DisputesCreated, OpenDisputes = m.OpenDisputes,
            ResolvedDisputes = m.ResolvedDisputes, LifetimeDisputes = m.LifetimeDisputes, DisputedBookings = m.DisputedBookings,
            BookingEarnings = m.BookingEarnings, SponsorIncome = m.SponsorIncome, IncomeReversals = m.IncomeReversals,
            BookedDays = m.BookedDays, FleetDays = m.FleetDays, VehiclesWithoutBookings = m.VehiclesWithoutBookings, ReviewCount = m.ReviewCount, AverageRating = m.AverageRating
        };
    }

    private static List<OwnerTrendPoint> Trend(ReportPeriod p, List<AnalyticsTrip> trips, List<AnalyticsPosting> postings, bool includeRevenue)
    {
        return Enumerable.Range(0, p.Days).Select(i => p.Bucket(p.FromDate.AddDays(i))).Distinct().Select(bucket =>
        {
            var created = trips.Where(b => In(b.CreatedAt, p) && p.Bucket(Local(b.CreatedAt)) == bucket).ToList();
            var confirmed = created.Where(b => ConfirmedStatuses.Contains(b.Status)).ToList();
            var completed = trips.Where(b => b.Status == "Completed" && b.CompletedAt.HasValue && In(b.CompletedAt.Value, p) && p.Bucket(Local(b.CompletedAt.Value)) == bucket).ToList();
            var label = p.Granularity == "month" ? bucket.ToString("MM/yyyy") : p.Granularity == "week" ? "Tuần " + bucket.ToString("dd/MM") : bucket.ToString("dd/MM");
            return new OwnerTrendPoint(bucket.ToString("yyyy-MM-dd"), label, created.Count, confirmed.Count,
                completed.Count, completed.Sum(b => b.Value), postings.Where(x => IsWalletIncome(x) && In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount))
            {
                Revenue = includeRevenue ? SumRevenue(completed) : null,
                CancellationIncome = postings.Where(x => x.IsCancellationIncome && In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount),
                WalletSurchargeIncome = postings.Where(x => (x.Type == WalletTransactionType.Penalty || x.Type == "WalletSurchargeAdjustment") && In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount),
                DirectRentalIncome = postings.Where(x => x.Type == "DirectRental" && In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount),
                DirectRentalPlanned = confirmed.Sum(b => b.DirectPlanned),
                ExternalSurchargeIncome = postings.Where(x => x.Type == "ExternalSurcharge" && In(x.CreatedAt, p) && p.Bucket(Local(x.CreatedAt)) == bucket).Sum(x => x.Amount)
            };
        }).ToList();
    }

    public Task<OwnerAnalyticsResponse> GetAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default) => ReadAsync(ownerId, request, ct);
    public Task<OwnerAnalyticsBreakdown> GetBreakdownAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default)
    {
        if (ownerId <= 0 || request.Section is not ("cash" or "bookings" or "promotions" or "cancellations")
            || request.BookingKeyword?.Length > 100 || request.BookingStatus?.Length > 32 || request.PromotionId is <= 0)
            throw new ArgumentException("Bộ lọc đối soát không hợp lệ.");
        return repository.ReadBreakdownAsync(ownerId, request, request.Validate(clock.GetUtcNow().UtcDateTime), ct);
    }
    private static bool IsWalletIncome(AnalyticsPosting p) => p.Type is WalletTransactionType.BookingEarning
        or WalletTransactionType.BookingEarningReversal or WalletTransactionType.SponsorSubsidy or WalletTransactionType.Penalty or "WalletSurchargeAdjustment";
    public Task<OwnerAnalyticsResponse> GetAsync(OwnerAnalyticsRequest request, CancellationToken ct = default) => ReadAsync(null, request, ct);
    public async Task<byte[]> ExportAsync(long ownerId, OwnerAnalyticsRequest request, CancellationToken ct = default) =>
        workbook.Write(await GetAsync(ownerId, request, ct), request.VehicleId);
    public async Task<byte[]> ExportAsync(OwnerAnalyticsRequest request, CancellationToken ct = default) =>
        workbook.Write(await GetAsync(request, ct), request.VehicleId);
}
