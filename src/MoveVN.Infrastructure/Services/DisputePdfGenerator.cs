using System.Globalization;
using System.Text.Json;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace MoveVN.Infrastructure.Services;

public sealed class DisputePdfGenerator : IDisputePdfGenerator
{
    private static readonly CultureInfo Locale = CultureInfo.GetCultureInfo("vi-VN");
    private static string Money(decimal? amount) => amount.HasValue ? amount.Value.ToString("N0", Locale) + " đ" : "Chưa ghi nhận";
    private static string Date(DateTime value) => (value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime()).AddHours(7).ToString("dd/MM/yyyy HH:mm", Locale) + " (GMT+7)";
    private static string Status(string value) => value switch
    {
        "Open" => "Mới mở", "Investigating" => "Đang đối chiếu", "NeedMoreEvidence" => "Chờ bổ sung bằng chứng",
        "DecisionIssued" => "Chờ xác nhận kết quả", "Escalated" => "Chuyển Admin",
        "AwaitingExternalSettlement" => "Chờ xác nhận quyết toán", "Resolved" => "Đã xử lý", _ => value
    };
    private static string Problem(string value) => value switch
    {
        "Damage" => "Hư hại xe", "Payment" => "Thanh toán", "LateReturn" => "Trả xe muộn",
        "Accident" => "Tai nạn", "TrafficFine" => "Phạt nguội", _ => "Khác"
    };
    private static string Action(string value) => value switch
    {
        "DisputeCreated" => "Mở tranh chấp", "DisputeInvestigating" => "Tiếp nhận xử lý",
        "DisputeNeedMoreEvidence" => "Yêu cầu bổ sung bằng chứng", "DisputeEvidenceSubmitted" => "Bổ sung bằng chứng",
        "DisputeDecisionIssued" => "Ghi nhận phương án xử lý", "DisputeReviewRequested" => "Đề nghị Admin xem xét lại", "DisputeEscalated" => "Bàn giao cho Admin",
        "DisputeResultAccepted" => "Chấp nhận phương án", "ExternalSettlementConfirmed" => "Xác nhận quyết toán",
        "DisputeAdminClosed" => "Admin đóng hồ sơ", _ => value
    };

    public byte[] Generate(DisputeDetailResponse dispute)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(36);
            page.DefaultTextStyle(style => style.FontFamily("Lato").FontSize(10).LineHeight(1.4f));
            page.Header().PaddingBottom(16).Column(column =>
            {
                column.Item().Text("MoveVN").FontSize(22).SemiBold().FontColor("#166534");
                column.Item().Text("HỒ SƠ TRANH CHẤP").FontSize(18).Bold();
                column.Item().Text($"Hồ sơ #{dispute.Id} · Đơn {dispute.BookingCode} · {Status(dispute.Status)}").FontColor("#475569");
            });
            page.Content().Column(column =>
            {
                column.Spacing(7);
                void Heading(string text) => column.Item().PaddingTop(12).BorderBottom(1).BorderColor("#E2E8F0").PaddingBottom(5).Text(text).FontSize(12).SemiBold();
                void Text(string text) => column.Item().Text(text);
                void Links(string? value)
                {
                    foreach (var url in (value ?? "").Split(['\n', '\r', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https")
                            column.Item().Hyperlink(url).Text(url).FontSize(9).FontColor("#166534").BreakAnywhere();
                }
                Heading("Thông tin hồ sơ");
                Text($"Vấn đề: {Problem(dispute.ReportType)}");
                Text($"Khách thuê: {dispute.CustomerName} · Chủ xe: {dispute.OwnerName}");
                Text($"Người phụ trách: {(dispute.AdminManaged ? "Admin" : dispute.AssignedStaffName ?? "Chưa tiếp nhận")}");
                Text($"Mở hồ sơ: {Date(dispute.CreatedAt)} · Cập nhật: {Date(dispute.UpdatedAt)}");
                Text(dispute.Description);
                Links(dispute.EvidenceUrls);

                Heading("Phương án xử lý và xác nhận");
                Text(dispute.Resolution ?? "Chưa ghi nhận phương án xử lý.");
                if (dispute.DecisionIssuedAt.HasValue) Text($"Ngày ghi nhận: {Date(dispute.DecisionIssuedAt.Value)}");
                if (dispute.CompensationDirection != "NoCompensation")
                {
                    Text(dispute.CompensationDirection == "CustomerPaysOwner" ? "Khách thuê thanh toán cho chủ xe" : "Chủ xe thanh toán / hoàn cho khách thuê");
                    Text($"Số tiền tham khảo: {Money(dispute.FinalCompensationAmount ?? dispute.CompensationAmount)}");
                    if (dispute.CompensationTotalAmount.HasValue)
                        Text($"Tổng chi phí: {Money(dispute.CompensationTotalAmount)} · Khách thuê chịu {dispute.CustomerResponsibilityPercent}% · Chủ xe chịu {dispute.OwnerResponsibilityPercent}%");
                }
                else Text("Không phát sinh bồi thường theo phương án hiện tại.");
                if (!string.IsNullOrWhiteSpace(dispute.PaymentAdjustmentNote)) Text($"Ghi chú thanh toán: {dispute.PaymentAdjustmentNote}");
                Text($"Khách thuê: {(dispute.CustomerAccepted ? "Đã đồng ý" : "Chưa đồng ý")} · Chủ xe: {(dispute.OwnerAccepted ? "Đã đồng ý" : "Chưa đồng ý")}");
                Text($"Liên hệ cơ quan chức năng nếu không đạt thỏa thuận: {(dispute.ContactAuthoritiesIfUnresolved ? "Đã chọn" : "Chưa chọn")}");
                column.Item().Text("Phương án và số tiền chỉ để hai bên tham khảo, tự thỏa thuận và thanh toán trực tiếp. Lựa chọn liên hệ cơ quan chức năng chỉ ghi nhận hướng xử lý tiếp theo; người có nhu cầu chủ động liên hệ.").FontSize(9).FontColor("#64748B");
                if (dispute.Status == "AwaitingExternalSettlement" || dispute.CustomerExternalConfirmed || dispute.OwnerExternalConfirmed)
                    Text($"Quyết toán: {Money(dispute.ExternalSettlementAmount)} · Khách xác nhận: {(dispute.CustomerExternalConfirmed ? "Có" : "Chưa")} · Chủ xe xác nhận: {(dispute.OwnerExternalConfirmed ? "Có" : "Chưa")}");

                Heading("Biên bản check-in / check-out");
                if (dispute.InspectionReports.Count == 0) Text("Chưa có biên bản đính kèm.");
                foreach (var report in dispute.InspectionReports.GroupBy(report => report.Type).Select(group => group.OrderByDescending(report => report.Version).ThenByDescending(report => report.CreatedAt).First()))
                {
                    column.Item().PaddingTop(5).Text(report.Type == "CheckIn" ? "Biên bản check-in" : "Biên bản check-out").SemiBold();
                    Text($"Ngày lập: {Date(report.CreatedAt)} · {(report.IsCustomerConfirmed ? "Khách đã xác nhận" : "Khách chưa xác nhận")}");
                    Text($"Số km: {report.OdometerKm?.ToString("N0", Locale) ?? "Chưa ghi nhận"} · Nhiên liệu / pin: {report.FuelLevel ?? "Chưa ghi nhận"}");
                    Text(report.DamageNoted ? $"Hư hỏng: {report.DamageDescription ?? "Có ghi nhận"}" : "Không ghi nhận hư hỏng.");
                    if (report.Type == "CheckOut")
                    {
                        Text($"Phí trả trễ: {Money(report.LateReturnFee)} · Phí vượt km: {Money(report.ExcessMileageFee)}");
                        foreach (var fee in report.AdditionalSurcharges) Text($"{fee.Name}: {Money(fee.Amount)} {fee.Note}");
                    }
                    foreach (var photo in report.Images) Links(photo.ImageUrl);
                }

                if (dispute.EvidenceSubmissions.Count > 0)
                {
                    Heading("Phản hồi và bằng chứng bổ sung");
                    foreach (var submission in dispute.EvidenceSubmissions.OrderBy(item => item.CreatedAt))
                    {
                        column.Item().PaddingTop(4).Text($"{submission.SubmittedByName} · {Date(submission.CreatedAt)}").SemiBold();
                        Text(submission.Message);
                        Links(submission.EvidenceUrls);
                    }
                }
                if (dispute.EvidenceRequestedAt.HasValue)
                {
                    Heading("Yêu cầu bổ sung hiện tại");
                    Text(dispute.EvidenceRequestMessage ?? "Chưa có nội dung yêu cầu.");
                    Text($"Ngày yêu cầu: {Date(dispute.EvidenceRequestedAt.Value)}");
                }
                Heading("Lịch sử xử lý");
                foreach (var log in dispute.AuditLogs.OrderBy(item => item.CreatedAt))
                {
                    column.Item().PaddingTop(4).Text($"{Date(log.CreatedAt)} · {log.ActorName} · {Action(log.Action)}").SemiBold();
                    var detail = AuditDetail(log.NewValue);
                    if (!string.IsNullOrWhiteSpace(detail)) Text(detail);
                }
                if (!string.IsNullOrWhiteSpace(dispute.AdminCloseReason)) Text($"Lý do đóng hồ sơ: {dispute.AdminCloseReason}");
            });
            page.Footer().PaddingTop(16).AlignCenter().Text(text =>
            {
                text.Span($"MoveVN · Xuất {Date(DateTime.UtcNow)} · ");
                text.CurrentPageNumber(); text.Span(" / "); text.TotalPages();
            });
        })).GeneratePdf();
    }

    private static string? AuditDetail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (!value.TrimStart().StartsWith('{')) return Status(value);
        try
        {
            using var document = JsonDocument.Parse(value);
            return string.Join("\n", document.RootElement.EnumerateObject()
                .Where(property => property.Name.Equals("resolution", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("message", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("evidenceRequestMessage", StringComparison.OrdinalIgnoreCase))
                .Select(property => property.Value.ToString()));
        }
        catch (JsonException) { return value; }
    }
}
