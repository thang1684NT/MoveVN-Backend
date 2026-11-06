using System.Text.Json;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantBusinessNarrativeGuard
{
    public static AssistantAnswer Apply(AssistantAnswer answer, IReadOnlyList<AssistantToolResult>? facts = null)
    {
        facts ??= answer.Cards;
        if (answer.Sources.Count == 0 && facts.Count > 0 && facts.All(AssistantEvidenceGuard.LookupUnavailable))
            return answer with { Content = "Mình đang bị gián đoạn khi tra cứu nên chưa thể kết luận kết quả. Bạn thử lại sau một chút hoặc nhờ nhân viên hỗ trợ nhé; yêu cầu của bạn vẫn còn trong cuộc trò chuyện.", Outcome = "partial" };
        var text = AssistantInputPolicy.Fold(answer.Content);
        if (facts.Any(x => x.Name == "vehicles.search" && AssistantEvidenceGuard.LookupUnavailable(x))
            && Regex.IsMatch(text, @"\b(?:khong|chua)\s+(?:tim\s+thay|co|con)\s+(?:(?:bat\s+ky|chiec|mot\s+chiec)\s+)?xe\b|\bhet\s+xe\b", RegexOptions.None, TimeSpan.FromMilliseconds(100)))
            return answer with { Content = "Phần tìm xe đang bị gián đoạn nên mình chưa thể kết luận xe còn hay hết. Bạn có thể xem nguồn thông tin đã tra được bên dưới hoặc nhờ nhân viên hỗ trợ nhé.", Outcome = "partial" };
        var claimsPaid = Asserts(text, "thanh toan thanh cong", "da thanh toan", "payment successful", "payment confirmed", "payment has been confirmed", "payment is successful", "paid successfully");
        var payment = facts.Where(x => x.Name == "payments.status").Select(x => x.Data).ToList();
        if (claimsPaid && !(payment.Count > 0 && payment.All(ConfirmedPayment)))
            return answer with { Content = "Hệ thống chưa xác nhận thanh toán thành công. Bạn có thể kiểm tra trạng thái trong đơn thuê.", Outcome = "partial" };
        var claimsBooking = Asserts(text, "da dat xe", "dat xe thanh cong", "booking confirmed", "booking successful");
        var details = facts.Where(x => x.Name == "bookings.detail").ToArray();
        var proposal = facts.Any(x => x.Name.StartsWith("booking.draft.", StringComparison.Ordinal) || x.Name == "booking.cancel.propose");
        if (claimsBooking && (proposal || details.Length == 0 || !details.All(x => ContainsStatus(x.Data, "Confirmed", "DepositPaid", "InProgress", "Completed"))))
            return answer with { Content = "Mình đã chuẩn bị thông tin để bạn kiểm tra. Yêu cầu đặt xe chỉ được gửi sau khi bạn bấm xác nhận.", Outcome = "partial" };
        var claimsCancelled = Asserts(text, "da huy don", "huy don thanh cong", "da huy chuyen", "booking cancelled", "booking canceled", "cancellation successful");
        if (claimsCancelled && (proposal || details.Length == 0 || !details.All(x => ContainsStatus(x.Data, "Cancelled"))))
            return answer with { Content = "Mình chưa xác nhận đơn đã hủy. Bạn cần kiểm tra đề nghị hủy và bấm xác nhận trước khi hệ thống thực hiện.", Outcome = "partial" };
        if (AssistantSpecificationGuard.Unsupported(answer.Content, facts))
            return answer with { Content = "Mình chưa có thông số đã xác thực cho phần bạn hỏi trong dữ liệu xe hiện tại. Bạn có thể xem thông tin bên dưới hoặc nhờ nhân viên kiểm tra giúp nhé.", Outcome = "partial" };
        return answer;
    }
    private static bool ConfirmedPayment(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) return false;
        // Only the current DTO may authorize success. Historical nested attempts,
        // unrelated items and prose must never provide payment evidence.
        if (value.TryGetProperty("isConfirmed", out var confirmed)) return confirmed.ValueKind == JsonValueKind.True;
        if (!value.TryGetProperty("status", out var status)) return false;
        return status.ValueKind == JsonValueKind.String ? status.GetString() is "Paid" or "Confirmed"
            : status.ValueKind == JsonValueKind.Object && status.TryGetProperty("isConfirmed", out confirmed) && confirmed.ValueKind == JsonValueKind.True;
    }
    private static bool ContainsStatus(JsonElement value, params string[] statuses)
    {
        return value.ValueKind == JsonValueKind.Object && value.TryGetProperty("status", out var status)
            && status.ValueKind == JsonValueKind.String && statuses.Contains(status.GetString());
    }

    private static bool Asserts(string text, params string[] claims)
    {
        var timeout = TimeSpan.FromMilliseconds(100);
        var pattern = @"\b(?:" + string.Join("|", claims.OrderByDescending(x => x.Length).Select(Regex.Escape)) + @")\b";
        foreach (var clause in Regex.Split(text, @"[,;.!?\n]|\b(?:nhung|tuy nhien|but|however)\b", RegexOptions.None, timeout))
        {
            foreach (Match match in Regex.Matches(clause, pattern, RegexOptions.None, timeout))
            {
                var prefix = clause[..match.Index];
                var suffix = clause[(match.Index + match.Length)..].Trim();
                // A direct question ending 'chưa?' is not an assertion. A
                // leading success statement followed by 'đúng không?' still is.
                if (Regex.IsMatch(suffix, @"^(?:thanh cong )?(?:chua|hay chua)$", RegexOptions.None, timeout)) continue;
                if (Regex.IsMatch(prefix, @"\b(?:neu|khi|if|when|once|until|after)\b(?:\s+(?:ban|khach|hang|he|thong|da|is|has|you|the|payment)){0,6}\s*$", RegexOptions.None, timeout)) continue;
                var negative = Regex.IsMatch(prefix,
                    @"\b(?:chua|khong|not|never)\b(?:\s+(?:duoc|the|co|du|xac|nhan|ghi|thay|bao|chac|chan|ket|qua|thong|tin|rang|la|ve|viec|da|yet|been|confirmed)){0,8}\s*$",
                    RegexOptions.None, timeout);
                if (!negative) return true;
            }
        }
        return false;
    }
}
