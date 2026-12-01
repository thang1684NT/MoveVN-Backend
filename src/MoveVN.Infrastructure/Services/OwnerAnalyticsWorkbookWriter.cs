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
        if (!report.IsSystemScope)
        {
            Sheet(book, "Tổng quan", ["Chỉ số", "Kỳ đã chọn", "Kỳ trước"], [
                ["Tổng thu nhập chủ xe (VND)", m.TotalOwnerIncome, before.TotalOwnerIncome],
                ["Thu từ đơn hủy (VND)", m.CancellationIncome, before.CancellationIncome],
                ["Doanh thu chủ xe sau phí (VND)", m.Revenue?.AfterFee, before.Revenue?.AfterFee],
                ["Qua ví sau phí (VND)", m.Revenue?.Wallet, before.Revenue?.Wallet],
                ["Tiền thuê qua ví sau phí (VND)", m.Revenue?.WalletRental, before.Revenue?.WalletRental],
                ["Phụ thu qua ví (VND)", m.Revenue?.WalletSurcharge, before.Revenue?.WalletSurcharge],
                ["Tiền thuê nhận trực tiếp (VND)", m.Revenue?.DirectRental, before.Revenue?.DirectRental],
                ["Phụ thu nhận trực tiếp (VND)", m.Revenue?.ExternalSurcharge, before.Revenue?.ExternalSurcharge],
                ["Nhận trực tiếp (VND)", m.Revenue?.Direct, before.Revenue?.Direct],
                ["Phí hệ thống đã tính trong doanh thu (VND)", m.Revenue?.PlatformFee, before.Revenue?.PlatformFee],
                ["Đơn hợp lệ", m.ConfirmedBookings, before.ConfirmedBookings],
                ["Chuyến hoàn tất", m.CompletedTrips, before.CompletedTrips],
                ["Tỷ lệ lịch thuê (%)", m.UtilizationRate, before.UtilizationRate],
                ["Tỷ lệ hủy (%)", m.CancellationRate, before.CancellationRate],
                ["Đánh giá trung bình", m.AverageRating, before.AverageRating],
                ["Yêu cầu tạo mới", m.BookingsCreated, before.BookingsCreated],
                ["Đơn hủy", m.CancelledBookings, before.CancelledBookings],
                ["Xe chưa có đơn hợp lệ", m.VehiclesWithoutBookings, before.VehiclesWithoutBookings],
                ["Tranh chấp tạo trong kỳ", m.DisputesCreated, before.DisputesCreated],
                ["Đang xử lý (nhóm tạo trong kỳ)", m.OpenDisputes, before.OpenDisputes],
                ["Đã xử lý (nhóm tạo trong kỳ)", m.ResolvedDisputes, before.ResolvedDisputes],
                ["Tranh chấp lũy kế đến cuối kỳ", m.LifetimeDisputes, before.LifetimeDisputes],
                ["Chuyến có tranh chấp tạo trong kỳ", m.DisputedBookings, before.DisputedBookings]]);
            Sheet(book, "Xu hướng", ["Kỳ", "Đơn hợp lệ", "Chuyến hoàn tất", "Tiền thuê qua ví sau phí (VND)", "Phụ thu qua ví (VND)", "Qua ví sau phí (VND)", "Tiền thuê nhận trực tiếp (VND)", "Phụ thu nhận trực tiếp (VND)", "Nhận trực tiếp (VND)", "Phí hệ thống (VND)", "Doanh thu chủ xe sau phí (VND)", "Thu từ đơn hủy (VND)", "Tổng thu nhập chủ xe (VND)"],
                report.Trend.Select(t => new object?[] { t.Period, t.ConfirmedBookings, t.CompletedTrips,
                    t.Revenue?.WalletRental, t.Revenue?.WalletSurcharge, t.Revenue?.Wallet, t.Revenue?.DirectRental,
                    t.Revenue?.ExternalSurcharge, t.Revenue?.Direct, t.Revenue?.PlatformFee, t.Revenue?.AfterFee,
                    t.CancellationIncome, t.TotalOwnerIncome }));
            Sheet(book, "Hiệu quả xe", ["Mã xe", "Tên xe", "Biển số", "Đơn hợp lệ", "Chuyến hoàn tất", "Tiền thuê qua ví sau phí (VND)", "Phụ thu qua ví (VND)", "Qua ví sau phí (VND)", "Tiền thuê nhận trực tiếp (VND)", "Phụ thu nhận trực tiếp (VND)", "Nhận trực tiếp (VND)", "Phí hệ thống (VND)", "Tỷ lệ lịch thuê (%)", "Đánh giá", "Tranh chấp trong kỳ", "Doanh thu chủ xe sau phí (VND)", "Loại xe", "Yêu cầu mới", "Ngày có lịch", "Ngày đội xe", "Đơn hủy", "Đơn từ chối", "Số đánh giá", "Đang xử lý", "Đã xử lý", "Tranh chấp lũy kế", "Chuyến có tranh chấp", "Thu từ đơn hủy (VND)", "Tổng thu nhập chủ xe (VND)"],
                report.AllVehicles.Select(v => new object?[] { v.VehicleId, v.Name, v.LicensePlate, v.ConfirmedBookings, v.CompletedTrips,
                    v.Revenue?.WalletRental, v.Revenue?.WalletSurcharge, v.Revenue?.Wallet, v.Revenue?.DirectRental,
                    v.Revenue?.ExternalSurcharge, v.Revenue?.Direct, v.Revenue?.PlatformFee, v.UtilizationRate,
                    v.AverageRating, v.DisputesCreated, v.Revenue?.AfterFee, v.VehicleType == "Car" ? "Ô tô" : "Xe máy",
                    v.BookingsCreated, v.BookedDays, v.FleetDays, v.CancelledBookings, v.RejectedBookings, v.ReviewCount,
                    v.OpenDisputes, v.ResolvedDisputes, v.LifetimeDisputes, v.DisputedBookings,
                    v.CancellationIncome, v.TotalOwnerIncome }));
            using var ownerStream = new MemoryStream(); book.SaveAs(ownerStream); return ownerStream.ToArray();
        }
        Sheet(book, "Tổng quan", ["Chỉ số", "Kỳ đã chọn", "Kỳ trước"], [
            ["Yêu cầu tạo mới", m.BookingsCreated, before.BookingsCreated], ["Đơn hợp lệ", m.ConfirmedBookings, before.ConfirmedBookings],
            ["Chuyến hoàn tất", m.CompletedTrips, before.CompletedTrips], ["Giá trị chuyến hoàn tất (VND)", m.CompletedTripValue, before.CompletedTripValue],
            ["Thu nhập qua ví (VND)", m.WalletIncome, before.WalletIncome], ["Thu nhập booking (VND)", m.BookingEarnings, before.BookingEarnings],
            ["Phụ thu qua ví (VND)", m.WalletSurchargeIncome, before.WalletSurchargeIncome],
            ["Tiền thuê trực tiếp đã xác nhận (VND)", m.DirectRentalIncome, before.DirectRentalIncome],
            ["Phụ thu trực tiếp đã nhận (VND)", m.ExternalSurchargeIncome, before.ExternalSurchargeIncome],
            ["Tổng thực nhận đã ghi nhận (VND)", m.TotalReceived, before.TotalReceived],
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
        Sheet(book, "Xu hướng", ["Kỳ", "Yêu cầu mới", "Đơn hợp lệ", "Chuyến hoàn tất", "Giá trị chuyến hoàn tất (VND)", "Thu nhập qua ví (VND)", "Phụ thu qua ví (VND)", "Tiền thuê trực tiếp (VND)", "Phụ thu trực tiếp (VND)", "Tổng thực nhận (VND)"],
            report.Trend.Select(t => new object?[] { t.Period, t.BookingsCreated, t.ConfirmedBookings, t.CompletedTrips, t.CompletedTripValue, t.WalletIncome, t.WalletSurchargeIncome, t.DirectRentalIncome, t.ExternalSurchargeIncome, t.TotalReceived }));
        Sheet(book, "Hiệu quả xe", ["Mã xe", "Tên xe", "Biển số", "Loại xe", "Yêu cầu mới", "Đơn hợp lệ", "Chuyến hoàn tất", "Giá trị chuyến hoàn tất (VND)", "Thu nhập chủ xe qua ví (VND)", "Ngày có lịch", "Ngày đội xe", "Tỷ lệ lịch thuê (%)", "Đơn hủy", "Đơn từ chối", "Đánh giá", "Số đánh giá", "Tranh chấp trong kỳ", "Đang xử lý", "Đã xử lý", "Tranh chấp lũy kế", "Chuyến có tranh chấp", "Phí nền tảng (VND)", "Phụ thu qua ví (VND)", "Tiền thuê trực tiếp (VND)", "Phụ thu trực tiếp (VND)", "Tổng thực nhận (VND)"],
            report.AllVehicles.Select(v => new object?[] { v.VehicleId, v.Name, v.LicensePlate, v.VehicleType == "Car" ? "Ô tô" : "Xe máy", v.BookingsCreated, v.ConfirmedBookings, v.CompletedTrips, v.CompletedTripValue, v.WalletIncome, v.BookedDays, v.FleetDays, v.UtilizationRate, v.CancelledBookings, v.RejectedBookings, v.AverageRating, v.ReviewCount, v.DisputesCreated, v.OpenDisputes, v.ResolvedDisputes, v.LifetimeDisputes, v.DisputedBookings, v.PlatformRevenue, v.WalletSurchargeIncome, v.DirectRentalIncome, v.ExternalSurchargeIncome, v.TotalReceived }));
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
