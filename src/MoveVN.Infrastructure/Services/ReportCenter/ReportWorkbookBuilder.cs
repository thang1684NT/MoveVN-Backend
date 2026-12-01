using System.Globalization;
using ClosedXML.Excel;
using MoveVN.Application.Modules.ReportCenter;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Application.Modules.Reporting.Services;

namespace MoveVN.Infrastructure.Services.ReportCenter;

public sealed class ReportWorkbookBuilder(IReportExplorerService explorer, IStatisticalReportService statistics) : IReportWorkbookBuilder
{
    public async Task<ReportFile> BuildAsync(ReportDefinition definition, ReportPeriod period, string name, DateTime generatedAt, CancellationToken ct)
    {
        using var book = new XLWorkbook();
        book.Properties.Title = name;
        book.Properties.Author = "MoveVN";
        List<object?[]> info =
        [
            ["Tên báo cáo", name], ["Loại", ReportCenterRules.Kinds.Single(k => k.Id == definition.Kind).Label],
            ["Từ ngày", period.FromDate.ToString("dd/MM/yyyy")], ["Đến ngày", period.ToDate.ToString("dd/MM/yyyy")],
            ["Tạo lúc (giờ Việt Nam)", Local(generatedAt)], ["Múi giờ", "Asia/Ho_Chi_Minh (UTC+7)"],
            ["Nhóm dữ liệu", period.Granularity == "month" ? "Theo tháng" : period.Granularity == "week" ? "Theo tuần" : "Theo ngày"],
            ["Từ khóa", definition.Keyword ?? ""], ["Trạng thái booking", definition.Status ?? "Tất cả"],
            ["Chỉ xe chưa có booking", definition.OnlyWithoutBookings ? "Có" : "Không"],
            ["Phạm vi", definition.Kind == "vehicles" ? "Xe tồn tại trước cuối kỳ; khai thác theo ngày thuê giao với kỳ."
                : definition.Kind == "users" ? "Tài khoản được tạo trong kỳ; hoạt động tài khoản là số liệu toàn nền tảng."
                : definition.Kind == "bookings" ? "Booking được tạo trong kỳ; trạng thái tại thời điểm tạo file."
                : "Doanh thu theo giao dịch đã ghi nhận; số liệu hiện trạng tại thời điểm tạo file."],
            ["Lưu ý", "Dữ liệu được đọc khi xử lý báo cáo. Những thay đổi sau đó không làm thay đổi file đã lưu."]
        ];
        if (definition.Kind == "vehicles") info.AddRange([
            ["Loại xe", definition.VehicleType == "Car" ? "Ô tô" : definition.VehicleType == "Motorbike" ? "Xe máy" : "Tất cả"],
            ["Mã hãng xe", definition.BrandId?.ToString() ?? "Tất cả"], ["Mã dòng xe", definition.ModelId?.ToString() ?? "Tất cả"],
            ["Tỉnh / Thành phố", definition.City ?? "Tất cả"]
        ]);
        AddSheet(book, "Thông tin", ["Thông tin", "Giá trị"], info);
        // This is an internal bounded read, not a public pagination request: one consistent query retrieves all matching rows.
        var query = new ReportExplorerRequest { FromDate = period.FromDate, ToDate = period.ToDate, Granularity = period.Granularity,
            Keyword = definition.Keyword, Status = definition.Status, OnlyWithoutBookings = definition.OnlyWithoutBookings,
            VehicleType = definition.VehicleType, BrandId = definition.BrandId, ModelId = definition.ModelId, City = definition.City,
            Page = 1, PageSize = ReportCenterRules.MaxRows + 1 };
        int rowCount;
        switch (definition.Kind)
        {
            case "bookings":
            {
                var data = await explorer.BookingsAsync(period, query, ct);
                CheckCount(data.History.TotalCount);
                rowCount = data.History.Items.Count;
                AddSelected(book, "Booking", definition, data.History.Items.Select(x => new Dictionary<string, object?>
                {
                    ["bookingCode"] = x.BookingCode, ["vehicleName"] = x.VehicleName, ["customerName"] = x.CustomerName,
                    ["ownerName"] = x.OwnerName, ["status"] = Label(x.Status), ["createdAt"] = Local(x.CreatedAt),
                    ["startDate"] = Local(x.StartDate), ["endDate"] = Local(x.EndDate), ["totalAmount"] = x.TotalAmount,
                    ["depositRequired"] = x.Financials.DepositRequired, ["directPaymentPlanned"] = x.Financials.DirectPaymentPlanned,
                    ["securityDeposit"] = x.Financials.SecurityDeposit, ["platformFeePlanned"] = x.Financials.PlatformFeePlanned,
                    ["deliveryFee"] = x.Financials.DeliveryFee, ["promotionDiscount"] = x.Financials.PromotionDiscount,
                    ["onlineCollected"] = x.Financials.OnlineCollected, ["onlineRefunded"] = x.Financials.OnlineRefunded,
                    ["onlineNet"] = x.Financials.OnlineNet, ["escrowHeld"] = x.Financials.EscrowHeld,
                    ["platformFeeRecorded"] = x.Financials.PlatformFeeRecorded, ["ownerWalletNet"] = x.Financials.OwnerWalletNet,
                    ["sponsorSubsidy"] = x.Financials.SponsorSubsidy, ["surcharges"] = x.Financials.Surcharges,
                    ["surchargesPaid"] = x.Financials.SurchargesPaid, ["surchargesOutstanding"] = x.Financials.SurchargesOutstanding
                }));
                AddSheet(book, "Tổng hợp", ["Chỉ số theo bộ lọc", "Giá trị"], [
                    ["Số booking", rowCount], ["Giá trị booking (VND)", data.History.Items.Sum(x => x.TotalAmount)]
                ]);
                AddSheet(book, "Trạng thái", ["Trạng thái hiện tại", "Số booking theo bộ lọc"],
                    data.History.Items.GroupBy(x => x.Status).OrderBy(x => x.Key).Select(g => new object?[] { Label(g.Key), g.Count() }));
                AddFinancials(book, data.Financials);
                break;
            }
            case "vehicles":
            {
                var data = await explorer.VehiclesAsync(period, query, ct);
                CheckCount(data.Vehicles.TotalCount);
                rowCount = data.Vehicles.Items.Count;
                AddSelected(book, "Xe và khai thác", definition, data.Vehicles.Items.Select(x => new Dictionary<string, object?>
                {
                    ["vehicleId"] = Id(x.VehicleId), ["vehicleName"] = x.VehicleName, ["licensePlate"] = x.LicensePlate,
                    ["vehicleType"] = x.VehicleType == "Car" ? "Ô tô" : x.VehicleType == "Motorbike" ? "Xe máy" : x.VehicleType,
                    ["status"] = Label(x.Status), ["bookings"] = x.Bookings, ["bookedDays"] = x.BookedDays
                }));
                AddSheet(book, "Tổng hợp", ["Chỉ số theo bộ lọc", "Giá trị"], [
                    ["Số xe", rowCount], ["Xe có booking", data.Vehicles.Items.Count(x => x.Bookings > 0)],
                    ["Xe chưa có booking", data.Vehicles.Items.Count(x => x.Bookings == 0)]
                ]);
                break;
            }
            case "users":
            {
                var data = await explorer.UsersAsync(period, query, ct);
                CheckCount(data.Accounts.TotalCount);
                rowCount = data.Accounts.Items.Count;
                AddSelected(book, "Tài khoản mới", definition, data.Accounts.Items.Select(x => new Dictionary<string, object?>
                {
                    ["userId"] = Id(x.UserId), ["fullName"] = x.FullName, ["status"] = Label(x.Status),
                    ["createdAt"] = Local(x.CreatedAt), ["roles"] = string.Join(", ", x.Roles)
                }));
                AddSheet(book, "Tổng hợp", ["Chỉ số", "Giá trị"], [
                    ["Tài khoản mới theo bộ lọc", rowCount], ["Nhật ký hoạt động toàn nền tảng", data.Activity.TotalEvents],
                    ["Người dùng có nhật ký hoạt động", data.Activity.ActiveUsers], ["Nguồn hoạt động", data.Activity.Available ? "Có dữ liệu" : "Không khả dụng; ô trống không phải 0"]
                ]);
                AddSheet(book, "Nhật ký toàn nền tảng", ["Sự kiện", "Số lượt đã ghi nhật ký"],
                    data.Activity.EventTypes.Select(x => new object?[] { Label(x.Event), x.Count }));
                break;
            }
            default:
            {
                var data = await statistics.GetAsync(period, ct);
                var s = data.Summary;
                AddFinancials(book, data.BookingFinancials);
                AddSheet(book, "Tổng hợp", ["Chỉ số", "Giá trị"], [
                    ["Booking tạo trong kỳ", s.BookingsCreated], ["Booking hiện hoàn tất", s.CompletedBookings],
                    ["Booking hiện hủy", s.CancelledBookings], ["Booking hiện từ chối", s.RejectedBookings],
                    ["Giá trị booking tạo trong kỳ (VND)", s.BookingValue], ["Doanh thu đã ghi nhận (VND)", s.RecordedRevenue],
                    ["Giao dịch doanh thu", s.RevenueTransactions], ["Hoàn tất lần đầu trong kỳ", s.CompletionEvents],
                    ["Tài khoản mới", s.NewUsers], ["Xe đăng mới", s.NewVehicles], ["Ticket tạo mới", s.TicketsCreated],
                    ["Ticket xử lý trong kỳ", s.TicketsResolved], ["Thời gian xử lý trung bình (giờ)", s.AverageResolutionHours],
                    ["Tranh chấp tạo mới", s.DisputesCreated], ["Tranh chấp xử lý trong kỳ", s.DisputesResolved],
                    ["Tỷ lệ hoàn tất (%)", s.CompletionRate], ["Tỷ lệ hủy (%)", s.CancellationRate]
                ]);
                AddSheet(book, "Theo kỳ", ["Kỳ", "Booking mới", "Hoàn tất lần đầu", "Doanh thu (VND)", "Tài khoản mới", "Xe mới", "Ticket mới"],
                    data.Trend.Select(x => new object?[] { x.Label, x.BookingsCreated, x.CompletionEvents, x.RecordedRevenue, x.NewUsers, x.NewVehicles, x.TicketsCreated }));
                if (definition.Kind == "operations")
                {
                    CheckCount(data.StaffPerformance.Count);
                    rowCount = data.StaffPerformance.Count;
                    AddSheet(book, "Nhân viên hỗ trợ", ["ID nhân viên", "Họ tên", "Ticket mới được phân công", "Ticket còn mở", "Xử lý trong kỳ", "Thời gian TB (giờ)"],
                        data.StaffPerformance.Select(x => new object?[] { Id(x.StaffId), x.StaffName, x.AssignedTickets, x.OpenTickets, x.ResolvedInPeriod, x.AverageResolutionHours }));
                    AddBreakdown(book, "Trạng thái ticket", data.TicketStatuses);
                    AddBreakdown(book, "Loại ticket", data.TicketCategories);
                    AddBreakdown(book, "Ưu tiên ticket", data.TicketPriorities);
                    AddBreakdown(book, "Trạng thái tranh chấp", data.DisputeStatuses);
                }
                else
                {
                    rowCount = data.Trend.Count;
                    AddBreakdown(book, "Trạng thái booking", data.BookingStatuses);
                    AddSheet(book, "Top xe", ["ID xe", "Xe", "Loại xe", "Booking tạo mới", "Hiện hoàn tất", "Giá trị đơn hoàn tất (VND)"],
                        data.TopVehicles.Select(x => new object?[] { Id(x.VehicleId), x.VehicleName, x.VehicleType, x.BookingsCreated, x.CompletedBookings, x.CompletedBookingValue }));
                }
                break;
            }
        }
        ct.ThrowIfCancellationRequested();
        using var stream = new MemoryStream();
        book.SaveAs(stream);
        return new(stream.ToArray(), $"movevn-{definition.Kind}-{period.FromDate:yyyyMMdd}-{period.ToDate:yyyyMMdd}.xlsx", rowCount);
    }

    private static void CheckCount(int count)
    {
        if (count > ReportCenterRules.MaxRows)
            throw new ReportCenterException(400, "Có hơn 20.000 bản ghi phù hợp. Hãy thu hẹp bộ lọc; hệ thống không xuất file thiếu dữ liệu.");
    }
    private static void AddFinancials(XLWorkbook book, BookingFinancialAmounts amounts)
    {
        AddSheet(book, "Dòng tiền đặt xe", ["Chỉ số", "Giá trị"],
            new object?[][] { ["Phạm vi", BookingFinancialExport.Scope] }.Concat(BookingFinancialExport.Rows(amounts)));
        var sheet = book.Worksheet("Dòng tiền đặt xe");
        sheet.Column(1).Width = 58;
        sheet.Column(2).Width = 65;
        sheet.Cell(2, 2).Style.Alignment.WrapText = true;
        sheet.Row(2).Height = 120;
    }
    private static void AddSelected(XLWorkbook book, string name, ReportDefinition definition, IEnumerable<Dictionary<string, object?>> rows)
    {
        var available = ReportCenterRules.Kinds.Single(x => x.Id == definition.Kind).Columns;
        var columns = definition.Columns.Count == 0 ? available : definition.Columns.Select(id => available.Single(x => x.Id == id)).ToList();
        AddSheet(book, name, columns.Select(x => x.Label).ToArray(), rows.Select(row => columns.Select(c => row[c.Id]).ToArray()));
    }
    private static void AddBreakdown(XLWorkbook book, string name, IEnumerable<ReportBreakdown> rows)
        => AddSheet(book, name, ["Nhóm", "Số lượng"], rows.Select(x => new object?[] { Label(x.Key), x.Count }));
    private static void AddSheet(XLWorkbook book, string name, string[] headers, IEnumerable<object?[]> rows)
    {
        var sheet = book.Worksheets.Add(name);
        for (var i = 0; i < headers.Length; i++) sheet.Cell(1, i + 1).Value = headers[i];
        // InsertData writes strings as text, including values beginning with '='; no source value becomes a formula.
        sheet.Cell(2, 1).InsertData(rows);
        var used = sheet.RangeUsed()!;
        sheet.Row(1).Style.Font.Bold = true;
        sheet.Row(1).Style.Font.FontColor = XLColor.White;
        sheet.Row(1).Style.Fill.BackgroundColor = XLColor.FromHtml("#7C3AED");
        sheet.Row(1).Height = 30;
        sheet.Row(1).Style.Alignment.WrapText = true;
        sheet.SheetView.FreezeRows(1);
        used.SetAutoFilter();
        sheet.Columns(1, headers.Length).Width = 24;
        sheet.Style.Font.FontName = "Calibri";
        sheet.Style.Font.FontSize = 11;
        foreach (var cell in used.CellsUsed().Where(c => c.DataType == XLDataType.DateTime))
            cell.Style.DateFormat.Format = "dd/mm/yyyy hh:mm";
        foreach (var cell in used.CellsUsed().Where(c => c.DataType == XLDataType.Number))
            cell.Style.NumberFormat.Format = "#,##0.##";
        if (name == "Thông tin") { sheet.Column(1).Width = 30; sheet.Column(2).Width = 85; sheet.Column(2).Style.Alignment.WrapText = true; }
    }
    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);
    private static DateTime Local(DateTime utc) => DateTime.SpecifyKind(utc.AddHours(7), DateTimeKind.Unspecified);
    private static string Label(string key) => key switch
    {
        "Pending" => "Chờ duyệt", "Approved" => "Đã duyệt", "DepositPaid" => "Đã đặt cọc", "Confirmed" => "Đã xác nhận",
        "InProgress" => "Đang thực hiện", "Completed" => "Hoàn tất", "Cancelled" => "Đã hủy", "Rejected" => "Từ chối",
        "Open" => "Mới mở", "Resolved" => "Đã xử lý", "Closed" => "Đã đóng", "Active" => "Hoạt động",
        "Suspended" => "Tạm khóa", "Hidden" => "Đã ẩn", "Urgent" => "Khẩn cấp", "High" => "Cao", "Normal" => "Bình thường", "Low" => "Thấp",
        _ => key
    };
}
