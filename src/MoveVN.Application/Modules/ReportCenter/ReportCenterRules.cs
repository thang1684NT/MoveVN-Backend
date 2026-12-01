using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.ReportCenter;

public static class ReportCenterRules
{
    public const int MaxRows = 20000;
    public const int RetentionDays = 14;
    public const int MaxFileBytes = 10 * 1024 * 1024;
    public static readonly string[] JobStatuses = ["Pending", "Processing", "Completed", "Failed", "Cancelled"];
    public static readonly List<ReportKind> Kinds =
    [
        new("overview", "Tổng quan kinh doanh", []),
        new("bookings", "Booking", [new("bookingCode", "Mã booking"), new("vehicleName", "Xe"), new("customerName", "Khách thuê"),
            new("ownerName", "Chủ xe"), new("status", "Trạng thái"), new("createdAt", "Ngày tạo"), new("startDate", "Nhận xe"),
            new("endDate", "Trả xe"), new("totalAmount", "Giá trị booking (VND)"),
            new("depositRequired", "Cọc đặt xe yêu cầu (VND)"), new("directPaymentPlanned", "Trả trực tiếp dự kiến (VND)"),
            new("securityDeposit", "Cọc tài sản theo đơn (VND)"), new("platformFeePlanned", "Phí nền tảng theo đơn (VND)"),
            new("deliveryFee", "Phí giao xe trong giá trị đơn (VND)"), new("promotionDiscount", "Ưu đãi đã trừ (VND)"),
            new("onlineCollected", "Tiền thuê đã thu online (VND)"), new("onlineRefunded", "Đã hoàn online (VND)"),
            new("onlineNet", "Online sau hoàn (VND)"), new("escrowHeld", "Cọc đang giữ (VND)"),
            new("platformFeeRecorded", "Phí nền tảng đã ghi nhận (VND)"), new("ownerWalletNet", "Tiền thuê ghi có ví chủ xe (VND)"),
            new("sponsorSubsidy", "Tài trợ voucher chủ xe (VND)"), new("surcharges", "Tổng phụ thu theo dõi (VND)"),
            new("surchargesPaid", "Phụ thu đã trả (VND)"), new("surchargesOutstanding", "Phụ thu chưa xác nhận trả (VND)")]),
        new("vehicles", "Xe & khai thác", [new("vehicleId", "ID xe"), new("vehicleName", "Xe"), new("licensePlate", "Biển số"),
            new("vehicleType", "Loại xe"), new("status", "Trạng thái"), new("bookings", "Số booking"), new("bookedDays", "Ngày có booking")]),
        new("users", "Người dùng", [new("userId", "ID người dùng"), new("fullName", "Họ tên"), new("status", "Trạng thái"),
            new("createdAt", "Ngày tạo"), new("roles", "Vai trò")]),
        new("operations", "Hỗ trợ & vận hành", [])
    ];

    public static string ValidateName(string? value)
    {
        var name = value?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 100)
            throw new ReportCenterException(400, "Tên báo cáo phải có từ 1 đến 100 ký tự.");
        return name;
    }

    public static ReportPeriod Validate(ReportDefinition definition, DateTime now, bool scheduled = false)
    {
        if (definition is null || !Kinds.Any(k => k.Id == definition.Kind))
            throw new ReportCenterException(400, "Loại báo cáo không hợp lệ.");
        if (scheduled && definition.RangeMode == "custom")
            throw new ReportCenterException(400, "Lịch tự động cần mẫu có kỳ tương đối, ví dụ tuần trước hoặc tháng trước.");
        if (definition.Keyword?.Length > 100)
            throw new ReportCenterException(400, "Từ khóa tối đa 100 ký tự.");
        if (definition.Granularity is not ("day" or "week" or "month"))
            throw new ReportCenterException(400, "Cách nhóm dữ liệu phải là day, week hoặc month.");
        if (!string.IsNullOrEmpty(definition.Status) && (definition.Kind != "bookings" || !BookingReportSummary.Statuses.Contains(definition.Status)))
            throw new ReportCenterException(400, "Trạng thái chỉ áp dụng cho báo cáo booking và phải hợp lệ.");
        if (definition.OnlyWithoutBookings && definition.Kind != "vehicles")
            throw new ReportCenterException(400, "Lọc xe chưa có booking chỉ áp dụng cho báo cáo xe.");
        if (definition.Kind != "vehicles" && (!string.IsNullOrEmpty(definition.VehicleType)
            || definition.BrandId.HasValue || definition.ModelId.HasValue || !string.IsNullOrWhiteSpace(definition.City)))
            throw new ReportCenterException(400, "Bộ lọc loại, hãng, dòng xe và thành phố chỉ áp dụng cho báo cáo xe.");
        try { new ReportExplorerRequest { VehicleType = definition.VehicleType, BrandId = definition.BrandId,
            ModelId = definition.ModelId, City = definition.City }.ValidateVehicleFilters(); }
        catch (ArgumentException ex) { throw new ReportCenterException(400, ex.Message); }
        if (!string.IsNullOrWhiteSpace(definition.Keyword) && definition.Kind is not ("bookings" or "vehicles" or "users"))
            throw new ReportCenterException(400, "Loại báo cáo này không hỗ trợ lọc từ khóa.");
        var columns = Kinds.Single(k => k.Id == definition.Kind).Columns.Select(c => c.Id).ToHashSet();
        if (definition.Columns is null || definition.Columns.Count > columns.Count || definition.Columns.Distinct().Count() != definition.Columns.Count
            || definition.Columns.Any(c => !columns.Contains(c)))
            throw new ReportCenterException(400, "Danh sách cột xuất không hợp lệ.");
        return ResolvePeriod(definition, now);
    }

    public static ReportPeriod ResolvePeriod(ReportDefinition definition, DateTime now)
    {
        var today = DateOnly.FromDateTime(now.AddHours(7));
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var (from, to) = definition.RangeMode switch
        {
            "custom" when definition.FromDate.HasValue && definition.ToDate.HasValue => (definition.FromDate.Value, definition.ToDate.Value),
            "last7days" => (today.AddDays(-6), today),
            "last30days" => (today.AddDays(-29), today),
            "previousWeek" => (weekStart.AddDays(-7), weekStart.AddDays(-1)),
            "previousMonth" => (monthStart.AddMonths(-1), monthStart.AddDays(-1)),
            _ => throw new ReportCenterException(400, "Kỳ báo cáo không hợp lệ hoặc thiếu ngày bắt đầu/kết thúc.")
        };
        try { return ReportPeriod.Create(new() { FromDate = from, ToDate = to, Granularity = definition.Granularity }, now); }
        catch (ArgumentException ex) { throw new ReportCenterException(400, ex.Message); }
    }

    public static DateTime NextRun(string frequency, int day, int hour, DateTime afterUtc)
    {
        if (hour is < 0 or > 23 || frequency is not ("weekly" or "monthly")
            || frequency == "weekly" && day is < 1 or > 7 || frequency == "monthly" && day is < 1 or > 28)
            throw new ReportCenterException(400, "Lịch không hợp lệ: giờ 0–23, thứ 1–7 (thứ Hai–Chủ nhật), ngày tháng 1–28.");
        var local = afterUtc.AddHours(7);
        var candidate = local.Date.AddHours(hour);
        if (frequency == "weekly")
        {
            var currentDay = ((int)local.DayOfWeek + 6) % 7 + 1;
            candidate = candidate.AddDays((day - currentDay + 7) % 7);
            if (candidate <= local) candidate = candidate.AddDays(7);
        }
        else
        {
            candidate = new DateTime(local.Year, local.Month, day, hour, 0, 0, DateTimeKind.Utc);
            if (candidate <= local) candidate = candidate.AddMonths(1);
        }
        return DateTime.SpecifyKind(candidate.AddHours(-7), DateTimeKind.Utc);
    }
}
