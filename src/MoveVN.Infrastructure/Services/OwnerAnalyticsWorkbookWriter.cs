using System.Globalization;
using ClosedXML.Excel;
using MoveVN.Application.Modules.Owner.Analytics;

namespace MoveVN.Infrastructure.Services;

public sealed class OwnerAnalyticsWorkbookWriter : IOwnerAnalyticsWorkbookWriter
{
    public byte[] Write(OwnerAnalyticsResponse report, long? vehicleId)
    {
        using var book = new XLWorkbook();
        book.Properties.Author = "MoveVN"; book.Properties.Title = report.IsSystemScope ? "Thống kê từng xe toàn hệ thống" : "Thống kê chủ xe";
        Sheet(book, "Thông tin", ["Thông tin", "Giá trị"], [
            ["Từ ngày", report.Period.FromDate.ToString("dd/MM/yyyy")], ["Đến ngày", report.Period.ToDate.ToString("dd/MM/yyyy")],
            ["Múi giờ", report.TimeZone], ["Tạo lúc", report.GeneratedAt.AddHours(7).ToString("HH:mm dd/MM/yyyy")],
            ["Phạm vi", vehicleId.HasValue ? "Xe #" + vehicleId : report.IsSystemScope ? "Toàn bộ xe trong hệ thống" : "Toàn bộ đội xe của bạn"],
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
            ["Đánh giá trung bình", m.AverageRating, before.AverageRating],
            ["Tranh chấp tạo trong kỳ", m.DisputesCreated, before.DisputesCreated],
            ["Đang xử lý (nhóm tạo trong kỳ)", m.OpenDisputes, before.OpenDisputes],
            ["Đã xử lý (nhóm tạo trong kỳ)", m.ResolvedDisputes, before.ResolvedDisputes],
            ["Tranh chấp lũy kế đến cuối kỳ", m.LifetimeDisputes, before.LifetimeDisputes],
            ["Chuyến có tranh chấp tạo trong kỳ", m.DisputedBookings, before.DisputedBookings],
            ["Phí nền tảng đã ghi nhận (VND)", m.PlatformRevenue, before.PlatformRevenue]]);
        Sheet(book, "Xu hướng", ["Kỳ", "Yêu cầu mới", "Đơn hợp lệ", "Chuyến hoàn tất", "Giá trị chuyến hoàn tất (VND)", "Thu nhập qua ví (VND)"],
            report.Trend.Select(t => new object?[] { t.Period, t.BookingsCreated, t.ConfirmedBookings, t.CompletedTrips, t.CompletedTripValue, t.WalletIncome }));
        Sheet(book, "Hiệu quả xe", ["Mã xe", "Tên xe", "Biển số", "Loại xe", "Yêu cầu mới", "Đơn hợp lệ", "Chuyến hoàn tất", "Giá trị chuyến hoàn tất (VND)", "Thu nhập chủ xe qua ví (VND)", "Ngày có lịch", "Ngày đội xe", "Tỷ lệ lịch thuê (%)", "Đơn hủy", "Đơn từ chối", "Đánh giá", "Số đánh giá", "Tranh chấp trong kỳ", "Đang xử lý", "Đã xử lý", "Tranh chấp lũy kế", "Chuyến có tranh chấp", "Phí nền tảng (VND)"],
            report.AllVehicles.Select(v => new object?[] { v.VehicleId, v.Name, v.LicensePlate, v.VehicleType == "Car" ? "Ô tô" : "Xe máy", v.BookingsCreated, v.ConfirmedBookings, v.CompletedTrips, v.CompletedTripValue, v.WalletIncome, v.BookedDays, v.FleetDays, v.UtilizationRate, v.CancelledBookings, v.RejectedBookings, v.AverageRating, v.ReviewCount, v.DisputesCreated, v.OpenDisputes, v.ResolvedDisputes, v.LifetimeDisputes, v.DisputedBookings, v.PlatformRevenue }));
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
