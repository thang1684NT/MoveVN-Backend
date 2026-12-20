using System.Globalization;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MoveVN.Infrastructure.Services;

public sealed class InspectionPdfGenerator : IInspectionPdfGenerator
{
    private static string PhotoLabel(string? category) => category switch
    {
        "Front" => "Mặt trước", "Rear" => "Mặt sau", "Left" => "Bên trái", "Right" => "Bên phải",
        "FrontLeft" => "Góc trước trái", "FrontRight" => "Góc trước phải",
        "RearLeft" => "Góc sau trái", "RearRight" => "Góc sau phải",
        "Dashboard" => "Đồng hồ km / nhiên liệu / pin", "Interior" => "Tổng quan nội thất",
        "Damage" => "Trầy xước / hư hỏng", _ => "Ảnh bổ sung"
    };
    private static string Money(decimal amount) => amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN")) + " đ";
    private static string Date(DateTime value) => (value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime()).AddHours(7).ToString("dd/MM/yyyy HH:mm:ss") + " (GMT+7)";
    public byte[] Generate(BookingResponse booking, InspectionReportResponse report, IReadOnlyDictionary<long, byte[]>? images = null)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var checkout = report.Type == "CheckOut";
        var rentalRemaining = Math.Max(booking.TotalAmount - booking.EscrowAmount, 0);
        return Document.Create(doc => { doc.Page(page =>
        {
            page.Size(PageSizes.A4); page.Margin(32);
            page.DefaultTextStyle(s => s.FontFamily("Lato").FontSize(10.5f).LineHeight(1.3f));
            page.Header().PaddingBottom(14).Column(c =>
            {
                c.Item().Text("MoveVN").FontSize(22).Bold().FontColor("#166534");
                c.Item().Text(checkout ? "BIÊN BẢN TRẢ XE (CHECK-OUT)" : "BIÊN BẢN NHẬN XE (CHECK-IN)").FontSize(17).Bold();
                c.Item().Text($"Đơn {booking.BookingCode} | Biên bản #{report.Id} | Phiên bản {report.DisplayVersion ?? report.Version}");
            });
            page.Content().Column(c =>
            {
                c.Spacing(6);
                c.Item().Text($"Khách thuê: {booking.CustomerName ?? "-"}");
                c.Item().Text($"Chủ xe: {booking.OwnerName ?? "-"}");
                c.Item().Text($"Xe: {booking.VehicleName ?? "-"}");
                c.Item().Text($"Lịch thuê: {Date(booking.StartDate)} - {Date(booking.EndDate)}");
                c.Item().Text($"Ngày lập: {Date(report.CreatedAt)}");
                if (report.ActualReturnAt.HasValue) c.Item().Text($"Bàn giao thực tế: {Date(report.ActualReturnAt.Value)}");
                c.Item().Text($"Xác nhận của khách: {(report.IsCustomerConfirmed ? "Đã xác nhận" : "Chưa xác nhận")}").Bold();
                c.Item().PaddingTop(10).Text("TÌNH TRẠNG XE").Bold();
                c.Item().Text($"Đồng hồ km: {report.OdometerKm?.ToString() ?? "Chưa ghi nhận"} | Nhiên liệu: {report.FuelLevel ?? "Chưa ghi nhận"}");
                c.Item().Text($"Hư hỏng: {(report.DamageNoted ? report.DamageDescription ?? "Có ghi nhận" : "Không ghi nhận")}");
                if (checkout && report.InitialOdometerKm.HasValue)
                    c.Item().Text($"Đối chiếu công-tơ-mét: nhận {report.InitialOdometerKm:N0} km - trả {report.OdometerKm:N0} km");
                if (checkout && report.TravelledKm.HasValue)
                    c.Item().Text($"Đã đi: {report.TravelledKm:N0} km | Hạn mức: {report.IncludedKm:N0} km | Vượt: {report.ExcessKm:N0} km");
                c.Item().PaddingTop(10).Text("ĐỐI CHIẾU THANH TOÁN (VND)").Bold();
                c.Item().Table(t =>
                {
                    t.ColumnsDefinition(cols => { cols.RelativeColumn(3); cols.RelativeColumn(); });
                    void Row(string label, decimal? value)
                    {
                        t.Cell().BorderBottom(0.5f).BorderColor("#DDDDDD").Padding(5).Text(label);
                        t.Cell().BorderBottom(0.5f).BorderColor("#DDDDDD").Padding(5).AlignRight().Text(value.HasValue ? Money(value.Value) : "Chưa đối soát");
                    }
                    Row("Tổng tiền thuê và phí đặt xe", booking.TotalAmount);
                    Row("Đã thanh toán qua hệ thống", booking.EscrowAmount);
                    Row("Tiền thuê còn thanh toán trực tiếp (*)", rentalRemaining);
                    if (checkout)
                    {
                        Row("Phụ phí trả trễ", report.LateReturnFeeStatus == "MissingPolicy" ? null : report.LateReturnFee ?? 0);
                        Row("Phụ phí vượt km", report.ExcessMileageFee);
                        foreach (var fee in report.AdditionalSurcharges)
                            Row($"{fee.Name} ({fee.Quantity:N2} x {Money(fee.UnitPrice)}) - {fee.Note}", fee.Amount);
                        Row("Phụ phí đã thu", report.PaidSurchargeAmount);
                        Row("Phụ phí chưa thanh toán", report.OutstandingSurchargeAmount);
                        Row("Phụ phí chờ khách xác nhận", report.PendingSurchargeAmount);
                        Row(report.LateReturnFeeStatus == "MissingPolicy" ? "Tạm tính, chưa gồm phí trả trễ (*)" : "Còn thanh toán theo dữ liệu hệ thống (*)", rentalRemaining + report.OutstandingSurchargeAmount + report.PendingSurchargeAmount);
                    }
                });
                if (checkout && report.ExternalPendingSurchargeAmount > 0)
                    c.Item().Text($"Chọn trả trực tiếp: {Money(report.ExternalPendingSurchargeAmount)} - chờ chủ xe xác nhận nhận tiền. Không trừ ví.");
                if (checkout && report.ExternalPaidSurchargeAmount > 0)
                    c.Item().Text($"Đã trả trực tiếp và được chủ xe xác nhận: {Money(report.ExternalPaidSurchargeAmount)}.");
                c.Item().Text("(*) Chưa trừ tiền thanh toán trực tiếp vì hệ thống chưa ghi nhận khoản này. Hai bên đối chiếu chứng từ để tránh thu trùng. Phụ phí chờ xác nhận chưa được thu.").FontSize(9).FontColor("#555555");
                c.Item().Text("Ô ghi nhận hư hỏng chỉ mô tả tình trạng xe. Bồi thường cần được hai bên thống nhất hoặc xử lý qua tranh chấp.").FontSize(9);
                if (report.Images.Count > 0) c.Item().Text($"Ảnh đối chiếu: {report.Images.Count} ảnh được đính kèm ở các trang sau.").FontSize(10);
                if (!string.IsNullOrEmpty(report.LateReturnFeeNote)) c.Item().Text(report.LateReturnFeeNote).FontColor("#92400E").FontSize(10);

            });
            page.Footer().PaddingTop(15).AlignCenter().Text(t => { t.Span("MoveVN | "); t.CurrentPageNumber(); t.Span(" / "); t.TotalPages(); });
        });
        for (var i = 0; i < report.Images.Count; i++)
        {
            var photo = report.Images[i];
            var number = i + 1;
            doc.Page(page =>
            {
                page.Size(PageSizes.A4); page.Margin(32);
                page.DefaultTextStyle(t => t.FontFamily("Lato").FontSize(11));
                page.Header().PaddingBottom(15).Column(c =>
                {
                    c.Item().Text($"MoveVN - ẢNH BIÊN BẢN {(checkout ? "TRẢ" : "NHẬN")} XE").Bold().FontSize(15);
                    c.Item().Text($"Đơn {booking.BookingCode} | Phiên bản {report.DisplayVersion ?? report.Version} | Ảnh {number}/{report.Images.Count}");
                    if (photo.PhotoCategory is not null) c.Item().Text(PhotoLabel(photo.PhotoCategory));
                });
                page.Content().Column(c =>
                {
                    c.Spacing(12);
                    if (images?.TryGetValue(photo.Id, out var bytes) == true)
                        c.Item().Height(565).AlignCenter().AlignMiddle().Image(bytes).FitArea();
                    else
                        c.Item().Height(565).Border(1).BorderColor("#DDDDDD").AlignCenter().AlignMiddle().Text("Không tải được ảnh. Vui lòng mở ảnh gốc hoặc xuất lại PDF khi có kết nối.");
                    c.Item().Hyperlink(photo.ImageUrl).Text($"Ảnh #{photo.Id} - Mở ảnh gốc").FontColor("#166534");
                    c.Item().Text("Ảnh hiển thị vừa trang, giữ nguyên tỷ lệ. Liên kết mở file bằng chứng gốc.").FontSize(9).FontColor("#555555");
                });
                page.Footer().AlignCenter().Text(t => { t.Span("MoveVN | "); t.CurrentPageNumber(); t.Span(" / "); t.TotalPages(); });
            });
        }
        }).GeneratePdf();
    }
}
