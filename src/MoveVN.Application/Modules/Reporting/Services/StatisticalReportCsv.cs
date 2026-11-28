using System.Globalization;
using System.Text;
using MoveVN.Application.Modules.Reporting.DTOs;

namespace MoveVN.Application.Modules.Reporting.Services;

public static class StatisticalReportCsv
{
    public static string Render(StatisticalReportResponse report)
    {
        var csv = new StringBuilder();
        void Row(params object?[] cells) => csv.AppendLine(string.Join(",", cells.Select(Cell)));
        void Breakdown(string title, IEnumerable<ReportBreakdown> items)
        {
            Row(); Row(title); Row("Nhóm", "Số lượng");
            foreach (var item in items) Row(item.Key, item.Count);
        }
        Row("MOVEVN — BÁO CÁO THỐNG KÊ");
        Row("Từ ngày", report.Period.FromDate.ToString("yyyy-MM-dd"), "Đến ngày", report.Period.ToDate.ToString("yyyy-MM-dd"));
        Row("Múi giờ", report.TimeZone, "Nhóm theo", report.Period.Granularity);
        Row("Thời điểm tạo (UTC)", report.GeneratedAt.ToString("O"));
        Row("Kỳ so sánh", report.ComparisonPeriod.FromDate.ToString("yyyy-MM-dd"), report.ComparisonPeriod.ToDate.ToString("yyyy-MM-dd"));
        Row(); Row("Chỉ số", "Kỳ đã chọn", "Kỳ trước");
        var s = report.Summary; var p = report.PreviousSummary;
        Row("Đơn tạo mới", s.BookingsCreated, p.BookingsCreated);
        Row("Đơn tạo trong kỳ hiện hoàn tất", s.CompletedBookings, p.CompletedBookings);
        Row("Đơn tạo trong kỳ hiện đã hủy", s.CancelledBookings, p.CancelledBookings);
        Row("Đơn tạo trong kỳ hiện bị từ chối", s.RejectedBookings, p.RejectedBookings);
        Row("Tỷ lệ hoàn tất (%)", s.CompletionRate, p.CompletionRate);
        Row("Tỷ lệ hủy (%)", s.CancellationRate, p.CancellationRate);
        Row("Lần đầu hoàn tất trong kỳ (theo lịch sử)", s.CompletionEvents, p.CompletionEvents);
        Row("Giá trị đơn tạo mới (VND, không phải doanh thu)", s.BookingValue, p.BookingValue);
        Row("Doanh thu phí nền tảng đã ghi nhận (VND)", s.RecordedRevenue, p.RecordedRevenue);
        Row("Giao dịch doanh thu đã hoàn tất", s.RevenueTransactions, p.RevenueTransactions);
        Row("Người dùng mới", s.NewUsers, p.NewUsers);
        Row("Xe đăng mới", s.NewVehicles, p.NewVehicles);
        Row("Ticket tạo mới", s.TicketsCreated, p.TicketsCreated);
        Row("Ticket xử lý trong kỳ", s.TicketsResolved, p.TicketsResolved);
        Row("Thời gian xử lý TB (giờ)", s.AverageResolutionHours, p.AverageResolutionHours);
        Row("Tranh chấp tạo mới", s.DisputesCreated, p.DisputesCreated);
        Row("Tranh chấp xử lý trong kỳ", s.DisputesResolved, p.DisputesResolved);
        Row(); Row("DÒNG TIỀN CỦA ĐƠN TẠO TRONG KỲ");
        Row("Phạm vi", BookingFinancialExport.Scope);
        Row("Chỉ số", "Giá trị (VND)");
        foreach (var item in BookingFinancialExport.Rows(report.BookingFinancials)) Row(item);
        Row(); Row("XU HƯỚNG");
        Row("Đầu kỳ nhóm", "Nhãn", "Đơn mới", "Lần đầu hoàn tất", "Doanh thu (VND)", "Người dùng mới", "Xe mới", "Ticket mới");
        foreach (var t in report.Trend) Row(t.Period, t.Label, t.BookingsCreated, t.CompletionEvents, t.RecordedRevenue, t.NewUsers, t.NewVehicles, t.TicketsCreated);
        Breakdown("TRẠNG THÁI ĐƠN TẠO TRONG KỲ", report.BookingStatuses);
        Breakdown("LOẠI XE CỦA ĐƠN TẠO TRONG KỲ", report.VehicleTypes);
        Breakdown("TRẠNG THÁI TICKET TẠO TRONG KỲ", report.TicketStatuses);
        Breakdown("DANH MỤC TICKET TẠO TRONG KỲ", report.TicketCategories);
        Breakdown("ĐỘ ƯU TIÊN TICKET TẠO TRONG KỲ", report.TicketPriorities);
        Breakdown("TRẠNG THÁI TRANH CHẤP TẠO TRONG KỲ", report.DisputeStatuses);
        Row(); Row("TOP 10 XE — ĐƠN TẠO TRONG KỲ");
        Row("Mã xe", "Tên xe", "Loại xe", "Đơn tạo mới", "Đơn hiện hoàn tất", "Giá trị đơn hiện hoàn tất (VND)");
        foreach (var v in report.TopVehicles) Row(v.VehicleId, v.VehicleName, v.VehicleType, v.BookingsCreated, v.CompletedBookings, v.CompletedBookingValue);
        Row(); Row("KẾT QUẢ XỬ LÝ TICKET THEO NGƯỜI ĐƯỢC PHÂN CÔNG HIỆN TẠI");
        Row("Mã nhân viên", "Tên", "Ticket tạo trong kỳ được phân công", "Ticket còn mở hiện tại (mọi thời điểm)", "Ticket xử lý trong kỳ", "Thời gian TB (giờ)");
        foreach (var staff in report.StaffPerformance) Row(staff.StaffId, staff.StaffName, staff.AssignedTickets, staff.OpenTickets, staff.ResolvedInPeriod, staff.AverageResolutionHours);
        Row(); Row("HIỆN TRẠNG TOÀN HỆ THỐNG — KHÔNG LỌC NGÀY");
        var snapshot = report.Snapshot;
        Row("Người dùng", snapshot.TotalUsers); Row("Người dùng Active", snapshot.ActiveUsers);
        Row("Tổng xe", snapshot.TotalVehicles); Row("Xe đã duyệt", snapshot.ApprovedVehicles); Row("Xe chờ duyệt", snapshot.PendingVehicles);
        Row("Đơn chờ phản hồi", snapshot.PendingBookings); Row("Đơn đang hoạt động", snapshot.ActiveBookings);
        Row("Ticket còn mở", snapshot.OpenTickets); Row("Ticket chưa phân công", snapshot.UnassignedTickets); Row("Ticket khẩn cấp còn mở", snapshot.UrgentTickets);
        Row("Tranh chấp chưa đóng", snapshot.OpenDisputes);
        Row(); Row("CÁCH TÍNH");
        Row("Doanh thu", "Tổng Amount của WalletTransaction loại PlatformFeeRevenue, trạng thái Completed, theo CreatedAt; có thể bao gồm phí hủy và phí phạt đã ghi nhận.");
        Row("Đơn hoàn tất", "Trạng thái hiện tại của đơn tạo trong kỳ. Sự kiện hoàn tất trên biểu đồ lấy lần đầu ToStatus=Completed; đơn thiếu lịch sử không được suy đoán từ UpdatedAt.");
        Row("Ticket xử lý", "Ticket hiện Resolved/Closed có ResolvedAt trong kỳ, kể cả tạo trước kỳ; thời gian trung bình từ CreatedAt đến ResolvedAt, loại mốc thời gian âm.");
        Row("Tranh chấp xử lý", "Tranh chấp hiện Resolved/Closed có ResolvedAt (hoặc ClosedAt khi thiếu ResolvedAt) trong kỳ.");
        Row("Khoảng thời gian", "Ngày bắt đầu và kết thúc đều được tính theo UTC+7. Tuần bắt đầu thứ Hai; tuần/tháng ở biên chỉ tính dữ liệu thuộc khoảng đã chọn.");
        return csv.ToString();
    }

    private static string Cell(object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        // Spreadsheet formula injection: textual values may be user-controlled (staff/vehicle names).
        if (value is string && text.TrimStart() is { Length: > 0 } trimmed && "=+-@".Contains(trimmed[0]))
            text = "'" + text;
        return "\"" + text.Replace("\"", "\"\"") + "\"";
    }
}
