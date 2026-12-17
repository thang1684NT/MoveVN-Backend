using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

/// <summary>Connects conversational proposals to the existing booking workflow. Never confirms a booking.</summary>
public sealed class AssistantBookingFlowService(IAssistantDraftService drafts)
{
    // Browsing another page, sort order or model leaves the current quote intact.
    // Selection, rental evidence and blocked fields are checked separately by the processor.
    internal static string QuoteFilters(ConversationState state) => JsonSerializer.Serialize(
        state.ActiveFilters.Where(pair => pair.Key is not ("page" or "sortBy" or "keyword")));

    internal static AssistantAnswer? RecoverPlan(string stage, string code, DraftResponse? draft, string locale, DateTime nowUtc,
        ConversationState? state = null)
    {
        if (stage != "Plan" || state?.ActiveBookingId != null) return null;
        // Rental details may be collected before a persisted draft exists.
        var collecting = draft == null && state?.BookingProgress is { VehicleId: > 0 } trip
            && trip.VehicleId == state.SelectedVehicle?.Id
            && trip.Evidence.Values.Any(proof => proof is { Confirmation: "Confirmed", Origin: "user_provided" or "CustomerForm" });
        if (!collecting && (draft is not { BookingId: null, Status: "Collecting" or "ReadyToQuote" or "AwaitingConfirm" }
            || draft.ExpiresAt <= nowUtc)) return null;
        if (code is "AI_UNAVAILABLE" or "AI_TOOLS_UNSUPPORTED")
            return new(locale == "en"
                ? "The assistant is temporarily unavailable. I couldn't process this request. Please try again in a moment."
                : "Trợ lý đang tạm gián đoạn. Mình chưa xử lý được yêu cầu này. Bạn thử lại sau ít phút nhé.",
                [], [], []) { Outcome = "clarification", PolicyVerified = true };
        if (code is not ("AI_INVALID_RESPONSE" or "AI_CALL_BUDGET_EXCEEDED")) return null;
        return new(locale == "en"
            ? "I couldn't tell which change you want. Would you like to continue with the selected vehicle, edit the trip, or search for another model?"
            : "Mình chưa hiểu rõ yêu cầu. Bạn muốn tiếp tục với xe đang chọn, sửa thông tin thuê hay tìm dòng xe khác?",
            [], [], []) { Outcome = "clarification", PolicyVerified = true };
    }

    public Task<AssistantAnswer> ContinueAsync(AssistantAnswer answer, ConversationState state,
        Guid conversationId, long userId, CancellationToken ct) =>
        ContinueCoreAsync(answer, state, conversationId, userId, ct, null);

    // Only used after AssistantAddressContinuation matched the saved customer form to the last card.
    internal Task<AssistantAnswer> ContinueAddressAsync(DraftResponse draft, ConversationState state,
        Guid conversationId, long userId, CancellationToken ct) =>
        ContinueCoreAsync(new(AssistantLanguage.Pick("Vui lòng kiểm tra lại thông tin thuê xe.",
            "Please review the rental details."), [], [], []) { Outcome = "clarification" },
            state, conversationId, userId, ct, draft);

    private async Task<AssistantAnswer> ContinueCoreAsync(AssistantAnswer answer, ConversationState state,
        Guid conversationId, long userId, CancellationToken ct, DraftResponse? confirmedAddressDraft)
    {
        var progress = state.BookingProgress;
        if (progress == null || progress.Issue != null || state.Memory.BlockedFields.Count > 0
            || AssistantBookingContinuation.PendingField(progress) != "ready"
            || answer.Blocks.Any(block => block.Type == "confirmCard")) return answer;
        var summary = AssistantBookingContinuation.Summary(progress,
            state.SelectedVehicle?.Name ?? AssistantLanguage.Pick("Xe đã chọn", "Selected vehicle"), AssistantLanguage.Current);
        AssistantAnswer Say(string vi, string en, string reason) => answer with {
            Content = (answer.Sources.Count == 0 ? "" : answer.Content + "\n\n") + summary + "\n\n" + AssistantLanguage.Pick(vi, en),
            // With no policy sources the entire prose is replaced by application-owned
            // workflow copy and accepted customer slots. "Check delivery fees" makes no
            // policy claim and must not be rejected for containing the word "fees".
            // Mixed policy answers retain their existing verification boundary.
            PolicyVerified = answer.Sources.Count == 0 || answer.PolicyVerified,
            VerificationDigest = answer.Sources.Count == 0 ? null : answer.VerificationDigest,
            ReasonCode = reason, Outcome = "clarification", QuickReplies = [],
            RentalPeriod = AssistantBookingContinuation.ProgressPeriod(progress) };
        if (progress.PickupMode == null)
            return Say("Bạn tự đến nhận xe hay muốn giao xe?", "Will you collect the vehicle or request delivery?", "BOOKING_PICKUP_MODE_REQUIRED")
                with { QuickReplies = [AssistantLanguage.Pick("Tôi tự đến nhận xe", "I will collect it"), AssistantLanguage.Pick("Tôi muốn giao xe", "I need delivery")] };
        if (progress.PickupMode == "delivery" && string.IsNullOrWhiteSpace(progress.PickupAddress))
            return Say("Bạn muốn giao xe tới địa chỉ nào?", "What address should the vehicle be delivered to?", "BOOKING_ADDRESS_REQUIRED");
        try
        {
            var draft = confirmedAddressDraft;
            if (draft == null)
            {
                var patch = AssistantRentalUnderstanding.DraftPatch(state);
                if (patch == null) return answer;
                var existing = await drafts.GetAsync(conversationId, userId, ct);
                if (existing?.BookingId is { } bookingId)
                    return Say("Đơn thuê đã được tạo. Bạn mở đơn để xem trạng thái và bước tiếp theo nhé.",
                        "Your booking has been created. Open it for the current status and next step.", "BOOKING_ALREADY_CREATED")
                        with { Actions = [new("OpenBooking", bookingId.ToString())] };
                draft = await drafts.PatchAsync(conversationId, userId, existing?.Version ?? 0, patch.Value, ct);
            }
            var field = progress.PickupMode == "delivery" && (!progress.PickupLatitude.HasValue || !progress.PickupLongitude.HasValue) ? "pickup"
                : !string.IsNullOrWhiteSpace(progress.ReturnAddress) && (!progress.ReturnLatitude.HasValue || !progress.ReturnLongitude.HasValue) ? "return" : null;
            if (field != null)
            {
                var address = field == "pickup" ? progress.PickupAddress : progress.ReturnAddress;
                return Say("Bạn chọn đúng vị trí từ các gợi ý bên dưới rồi xác nhận để mình kiểm tra phí giao và báo giá nhé.",
                    "Choose the correct address suggestion below and confirm the location to check delivery fees and prepare your quote.", "BOOKING_LOCATION_REQUIRED")
                    with { Blocks = [new("addressCard", JsonSerializer.SerializeToElement(new { draft.DraftId, draft.Version, vehicleId = progress.VehicleId, field, query = address }, AgentJson.Options))] };
            }
            draft = await drafts.PrepareAsync(conversationId, userId, draft.Version, ct);
            return Say("Mình đã kiểm tra lịch trống, điều kiện đặt xe và lấy báo giá hiện tại. Bạn kiểm tra xe, lịch thuê, địa chỉ và các khoản tiền bên dưới rồi bấm xác nhận nhé.",
                "Availability, booking requirements and the current quote have been checked. Review the vehicle, dates, locations and amounts below, then press confirm.", "BOOKING_READY")
                with { Blocks = [new("confirmCard", JsonSerializer.SerializeToElement(draft, AgentJson.Options))], Outcome = "answered" };
        }
        catch (ValidationException error)
        {
            return Say("Chưa thể chuẩn bị đơn: " + string.Join(" ", error.Errors.Take(2)),
                "Booking validation is incomplete. Review the requirements in Quick booking or change the rental details.", "BOOKING_VALIDATION_REQUIRED");
        }
        catch (AppException)
        {
            return Say("Chưa thể hoàn tất kiểm tra đặt xe. Bạn có thể thử lại hoặc mở Đặt xe nhanh để xem điều kiện cần xử lý.",
                "Booking validation could not be completed. Try again or open Quick booking to review the requirements.", "BOOKING_VALIDATION_REQUIRED");
        }
    }
}
