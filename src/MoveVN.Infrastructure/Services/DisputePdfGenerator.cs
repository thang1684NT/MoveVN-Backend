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
    private const string Ink = "#000000";
    private const string Muted = "#333333";
    private const string Rule = "#999999";

    private static string Money(decimal? amount) => amount.HasValue ? amount.Value.ToString("N0", Locale) + " đ" : "Chưa ghi nhận";
    private static string Date(DateTime value) => (value.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(value, DateTimeKind.Utc) : value.ToUniversalTime()).AddHours(7).ToString("dd/MM/yyyy HH:mm:ss", Locale) + " (GMT+7)";

    private static string Status(string value) => value switch
    {
        "Open" => "Mới mở",
        "Investigating" => "Đang đối chiếu",
        "NeedMoreEvidence" => "Chờ bổ sung bằng chứng",
        "DecisionIssued" => "Chờ xác nhận kết quả",
        "Escalated" => "Chuyển Admin",
        "AwaitingExternalSettlement" => "Chờ xác nhận quyết toán",
        "Resolved" => "Đã xử lý",
        _ => value
    };

    private static string FineStatus(string value) => value switch
    {
        "Submitted" => "Mới gửi thông báo",
        "AwaitingCustomerResponse" => "Chờ khách phản hồi trách nhiệm",
        "ResponsibilityDisputed" => "Khách khiếu nại trách nhiệm",
        "AwaitingPayment" => "Chờ khách nộp phạt",
        "PaymentProofSubmitted" => "Khách đã nộp chứng từ",
        "AwaitingOwnerRejectionReview" => "Chờ chủ xe phản hồi đề xuất từ chối",
        "RejectionDisputed" => "Chủ xe phản đối từ chối (chuyển Admin)",
        "Resolved" => "Đã hoàn tất phạt nguội",
        "Rejected" => "Đã từ chối hồ sơ",
        "Closed" => "Đã đóng hồ sơ (chuyển cơ quan chức năng)",
        _ => value
    };

    private static string ProofStatus(string value) => value switch
    {
        "Pending" => "Chờ duyệt",
        "Approved" => "Đã xác minh",
        "Rejected" => "Bị từ chối",
        _ => value
    };

    private static string Problem(string value) => value switch
    {
        "Damage" => "Hư hại xe",
        "Payment" => "Thanh toán",
        "LateReturn" => "Trả xe muộn",
        "Accident" => "Tai nạn",
        "TrafficFine" => "Phạt nguội",
        _ => "Khác"
    };

    private static string Action(string value) => value switch
    {
        "DisputeCreated" => "Mở tranh chấp",
        "DisputeInvestigating" => "Tiếp nhận xử lý",
        "DisputeNeedMoreEvidence" => "Yêu cầu bổ sung bằng chứng",
        "DisputeEvidenceSubmitted" => "Bổ sung bằng chứng",
        "DisputeDecisionIssued" => "Ghi nhận phương án xử lý",
        "DisputeReviewRequested" => "Đề nghị Admin xem xét lại",
        "DisputeEscalated" => "Bàn giao cho Admin",
        "DisputeResponseOverdue" => "Quá hạn phản hồi — tự động chuyển Admin",
        "DisputeResultAccepted" => "Chấp nhận phương án",
        "ExternalSettlementConfirmed" => "Xác nhận quyết toán",
        "DisputeWithdrawn" => "Khách thuê hủy tranh chấp",
        "DisputeAdminClosed" => "Admin đóng hồ sơ",
        "TrafficFineCreated" => "Mở hồ sơ phạt nguội",
        "TrafficFineVerified" => "Xác minh thông báo phạt nguội",
        "TrafficFineResponsibilityResponded" => "Khách phản hồi trách nhiệm phạt nguội",
        "TrafficFinePaymentProofSubmitted" => "Khách nộp chứng từ thanh toán phạt nguội",
        "TrafficFineOwnerReceiptConfirmed" => "Chủ xe xác nhận đã nhận tiền hoàn",
        "TrafficFinePaymentVerified" => "Duyệt chứng từ thanh toán phạt nguội",
        "TrafficFinePaymentRejected" => "Từ chối chứng từ thanh toán phạt nguội",
        "TrafficFineRejected" => "Từ chối hồ sơ phạt nguội",
        "TrafficFineCaseRejected" => "Từ chối hồ sơ phạt nguội",
        "TrafficFineRejectionProposed" => "Nhân viên đề xuất từ chối hồ sơ phạt nguội",
        "TrafficFineRejectionAccepted" => "Chủ xe đồng ý từ chối hồ sơ phạt nguội",
        "TrafficFineRejectionDisputed" => "Chủ xe phản đối kết quả từ chối (chuyển Admin)",
        _ => value
    };

    public static IReadOnlyList<string> ExtractEvidenceUrls(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return Array.Empty<string>();
        var trimmed = value.Trim();
        if (trimmed.StartsWith('['))
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<List<string>>(trimmed);
                if (parsed is not null)
                    return parsed.Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == "https").Distinct().ToList();
            }
            catch (JsonException) { }
        }
        return value.Split(['\n', '\r', ','], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == "https")
            .Distinct()
            .ToList();
    }

    public static IReadOnlyList<string> CollectAllEmbeddableUrls(DisputeDetailResponse dispute)
    {
        var urls = new List<string>();
        urls.AddRange(ExtractEvidenceUrls(dispute.EvidenceUrls));
        foreach (var sub in dispute.EvidenceSubmissions)
            urls.AddRange(ExtractEvidenceUrls(sub.EvidenceUrls));
        if (dispute.TrafficFine is not null)
        {
            urls.AddRange(ExtractEvidenceUrls(dispute.TrafficFine.OwnerPaymentEvidenceUrls));
            foreach (var proof in dispute.TrafficFine.PaymentProofs)
                urls.AddRange(ExtractEvidenceUrls(proof.EvidenceUrls));
        }
        return urls.Distinct().ToList();
    }

    public byte[] Generate(DisputeDetailResponse dispute) => Generate(dispute, null);

    public byte[] Generate(DisputeDetailResponse dispute, IReadOnlyDictionary<string, byte[]>? embeddedImages)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var isTrafficFine = string.Equals(dispute.ReportType, "TrafficFine", StringComparison.OrdinalIgnoreCase) && dispute.TrafficFine is not null;
        var sectionNum = 1;

        return Document.Create(document => document.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(40);
            page.DefaultTextStyle(style => style.FontFamily("Lato").FontSize(10).LineHeight(1.45f).FontColor(Ink));

            page.Header().ShowOnce().PaddingBottom(12).Column(col =>
            {
                col.Item().AlignCenter().Text("CỘNG HÒA XÃ HỘI CHỦ NGHĨA VIỆT NAM").FontSize(11).Bold();
                col.Item().AlignCenter().Text("Độc lập - Tự do - Hạnh phúc").FontSize(10.5f).SemiBold();
                col.Item().PaddingTop(4).PaddingBottom(10).AlignCenter().Width(140).LineHorizontal(0.8f).LineColor(Ink);
                col.Item().AlignCenter().Text(isTrafficFine ? "BIÊN BẢN HỒ SƠ PHẠT NGUỘI" : "BIÊN BẢN HỒ SƠ TRANH CHẤP").FontSize(14).Bold();
                col.Item().PaddingTop(3).AlignCenter().Text($"Số hồ sơ: #{dispute.Id}  |  Mã đơn thuê: {dispute.BookingCode}  |  Trạng thái: {Status(dispute.Status)}").FontSize(9.5f).FontColor(Muted);
            });

            page.Content().PaddingTop(4).Column(column =>
            {
                column.Spacing(6);

                void Heading(string title) => column.Item().PaddingTop(10).BorderBottom(0.8f).BorderColor(Ink).PaddingBottom(3)
                    .Text($"{sectionNum++}. {title.ToUpper(Locale)}").FontSize(10.5f).Bold();

                void TextLine(string text) => column.Item().Text(text);

                void RenderImagesOrLinks(string? rawUrls, string label)
                {
                    var urls = ExtractEvidenceUrls(rawUrls);
                    if (urls.Count == 0) return;

                    var loaded = new List<byte[]>();
                    var fallback = new List<string>();
                    foreach (var url in urls)
                    {
                        if (embeddedImages is not null && embeddedImages.TryGetValue(url, out var bytes) && bytes.Length > 0)
                            loaded.Add(bytes);
                        else
                            fallback.Add(url);
                    }

                    if (loaded.Count > 0)
                    {
                        column.Item().PaddingTop(3).Text($"{label} ({loaded.Count} ảnh):").FontSize(9.5f).SemiBold();
                        for (var i = 0; i < loaded.Count; i += 3)
                        {
                            var slice = loaded.Skip(i).Take(3).ToList();
                            column.Item().Row(row =>
                            {
                                row.Spacing(6);
                                foreach (var imgBytes in slice)
                                {
                                    row.RelativeItem().Border(0.75f).BorderColor(Rule).Padding(3).Height(110).AlignCenter().AlignMiddle()
                                        .Image(imgBytes).FitArea();
                                }
                                for (var pad = slice.Count; pad < 3; pad++) row.RelativeItem();
                            });
                        }
                    }

                    foreach (var url in fallback)
                        column.Item().Hyperlink(url).Text($"Tệp đính kèm: {url}").FontSize(8.5f).FontColor(Muted).BreakAnywhere();
                }

                // 1. General info
                Heading("Thông tin hồ sơ");
                TextLine($"Loại vấn đề: {Problem(dispute.ReportType)}" + (string.IsNullOrWhiteSpace(dispute.PaymentScope) ? "" : $" ({dispute.PaymentScope})"));
                TextLine($"Khách thuê: {dispute.CustomerName}  |  Chủ xe: {dispute.OwnerName}");
                TextLine($"Người phụ trách: {(dispute.AdminManaged ? "Admin" : dispute.AssignedStaffName ?? "Chưa tiếp nhận")}");
                TextLine($"Thời gian mở hồ sơ: {Date(dispute.CreatedAt)}  |  Cập nhật gần nhất: {Date(dispute.UpdatedAt)}");
                column.Item().Border(0.75f).BorderColor(Rule).Padding(8).Text($"Nội dung sự cố: {dispute.Description}");
                RenderImagesOrLinks(dispute.EvidenceUrls, "Ảnh bằng chứng ban đầu");

                // 2. TrafficFine OR Standard Dispute Resolution
                if (isTrafficFine)
                {
                    var tf = dispute.TrafficFine!;
                    Heading("Chi tiết phạt nguội và chứng từ thanh toán");
                    TextLine($"Trạng thái phạt nguội: {FineStatus(tf.Status)}");
                    TextLine($"Số thông báo: {tf.NoticeNumber}  |  Biển số: {tf.LicensePlate}");
                    TextLine($"Đơn vị phát hành: {tf.IssuingAuthority}");
                    TextLine($"Số tiền phạt: {Money(tf.Amount)}  |  Hạn nộp: {Date(tf.DueAt)}");
                    TextLine($"Thời điểm vi phạm: {Date(tf.ViolationAt)}  |  Đối chiếu lịch thuê: {(tf.MatchesRentalPeriod ? "Khớp khung giờ thuê" : "Ngoài khung giờ thuê")}");
                    TextLine($"Hình thức xử lý: {(tf.PaymentMode == "ReimburseOwner" ? "Khách hoàn trả khoản chủ xe đã nộp phạt" : "Khách tự nộp phạt cho cơ quan xử lý")}");
                    if (!string.IsNullOrWhiteSpace(tf.VerificationNote)) TextLine($"Ghi chú xác minh: {tf.VerificationNote}");
                    if (!string.IsNullOrWhiteSpace(tf.CustomerResponse)) TextLine($"Phản hồi của khách thuê: {tf.CustomerResponse}");
                    if (!string.IsNullOrWhiteSpace(tf.RejectionReason)) TextLine($"Lý do từ chối hồ sơ: {tf.RejectionReason}");
                    if (tf.OwnerPaidAt.HasValue) TextLine($"Thời điểm chủ xe đã nộp phạt: {Date(tf.OwnerPaidAt.Value)}");
                    RenderImagesOrLinks(tf.OwnerPaymentEvidenceUrls, "Biên lai chủ xe đã nộp");

                    if (tf.PaymentProofs.Count > 0)
                    {
                        column.Item().PaddingTop(4).Text("Chứng từ thanh toán của khách thuê:").SemiBold();
                        foreach (var proof in tf.PaymentProofs.OrderBy(p => p.PaidAt))
                        {
                            column.Item().Border(0.75f).BorderColor(Rule).Padding(7).Column(pCol =>
                            {
                                pCol.Spacing(2);
                                pCol.Item().Text($"Mã giao dịch: {proof.TransactionReference}  |  Số tiền: {Money(proof.Amount)}  |  Trạng thái: {ProofStatus(proof.Status)}").SemiBold();
                                pCol.Item().Text($"Thời gian nộp: {Date(proof.PaidAt)}" + (proof.OwnerReceiptConfirmedAt.HasValue ? $"  |  Chủ xe xác nhận nhận tiền: {Date(proof.OwnerReceiptConfirmedAt.Value)}" : "")).FontSize(9).FontColor(Muted);
                                if (!string.IsNullOrWhiteSpace(proof.Note)) pCol.Item().Text($"Ghi chú: {proof.Note}").FontSize(9);
                                if (!string.IsNullOrWhiteSpace(proof.ReviewNote)) pCol.Item().Text($"Ghi chú duyệt: {proof.ReviewNote}").FontSize(9);
                            });
                            RenderImagesOrLinks(proof.EvidenceUrls, $"Ảnh chứng từ {proof.TransactionReference}");
                        }
                    }
                    if (dispute.ContactAuthoritiesIfUnresolved)
                    {
                        column.Item().Border(0.8f).BorderColor(Ink).Padding(8).Column(warn =>
                        {
                            warn.Item().Text("Lưu ý xử lý với cơ quan chức năng:").SemiBold();
                            warn.Item().Text("Trường hợp hai bên không đạt thỏa thuận hoặc không thực hiện nghĩa vụ, hệ thống MoveVN hỗ trợ đóng gói đầy đủ hồ sơ liên quan (hợp đồng điện tử, biên bản nhận–trả xe, hình ảnh bằng chứng và lịch sử đối soát) để gửi lên cơ quan chức năng có thẩm quyền xử lý theo quy định pháp luật.").FontSize(9);
                        });
                    }
                }
                else
                {
                    Heading("Phương án xử lý và xác nhận hai bên");
                    TextLine(dispute.Resolution ?? "Chưa ghi nhận phương án xử lý.");
                    if (dispute.DecisionIssuedAt.HasValue) TextLine($"Ngày ban hành phương án: {Date(dispute.DecisionIssuedAt.Value)}");
                    if (dispute.CompensationDirection != "NoCompensation")
                    {
                        TextLine(dispute.CompensationDirection == "CustomerPaysOwner"
                            ? "Hướng bồi thường: Khách thuê thanh toán trực tiếp cho chủ xe"
                            : "Hướng bồi thường: Chủ xe thanh toán / hoàn trực tiếp cho khách thuê");
                        TextLine($"Số tiền chuyển tham khảo: {Money(dispute.FinalCompensationAmount ?? dispute.CompensationAmount)}");
                        if (dispute.CompensationTotalAmount.HasValue)
                            TextLine($"Tổng chi phí: {Money(dispute.CompensationTotalAmount)}  |  Khách thuê chịu {dispute.CustomerResponsibilityPercent}%  |  Chủ xe chịu {dispute.OwnerResponsibilityPercent}%");
                    }
                    else
                    {
                        TextLine("Không phát sinh bồi thường theo phương án hiện tại.");
                    }
                    if (!string.IsNullOrWhiteSpace(dispute.PaymentAdjustmentNote)) TextLine($"Ghi chú thanh toán: {dispute.PaymentAdjustmentNote}");
                    TextLine($"Xác nhận phương án: Khách thuê ({(dispute.CustomerAccepted ? "Đã đồng ý" : "Chưa đồng ý")})  |  Chủ xe ({(dispute.OwnerAccepted ? "Đã đồng ý" : "Chưa đồng ý")})");
                    if (dispute.Status == "AwaitingExternalSettlement" || dispute.CustomerExternalConfirmed || dispute.OwnerExternalConfirmed)
                        TextLine($"Quyết toán ngoài: {Money(dispute.ExternalSettlementAmount)}  |  Khách xác nhận: {(dispute.CustomerExternalConfirmed ? "Đã xác nhận" : "Chưa")}  |  Chủ xe xác nhận: {(dispute.OwnerExternalConfirmed ? "Đã xác nhận" : "Chưa")}");

                    if (dispute.ContactAuthoritiesIfUnresolved)
                    {
                        column.Item().Border(0.8f).BorderColor(Ink).Padding(8).Column(warn =>
                        {
                            warn.Item().Text("Lưu ý xử lý với cơ quan chức năng:").SemiBold();
                            warn.Item().Text("Trường hợp hai bên không đạt thỏa thuận hoặc không thực hiện nghĩa vụ, hệ thống MoveVN hỗ trợ đóng gói đầy đủ hồ sơ liên quan (hợp đồng điện tử, biên bản nhận–trả xe, hình ảnh bằng chứng và lịch sử đối soát) để gửi lên cơ quan chức năng có thẩm quyền xử lý theo quy định pháp luật.").FontSize(9);
                        });
                    }
                    else
                    {
                        column.Item().Text("Phương án và số tiền chỉ để hai bên tham khảo, tự thỏa thuận và thanh toán trực tiếp ngoài nền tảng.").FontSize(9).FontColor(Muted);
                    }
                }

                // 3. Additional Evidence Rounds
                if (dispute.EvidenceSubmissions.Count > 0)
                {
                    Heading($"Bằng chứng bổ sung từ các bên ({dispute.EvidenceSubmissions.Count} lượt)");
                    var idx = 1;
                    foreach (var submission in dispute.EvidenceSubmissions.OrderBy(item => item.CreatedAt))
                    {
                        var roleVi = submission.SubmittedRole == "Customer" ? "Khách thuê" : submission.SubmittedRole == "Owner" ? "Chủ xe" : submission.SubmittedRole;
                        column.Item().PaddingTop(3).Text($"Lượt #{idx++} — {submission.SubmittedByName} ({roleVi}) — {Date(submission.CreatedAt)}").SemiBold();
                        TextLine(submission.Message);
                        RenderImagesOrLinks(submission.EvidenceUrls, "Ảnh bổ sung");
                    }
                }

                if (dispute.EvidenceRequestedAt.HasValue && dispute.Status == "NeedMoreEvidence")
                {
                    Heading("Yêu cầu bổ sung bằng chứng đang chờ");
                    TextLine(dispute.EvidenceRequestMessage ?? "Chưa có nội dung yêu cầu.");
                    TextLine($"Ngày yêu cầu: {Date(dispute.EvidenceRequestedAt.Value)}");
                }

                // 4. Concise Inspection Summary
                Heading("Tóm tắt biên bản nhận / trả xe");
                if (dispute.InspectionReports.Count == 0)
                {
                    TextLine("Chưa có biên bản bàn giao / nhận lại xe đính kèm.");
                }
                else
                {
                    foreach (var report in dispute.InspectionReports
                        .GroupBy(r => r.Type)
                        .Select(g => g.OrderByDescending(r => r.Version).ThenByDescending(r => r.CreatedAt).First())
                        .OrderBy(r => r.Type == "CheckIn" ? 0 : 1))
                    {
                        column.Item().Border(0.75f).BorderColor(Rule).Padding(7).Column(repCol =>
                        {
                            repCol.Spacing(2);
                            repCol.Item().Text($"{(report.Type == "CheckIn" ? "Biên bản nhận xe (Check-in)" : "Biên bản trả xe (Check-out)")} — {report.Images.Count} ảnh đính kèm").SemiBold();
                            repCol.Item().Text($"Ngày lập: {Date(report.CreatedAt)}  |  {(report.IsCustomerConfirmed ? "Khách đã xác nhận" : "Khách chưa xác nhận")}").FontSize(9).FontColor(Muted);
                            repCol.Item().Text($"Số km: {report.OdometerKm?.ToString("N0", Locale) ?? "Chưa ghi nhận"} km  |  Nhiên liệu / pin: {report.FuelLevel ?? "Chưa ghi nhận"}").FontSize(9);
                            repCol.Item().Text(report.DamageNoted ? $"Hư hỏng ghi nhận: {report.DamageDescription ?? "Có ghi nhận"}" : "Không ghi nhận hư hỏng.").FontSize(9);
                            if (report.Type == "CheckOut")
                            {
                                repCol.Item().Text($"Phí trả trễ: {Money(report.LateReturnFee)}  |  Phí vượt km: {Money(report.ExcessMileageFee)}").FontSize(9);
                                foreach (var fee in report.AdditionalSurcharges)
                                    repCol.Item().Text($"Phụ phí {fee.Name}: {Money(fee.Amount)} {fee.Note}").FontSize(9);
                            }
                        });
                    }
                }

                // 5. Audit Logs
                Heading("Lịch sử xử lý");
                foreach (var log in dispute.AuditLogs.OrderBy(item => item.CreatedAt))
                {
                    column.Item().PaddingTop(2).Text($"{Date(log.CreatedAt)}  |  {log.ActorName}  |  {Action(log.Action)}").SemiBold().FontSize(9.5f);
                    var detail = AuditDetail(log.NewValue);
                    if (!string.IsNullOrWhiteSpace(detail)) column.Item().Text(detail).FontSize(9).FontColor(Muted);
                }
                if (!string.IsNullOrWhiteSpace(dispute.AdminCloseReason))
                    TextLine($"Lý do Admin đóng hồ sơ: {dispute.AdminCloseReason}");
            });

            page.Footer().PaddingTop(10).AlignCenter().Text(text =>
            {
                text.Span("Trang ").FontSize(8.5f).FontColor(Muted);
                text.CurrentPageNumber().FontSize(8.5f).FontColor(Muted);
                text.Span(" / ").FontSize(8.5f).FontColor(Muted);
                text.TotalPages().FontSize(8.5f).FontColor(Muted);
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
                    || property.Name.Equals("evidenceRequestMessage", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("note", StringComparison.OrdinalIgnoreCase)
                    || property.Name.Equals("reason", StringComparison.OrdinalIgnoreCase))
                .Select(property => property.Value.ToString()));
        }
        catch (JsonException) { return value; }
    }
}
