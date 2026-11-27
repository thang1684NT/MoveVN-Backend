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
            return answer with { Content = "Mình đang bị gián đoạn khi tra cứu nên chưa thể kết luận kết quả. Bạn thử lại sau một chút hoặc nhờ nhân viên hỗ trợ nhé; yêu cầu của bạn vẫn còn trong cuộc trò chuyện.", Outcome = "partial", ReasonCode = "LOOKUP_UNAVAILABLE" };
        var text = AssistantInputPolicy.Fold(answer.Content);
        if (facts.Any(x => x.Name == "vehicles.search" && AssistantEvidenceGuard.LookupUnavailable(x))
            && (Regex.IsMatch(text, @"\b(?:khong|chua)\s+(?:tim\s+thay|co|con)\s+(?:(?:bat\s+ky|chiec|mot\s+chiec)\s+)?xe\b|\bhet\s+xe\b", RegexOptions.None, TimeSpan.FromMilliseconds(100))
                || Asserts(text, "no cars are available", "no cars available", "no matching cars found", "no cars found", "all cars are booked", "there are no cars", "no matching vehicles found")))
            return answer with { Content = "Phần tìm xe đang bị gián đoạn nên mình chưa thể kết luận xe còn hay hết. Bạn có thể xem nguồn thông tin đã tra được bên dưới hoặc nhờ nhân viên hỗ trợ nhé.", Outcome = "partial", ReasonCode = "AVAILABILITY_UNVERIFIED" };
        // A proposed check is not proof of availability. Strip only that scoped
        // object so independent claims elsewhere still require live evidence.
        var availabilityText = Regex.Replace(text, @"\b(?:de |se |co the )?kiem tra\s+(?:xem\s+|lieu\s+)?(?:xe\s+)?(?:con trong|co san)(?:\s+khong)?\b", "", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        availabilityText = Regex.Replace(availabilityText, @"\bcheck\s+(?:whether|if|which)\s+(?:(?:the|a|this|that|these|your)\s+)?(?:cars?|vehicles?)\s+(?:(?:is|are|still)\s+)?available\b", "", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (Asserts(availabilityText, "available", "in stock", "free on those dates", "ready to rent", "con xe", "con trong", "san xe", "co san")
            && !facts.Any(PositiveAvailability))
            return answer with { Content = "Lịch trống chưa được xác minh cho xe này. Bạn cho mình biết ngày và giờ nhận/trả để kiểm tra chính xác nhé?", Outcome = "partial", ReasonCode = "AVAILABILITY_UNVERIFIED" };
        var claimsPaid = Asserts(text, "thanh toan thanh cong", "da thanh toan", "payment successful", "payment confirmed", "payment has been confirmed", "payment is confirmed", "payment was confirmed", "payment is successful", "paid successfully", "payment succeeded", "payment completed", "payment is complete", "payment has completed");
        var payment = facts.Where(x => x.Name == "payments.status").Select(x => x.Data).ToList();
        if (claimsPaid && !(payment.Count > 0 && payment.All(ConfirmedPayment)))
            return answer with { Content = "Hệ thống chưa xác nhận thanh toán thành công. Bạn có thể kiểm tra trạng thái trong đơn thuê.", Outcome = "partial", ReasonCode = "PAYMENT_UNCONFIRMED" };
        var claimsBooking = Asserts(text, "da dat xe", "dat xe thanh cong", "booking confirmed", "booking successful", "booking is confirmed", "booking was confirmed", "booking has been confirmed");
        var details = facts.Where(x => x.Name == "bookings.detail").ToArray();
        var proposal = facts.Any(x => x.Name.StartsWith("booking.draft.", StringComparison.Ordinal) || x.Name == "booking.cancel.propose");
        if (claimsBooking && (proposal || details.Length == 0 || !details.All(x => ContainsStatus(x.Data, "Confirmed", "DepositPaid", "InProgress", "Completed"))))
            return answer with { Content = "Mình đã chuẩn bị thông tin để bạn kiểm tra. Yêu cầu đặt xe chỉ được gửi sau khi bạn bấm xác nhận.", Outcome = "partial", ReasonCode = "BOOKING_UNCONFIRMED" };
        var claimsCancelled = Asserts(text, "da huy don", "huy don thanh cong", "da huy chuyen", "booking cancelled", "booking canceled", "cancellation successful", "booking is cancelled", "booking is canceled", "booking has been cancelled", "booking has been canceled");
        if (claimsCancelled && (proposal || details.Length == 0 || !details.All(x => ContainsStatus(x.Data, "Cancelled"))))
            return answer with { Content = "Mình chưa xác nhận đơn đã hủy. Bạn cần kiểm tra đề nghị hủy và bấm xác nhận trước khi hệ thống thực hiện.", Outcome = "partial", ReasonCode = "CANCELLATION_UNCONFIRMED" };
        if (Asserts(text, "rental has been extended", "booking has been extended", "rental was extended", "booking was extended", "booking has been updated", "booking was updated", "da gia han", "da cap nhat don", "da doi ngay tra"))
            return answer with { Content = "Mình đã ghi nhận thời gian để bạn xem lại. Đây là thay đổi tìm kiếm hoặc đề nghị; mình chưa xác nhận đơn thuê đã được cập nhật.", Outcome = "partial", ReasonCode = "BOOKING_CHANGE_UNCONFIRMED" };
        if (AssistantPriceGuard.Unsupported(answer.Content, facts))
            return answer with { Content = "Mình chưa xác minh được mức giá này từ dữ liệu hiện tại. Bạn xem giá trên thẻ xe hoặc để mình kiểm tra báo giá theo ngày thuê nhé.", Outcome = "partial", ReasonCode = "PRICE_UNVERIFIED" };
        if (AssistantSpecificationGuard.Unsupported(answer.Content, facts))
            return answer with { Content = "Mình chưa có thông số đã xác thực cho phần bạn hỏi trong dữ liệu xe hiện tại. Bạn có thể xem thông tin bên dưới hoặc nhờ nhân viên kiểm tra giúp nhé.", Outcome = "partial", ReasonCode = "SPECIFICATION_UNVERIFIED" };
        return answer;
    }
    private static bool PositiveAvailability(AssistantToolResult fact)
    {
        if (fact.Data.ValueKind != JsonValueKind.Object || AssistantEvidenceGuard.LookupUnavailable(fact)) return false;
        if (fact.Name == "vehicles.availability") return fact.Data.TryGetProperty("available", out var available) && available.ValueKind == JsonValueKind.True;
        return fact.Name == "vehicles.search" && fact.Data.TryGetProperty("availabilityChecked", out var checkedValue) && checkedValue.ValueKind == JsonValueKind.True
            && fact.Data.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array && items.GetArrayLength() > 0;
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
