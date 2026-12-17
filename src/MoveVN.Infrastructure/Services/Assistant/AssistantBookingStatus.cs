using System.Text.Json;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Next steps come from an authenticated booking lookup, never a customer's payment claim.</summary>
public static class AssistantBookingStatus
{
    public static AssistantAnswer? Render(AssistantToolResult fact, string locale)
    {
        if (fact.Name != "bookings.detail" || fact.Data.ValueKind != JsonValueKind.Object || AssistantEvidenceGuard.LookupUnavailable(fact)) return null;
        var data = fact.Data;
        if (!data.TryGetProperty("id", out var id) || !id.TryGetInt64(out var bookingId) || bookingId <= 0
            || !data.TryGetProperty("status", out var status) || status.ValueKind != JsonValueKind.String) return null;
        var en = locale == "en";
        var next = status.GetString() switch {
            "Pending" => en ? "Your request is awaiting the owner's approval. Open the booking to follow its progress." : "Yêu cầu thuê đang chờ chủ xe duyệt. Bạn mở đơn để theo dõi nhé.",
            "Approved" => en ? "The owner has approved your request. Open the booking and pay the deposit before its displayed deadline." : "Chủ xe đã duyệt yêu cầu. Bạn mở đơn và thanh toán đặt cọc trước thời hạn hiển thị.",
            "DepositPaid" or "Confirmed" => en ? "The booking is at the deposit-paid stage. Check both contract signatures, then open the booking for the handover report at pickup." : "Đơn đang ở bước đã đặt cọc. Bạn kiểm tra chữ ký hai bên trong hợp đồng, rồi xem và xác nhận biên bản nhận xe khi được phép bàn giao.",
            "InProgress" => en ? "The vehicle handover has been confirmed and the rental is in progress. The booking shows the agreed return time and support options." : "Hệ thống đã ghi nhận nhận xe, chuyến thuê đang diễn ra. Bạn xem thời gian trả xe và các mục hỗ trợ trong đơn.",
            "Returning" or "Returned" => en ? "The rental is in the return process. Open the booking for the inspection report, charges and required confirmations." : "Đơn đang trong quá trình trả xe. Bạn mở đơn để xem biên bản, các khoản đối soát và bước xác nhận tiếp theo.",
            "Completed" => en ? "The rental has been completed. Open the booking to review its details." : "Chuyến thuê đã hoàn tất. Bạn có thể mở đơn để xem lại thông tin.",
            "Cancelled" or "Rejected" => en ? "This booking has been cancelled or rejected. Open it for the recorded reason and any refund information." : "Đơn đã bị hủy hoặc từ chối. Bạn mở đơn để xem lý do và thông tin hoàn tiền nếu có.",
            _ => en ? "Open the booking for its current status and available actions." : "Bạn mở đơn để xem trạng thái hiện tại và các thao tác được phép." };
        var code = data.TryGetProperty("bookingCode", out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : bookingId.ToString();
        return new((en ? "Booking " : "Đơn ") + code + ": " + next, [], [fact], [new("OpenBooking", bookingId.ToString())]) {
            Outcome = "answered", ReasonCode = "BOOKING_STATUS", BusinessEvidence = [fact], PolicyVerified = true };
    }
}
