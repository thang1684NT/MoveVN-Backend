using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

using MoveVN.Application.Modules.Vehicles.Services;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class BookingDraftService(AppDbContext db, AssistantDocumentSession documents, IDynamicPricingService pricing, IPromotionService promotions,
    IBookingRepository bookingRepository, IBookingService bookings, IPaymentService payments,
    IConfiguration configuration, IAssistantEvents? events = null, AssistantBusinessMutationStore? mutations = null,
    BookingPreflightService? preflight = null, ISystemConfigService? systemConfigs = null) : IAssistantDraftService
{
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string QuoteHash(AssistantQuote q) => Hash(JsonSerializer.Serialize(new {
        q.VehicleId, q.StartAt, q.EndAt, q.Rental, q.RentalDiscount, q.PromotionDiscount, q.Total, q.Deposit,
        q.SecurityDeposit, q.DeliveryFee, q.DeliveryDistanceKm, q.TermsFingerprint }, AgentJson.Options));

    public async Task<DraftResponse?> GetAsync(Guid conversationId, long userId, CancellationToken ct)
    {
        await OwnerAsync(conversationId, userId, ct);
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct);
        if (draft == null) return null;
        var response = Map(draft);
        return draft.ExpiresAt <= DateTime.UtcNow && draft.Status is not ("Paid" or "PaymentPending")
            ? response with { Status = "Expired", ConfirmToken = null } : response;
    }

    public async Task InvalidateForStateChangeAsync(Guid conversationId, long userId, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
        if (conversation.UserId != userId) throw new AppException(ErrorCode.NOT_FOUND);
        var draft = await documents.FindAsync<AssistantBookingDraft>(d => d.ConversationId == conversationId, ct);
        if (draft == null || draft.BookingId.HasValue) return;
        // Read-only owner/provider conversations have no customer draft to invalidate.
        // Existing drafts still require the complete customer/turn mutation guard.
        await CustomerAsync(conversation, userId, ct);
        await documents.AssertTurnAsync(conversationId, userId, ct);
        documents.Track(draft);
        if (AssistantTurnExecution.Current is { StateContext: ConversationState state } turn)
        {
            var slots = ReadSlots(draft);
            AssistantRentalUnderstanding.SynchronizeExistingDraft(slots, state, turn.MessageId);
            draft.SlotsJson = JsonSerializer.Serialize(slots, AgentJson.Options);
        }
        draft.PreviousTotal = ReadQuote(draft)?.Total ?? draft.PreviousTotal;
        draft.QuoteJson = null;
        draft.Status = "Collecting";
        draft.Version++;
        draft.UpdatedAt = DateTime.UtcNow;
        await tx.CommitAsync(ct);
        AssistantTurnExecution.Current?.AdvanceDraftVersion(draft.Version);
    }

    public async Task<DraftResponse> PatchAsync(Guid conversationId, long userId, int? version, JsonElement patch, CancellationToken ct, Guid? operationId = null)
    {
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
        await CustomerAsync(conversation, userId, ct);
        await documents.AssertTurnAsync(conversationId, userId, ct);
        var payload = new { version, patch };
        var replay = mutations == null ? (Found: false, Result: (DraftResponse?)null)
            : await mutations.ReplayAsync<DraftResponse>(operationId, userId, conversationId, "draft.patch", payload, ct);
        if (replay.Found) return replay.Result!;
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct);
        if (draft != null) documents.Track(draft);
        if (version.HasValue && version.Value != (draft?.Version ?? 0)) throw Conflict();
        if (draft?.BookingId != null) throw Invalid("Đơn đã tạo; mở đơn hoặc gặp nhân viên để thay đổi.");
        if (draft == null)
        {
            var since = DateTime.UtcNow.AddHours(-1);
            if (await documents.CountAsync<AssistantBookingDraft>(x => x.UserId == userId && x.CreatedAt >= since, ct) >= 20) throw Conflict();
            draft = new() { ConversationId = conversationId, UserId = userId, Version = 0 };
            documents.Add(draft);
        }
        var slots = MergeSlots(draft.SlotsJson, patch);
        await ValidateAsync(slots, conversation, ct);
        SynchronizeCustomerFormDates(conversation, patch, slots);
        var previous = ReadQuote(draft);
        draft.SlotsJson = JsonSerializer.Serialize(slots, AgentJson.Options);
        draft.Version++;
        draft.UpdatedAt = DateTime.UtcNow;
        draft.ExpiresAt = DateTime.UtcNow.AddHours(24);
        draft.PreviousTotal = previous?.Total;
        draft.QuoteJson = null;
        draft.Status = Missing(slots).Count == 0 ? "ReadyToQuote" : "Collecting";
        string? token = null;
        if (previous != null && Missing(slots).Count == 0)
        {
            var quote = await QuoteAsync(slots, userId, ct);
            draft.QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options);
            draft.Status = "AwaitingConfirm";
            token = await NewTokenAsync(draft, quote, ct);
        }
        var response = Map(draft, token);
        mutations?.Complete(operationId, userId, conversationId, "draft.patch", payload, response);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        AssistantTurnExecution.Current?.AdvanceDraftVersion(draft.Version);
        await PublishAsync(userId, conversationId, ct);
        return response;
    }

    private static void SynchronizeCustomerFormDates(AssistantConversation conversation, JsonElement patch, DraftSlots slots)
    {
        // HTTP form edits are explicit customer input. Model-proposed patches retain the reducer's authority checks.
        if (AssistantTurnExecution.Current != null) return;
        var fields = new[] { (Key: "startAt", Value: slots.StartAt), (Key: "endAt", Value: slots.EndAt) }
            .Where(field => patch.TryGetProperty(field.Key, out _)).ToList();
        if (fields.Count == 0 && !new[] { "pickupMode", "vehicleId", "pickupAddress", "pickupLatitude", "pickupLongitude", "returnAddress", "returnLatitude", "returnLongitude", "promoCode" }.Any(key => patch.TryGetProperty(key, out _))) return;
        var state = JsonSerializer.Deserialize<ConversationState>(conversation.StateJson, AgentJson.Options) ?? new();
        var progress = AssistantRentalUnderstanding.Current(state);
        foreach (var field in fields)
        {
            if (field.Value.HasValue)
            {
                state.ActiveFilters[field.Key] = field.Value.Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);
                state.SlotEvidence[field.Key] = new("CustomerForm", "Confirmed", null, null, null, DateTime.UtcNow, "DateTime");
            }
            else
            {
                state.ActiveFilters.Remove(field.Key);
                state.SlotEvidence.Remove(field.Key);
            }
            state.InferredCandidates.Remove(field.Key);
            var local = field.Value?.ToOffset(TimeSpan.FromHours(7));
            var dateField = field.Key == "startAt" ? "pickupDate" : "returnDate";
            var timeField = field.Key == "startAt" ? "pickupTime" : "returnTime";
            if (field.Key == "startAt") { progress.PickupDate = local?.ToString("yyyy-MM-dd"); progress.PickupTime = local?.ToString("HH:mm"); }
            else { progress.ReturnDate = local?.ToString("yyyy-MM-dd"); progress.ReturnTime = local?.ToString("HH:mm"); }
            progress.Evidence[dateField] = progress.Evidence[timeField] = new("CustomerForm", "Confirmed", null, null, null, DateTime.UtcNow, "DateTime");
        }
        if (patch.TryGetProperty("pickupMode", out _))
        {
            progress.PickupMode = slots.PickupMode;
            progress.Evidence["pickupMode"] = new("CustomerForm", "Confirmed", null, null, null, DateTime.UtcNow);
        }
        state.BookingProgress = progress;
        if (new[] { "pickupAddress", "pickupLatitude", "pickupLongitude" }.Any(key => patch.TryGetProperty(key, out _)))
        {
            progress.PickupAddress = slots.PickupAddress; progress.PickupLatitude = slots.PickupLatitude; progress.PickupLongitude = slots.PickupLongitude;
            progress.Evidence["pickupAddress"] = new("CustomerForm", "Confirmed", null, null, null, DateTime.UtcNow);
        }
        if (new[] { "returnAddress", "returnLatitude", "returnLongitude" }.Any(key => patch.TryGetProperty(key, out _)))
        {
            progress.ReturnAddress = slots.ReturnAddress; progress.ReturnLatitude = slots.ReturnLatitude; progress.ReturnLongitude = slots.ReturnLongitude;
            progress.Evidence["returnAddress"] = new("CustomerForm", "Confirmed", null, null, null, DateTime.UtcNow);
        }
        if (patch.TryGetProperty("promoCode", out _))
        {
            progress.PromoCode = slots.PromoCode;
            progress.Evidence["promoCode"] = new("CustomerForm", "Confirmed", null, null, null, DateTime.UtcNow);
        }
        if (patch.TryGetProperty("vehicleId", out _))
        {
            progress.VehicleId = slots.VehicleId ?? 0;
            if (slots.VehicleId is { } vehicleId && state.ShownVehicles.FirstOrDefault(vehicle => vehicle.Id == vehicleId) is { Name: { Length: > 0 } name })
                AssistantVehicleSelection.Set(state, new(vehicleId, name));
            else { state.FocusVehicleId = slots.VehicleId; state.SelectedVehicle = null; }
        }
        progress.Issue = null;
        AssistantBookingContinuation.ValidateProgress(progress, DateTime.UtcNow);
        state.Memory.PendingQuestion = null;
        if (slots.StartAt.HasValue && slots.EndAt.HasValue) state.Memory.BlockedFields.RemoveAll(field => field.Field == "dates");
        conversation.StateJson = JsonSerializer.Serialize(state, AgentJson.Options);
        conversation.StateVersion++;
    }

    public async Task<DraftResponse> PrepareAsync(Guid conversationId, long userId, int? version, CancellationToken ct, Guid? operationId = null)
    {
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
        await CustomerAsync(conversation, userId, ct);
        await documents.AssertTurnAsync(conversationId, userId, ct);
        var payload = new { version };
        var replay = mutations == null ? (Found: false, Result: (DraftResponse?)null)
            : await mutations.ReplayAsync<DraftResponse>(operationId, userId, conversationId, "draft.prepare", payload, ct);
        if (replay.Found) return replay.Result!;
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct) ?? throw Conflict();
        documents.Track(draft);
        if (version.HasValue && version != draft.Version || draft.BookingId != null || draft.Status == "Discarded" || draft.ExpiresAt <= DateTime.UtcNow) throw Conflict();
        var slots = ReadSlots(draft);
        var missing = Missing(slots);
        if (missing.Count != 0) throw Invalid("Cần bổ sung trước khi báo giá: " + string.Join(", ", missing.Select(key => key switch {
            "startAt" => "ngày và giờ nhận xe", "endAt" => "ngày và giờ trả xe", "vehicleId" => "xe muốn thuê",
            "pickupMode" => "cách nhận xe", "pickupAddress" => "địa chỉ giao xe", "pickupCoordinates" => "chọn địa chỉ giao từ danh sách gợi ý",
            "returnCoordinates" => "chọn địa chỉ trả từ danh sách gợi ý", _ => key })) + ".");
        await BookingWriteGuard.LockVehicleAsync(db, slots.VehicleId!.Value, ct);
        await ValidateAsync(slots, conversation, ct);
        if (preflight != null) await preflight.ValidateAsync(slots.VehicleId!.Value, userId, ct, slots.EndAt?.UtcDateTime);
        var quote = await QuoteAsync(slots, userId, ct);
        draft.PreviousTotal = ReadQuote(draft)?.Total ?? draft.PreviousTotal;
        draft.QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options);
        draft.Version++;
        draft.Status = "AwaitingConfirm";
        var token = await NewTokenAsync(draft, quote, ct);
        var response = Map(draft, token);
        mutations?.Complete(operationId, userId, conversationId, "draft.prepare", payload, response);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        AssistantTurnExecution.Current?.AdvanceDraftVersion(draft.Version);
        await PublishAsync(userId, conversationId, ct);
        return response;
    }

    public async Task<DraftResponse?> DiscardAsync(Guid conversationId, long userId, CancellationToken ct, Guid? operationId = null)
    {
        await using var tx = await documents.BeginAsync(ct);
        await CustomerAsync(await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct), userId, ct);
        await documents.AssertTurnAsync(conversationId, userId, ct);
        var payload = new { discard = true };
        var replay = mutations == null ? (Found: false, Result: (DraftResponse?)null)
            : await mutations.ReplayAsync<DraftResponse>(operationId, userId, conversationId, "draft.discard", payload, ct);
        if (replay.Found) return replay.Result;
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct);
        if (draft != null)
        {
            documents.Track(draft);
            if (draft.BookingId != null) throw Invalid("Đơn đã tạo; dùng đề xuất hủy đơn.");
            draft.Version++;
            draft.Status = "Discarded";
            draft.QuoteJson = null;
            await db.SaveChangesAsync(ct);
        }
        var response = draft == null ? null : Map(draft);
        mutations?.Complete(operationId, userId, conversationId, "draft.discard", payload, response);
        await tx.CommitAsync(ct);
        if (draft != null) AssistantTurnExecution.Current?.AdvanceDraftVersion(draft.Version);
        await PublishAsync(userId, conversationId, ct);
        return response;
    }

    public async Task<AssistantQuote> QuoteFromDraftAsync(Guid conversationId, long userId, JsonElement arguments, CancellationToken ct)
    {
        var draft = await GetAsync(conversationId, userId, ct);
        // The model can propose dates/preferences, but only the customer's
        // stored address selection supplies coordinates. This is read-only.
        var slots = MergeSlots(draft == null ? "{}" : JsonSerializer.Serialize(draft.Slots, AgentJson.Options), arguments);
        return await QuoteAsync(slots, userId, ct);
    }

    public async Task<AssistantQuote> QuoteAsync(DraftSlots slots, long userId, CancellationToken ct)
    {
        if (slots.VehicleId is not > 0 || slots.StartAt == null || slots.EndAt == null || slots.EndAt <= slots.StartAt)
            throw Invalid("Báo giá cần xe, ngày nhận và ngày trả hợp lệ.");
        var vehicle = await db.Vehicles.PublicListings().AsNoTracking().SingleOrDefaultAsync(x => x.Id == slots.VehicleId, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        DeliveryQuote? delivery = null;
        if (slots.PickupMode == "delivery")
        {
            if (systemConfigs == null) throw Invalid("Chưa đọc được cấu hình giao xe. Vui lòng thử lại.");
            delivery = await DeliveryPricing.ResolveAsync(vehicle, slots.PickupLatitude, slots.PickupLongitude, systemConfigs, ct)
                ?? throw Invalid("Xe chưa có tọa độ vị trí để tính phí giao xe. Vui lòng chọn xe khác hoặc nhận tại chủ xe.");
        }
        if (!string.IsNullOrWhiteSpace(slots.ReturnAddress))
        {
            if (!slots.ReturnLatitude.HasValue || !slots.ReturnLongitude.HasValue) throw Invalid("Chọn địa chỉ trả xe từ danh sách gợi ý.");
            if (systemConfigs == null) throw Invalid("Chưa đọc được cấu hình nhận xe. Vui lòng thử lại.");
            await DeliveryPricing.ResolveAsync(vehicle, slots.ReturnLatitude, slots.ReturnLongitude, systemConfigs, ct, returnPoint: true);
        }
        var quote = await pricing.CreateCommitQuoteAsync(vehicle.Id, slots.StartAt.Value.UtcDateTime, slots.EndAt.Value.UtcDateTime, ct);
        var discount = Math.Round(quote.TotalDynamicPrice * BookingService.GetDiscountPercent(quote.RentalDays) / 100, 0);
        var total = quote.TotalDynamicPrice - discount;
        decimal promotionDiscount = 0;
        if (!string.IsNullOrWhiteSpace(slots.PromoCode))
        {
            // The preview is server-priced: it needs the same rental window as the
            // booking, otherwise the assistant quote would fail or price a different
            // order than checkout.
            var promo = await promotions.ValidateAndCalculateAsync(new ApplyPromotionRequest
            {
                Code = slots.PromoCode,
                VehicleId = vehicle.Id,
                StartDate = slots.StartAt.Value.UtcDateTime,
                EndDate = slots.EndAt.Value.UtcDateTime,
            }, userId, ct);
            if (!promo.Success) throw Invalid(promo.Message ?? "Mã giảm giá không áp dụng được.");
            promotionDiscount = promo.DiscountAmount;
            total -= promotionDiscount;
        }
        // Ordinary booking applies promotions to rental first, then adds delivery.
        total += delivery?.Fee ?? 0m;
        var deposit = Math.Round(total * Math.Clamp(Math.Max(20m, vehicle.DepositPercent), 0, 100) / 100, 0);
        return new(quote.QuoteId, vehicle.Id, slots.StartAt.Value, slots.EndAt.Value, quote.TotalDynamicPrice,
            discount, promotionDiscount, total, deposit, vehicle.SecurityRequiresDeposit ? vehicle.SecurityDepositAmount : 0,
            delivery?.Fee ?? 0m, quote.ExpiresAt) { TermsFingerprint = await TermsFingerprintAsync(vehicle, ct, delivery),
                DeliveryDistanceKm = delivery?.DistanceKm, ObservedAt = DateTime.UtcNow };
    }

    public async Task<object> ProposeCancellationAsync(Guid conversationId, long userId, long bookingId, CancellationToken ct, Guid? operationId = null)
    {
        await using var tx = await documents.BeginAsync(ct);
        await CustomerAsync(await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct), userId, ct);
        await documents.AssertTurnAsync(conversationId, userId, ct);
        await OwnedBookingAsync(bookingId, userId, ct);
        var payload = new { bookingId };
        var replay = mutations == null ? (Found: false, Result: (object?)null)
            : await mutations.ReplayAsync<object>(operationId, userId, conversationId, "cancel.propose", payload, ct);
        if (replay.Found) return replay.Result!;
        var quote = await bookings.GetCancellationQuoteAsync(bookingId, userId, ct);
        if (!quote.CanCancel) throw Invalid("Đơn chưa thể hủy; vui lòng gặp nhân viên.");
        await RatePrepareAsync(userId, ct);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.AssistantConfirmations.Add(new() { TokenHash = Hash(token), ConversationId = conversationId, UserId = userId,
            Kind = "cancel", BookingId = bookingId, QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options), QuoteHash = CancelHash(quote) });
        var response = new { kind = "cancel", bookingId, quote, confirmToken = token, expiresAt = DateTime.UtcNow.AddMinutes(10) };
        mutations?.Complete(operationId, userId, conversationId, "cancel.propose", payload, response, bookingId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return response;
    }

    public async Task<ConfirmActionResponse> ConfirmAsync(string token, long userId, ConfirmActionRequest request, CancellationToken ct, Guid? operationId = null)
    {
        await ActorAsync(userId, ct);
        if (token.Length != 64 || !token.All(Uri.IsHexDigit)) throw new AppException(ErrorCode.NOT_FOUND);
        var tokenHash = Hash(token);
        var snapshot = await db.AssistantConfirmations.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == tokenHash && x.UserId == userId, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        var payload = new { tokenHash, request.AcceptPriceChange };
        var requestHash = AssistantBusinessMutationStore.PayloadHash(payload);
        // The token receipt is authoritative after SQL commit, even while its Mongo projection is unavailable.
        // Current account/role authorization above still applies; replay never performs the booking again.
        if (snapshot.ConsumedAt != null)
        {
            if (snapshot.RequestHash != null && snapshot.RequestHash != requestHash) throw Conflict();
            return JsonSerializer.Deserialize<ConfirmActionResponse>(mutations?.Unprotect(snapshot.ResultJson!) ?? snapshot.ResultJson!, AgentJson.Options)!;
        }
        ConfirmActionResponse result;
        await using (var tx = await documents.BeginAsync(ct))
        {
            var conversation = await AssistantTransactions.ConversationAsync(db, documents, snapshot.ConversationId, ct);
            await CustomerAsync(conversation, userId, ct, allowHandoff: true);
            await documents.AssertTurnAsync(snapshot.ConversationId, userId, ct);
            if (await db.AssistantOperationReceipts.AnyAsync(r => r.ConversationId == snapshot.ConversationId
                    && r.Kind == "turn" && (r.Status == "Accepted" || r.Status == "Processing" || r.Status == "Committed"), ct))
                throw Conflict();
            var replay = mutations == null ? (Found: false, Result: (ConfirmActionResponse?)null)
                : await mutations.ReplayAsync<ConfirmActionResponse>(operationId, userId, snapshot.ConversationId, "action.confirm", payload, ct);
            if (replay.Found) return replay.Result!;
            var action = await (db.Database.IsRelational()
                ? db.AssistantConfirmations.FromSqlInterpolated($"SELECT * FROM assistant_confirmations WHERE token_hash = {tokenHash} FOR UPDATE")
                : db.AssistantConfirmations.Where(x => x.TokenHash == tokenHash)).SingleAsync(ct);
            await db.Entry(action).ReloadAsync(ct);
            if (action.ConsumedAt != null)
            {
                if (action.RequestHash != null && action.RequestHash != requestHash) throw Conflict();
                return JsonSerializer.Deserialize<ConfirmActionResponse>(mutations?.Unprotect(action.ResultJson!) ?? action.ResultJson!, AgentJson.Options)!;
            }
            if (action.ExpiresAt <= DateTime.UtcNow) throw Invalid("Xác nhận đã hết hạn. Vui lòng báo giá lại.");
            if (action.Kind == "cancel")
            {
                await OwnedBookingAsync(action.BookingId!.Value, userId, ct);
                var quote = await bookings.GetCancellationQuoteAsync(action.BookingId.Value, userId, ct);
                if (!quote.CanCancel || action.QuoteHash != CancelHash(quote)) throw Invalid("Điều kiện hoàn tiền đã thay đổi. Vui lòng đề xuất hủy lại.");
                var booking = await bookings.CancelByCustomerAsync(action.BookingId.Value, userId, new CancelBookingRequest { Reason = "Khách xác nhận hủy qua trợ lý", ExpectedRefundAmount = quote.RefundAmount, ExpectedForfeitedAmount = quote.ForfeitedAmount }, ct);
                result = new("Cancelled", booking.Id, booking.BookingCode);
            }
            else
            {
                var draft = await documents.SingleAsync<AssistantBookingDraft>(x => x.Id == action.DraftId, ct);
                documents.Track(draft);
                var oldQuote = ReadQuote(draft);
                if (draft.Version != action.DraftVersion || draft.Status != "AwaitingConfirm" || draft.ExpiresAt <= DateTime.UtcNow
                    || oldQuote == null || action.QuoteHash != QuoteHash(oldQuote)) throw Conflict();
                var slots = ReadSlots(draft);
                await BookingWriteGuard.LockVehicleAsync(db, slots.VehicleId!.Value, ct);
                await ValidateAsync(slots, conversation, ct);
                if (preflight != null) await preflight.ValidateAsync(slots.VehicleId!.Value, userId, ct, slots.EndAt?.UtcDateTime);
                var fresh = await QuoteAsync(slots, userId, ct);
                if (QuoteHash(fresh) != action.QuoteHash)
                {
                    draft.PreviousTotal = oldQuote.Total;
                    draft.QuoteJson = JsonSerializer.Serialize(fresh, AgentJson.Options);
                    draft.Version++;
                    var newToken = await NewTokenAsync(draft, fresh, ct);
                    result = new("PriceChanged", Draft: Map(draft, newToken), Message: "Báo giá hoặc điều kiện thuê đã thay đổi. Vui lòng xem và xác nhận lại.");
                }
                else
                {
                    if (draft.PreviousTotal.HasValue && fresh.Total > draft.PreviousTotal && !request.AcceptPriceChange)
                        throw Invalid("Cần đồng ý giá mới trước khi đặt.");
                    var vehicle = await db.Vehicles.PublicListings().AsNoTracking().SingleAsync(x => x.Id == slots.VehicleId, ct);
                    var booking = await bookings.CreateAsync(new CreateBookingRequest {
                        QuoteId = fresh.QuoteId, VehicleId = slots.VehicleId!.Value, StartDate = slots.StartAt!.Value.UtcDateTime,
                        PickupAtVehicle = slots.PickupMode == "self_pickup",
                        EndDate = slots.EndAt!.Value.UtcDateTime, PickupAddress = slots.PickupMode == "self_pickup" ? vehicle.Address : slots.PickupAddress!,
                        PickupLatitude = slots.PickupMode == "self_pickup" ? vehicle.Latitude : slots.PickupLatitude,
                        PickupLongitude = slots.PickupMode == "self_pickup" ? vehicle.Longitude : slots.PickupLongitude,
                        ReturnLatitude = slots.ReturnLatitude, ReturnLongitude = slots.ReturnLongitude,
                        ReturnAddress = slots.ReturnAddress, CustomerNote = slots.CustomerNote, PromotionCode = slots.PromoCode,
                        ExpectedTotal = fresh.Total, ExpectedDeposit = fresh.Deposit }, userId, ct);
                    draft.BookingId = booking.Id;
                    draft.Status = "PaymentPending";
                    draft.Version++;
                    action.BookingId = booking.Id;
                    result = new("PaymentPending", booking.Id, booking.BookingCode);
                }
            }
            // Same database transaction as BookingService writes: a crash cannot consume a token without its booking.
            action.ConsumedAt = DateTime.UtcNow;
            action.RequestHash = requestHash;
            action.ResultJson = mutations?.Protect(JsonSerializer.Serialize(result, AgentJson.Options)) ?? JsonSerializer.Serialize(result, AgentJson.Options);
            mutations?.Complete(operationId, userId, snapshot.ConversationId, "action.confirm", payload, result, result.BookingId);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await PublishAsync(userId, snapshot.ConversationId, ct);
        // External PayOS call occurs only after booking/token commit. Retrying this endpoint replays the booking.
        if (!operationId.HasValue && result.Status == "PaymentPending" && result.BookingId.HasValue)
        {
            try
            {
                var payment = await PaymentLinkAsync(snapshot.ConversationId, userId, ct);
                result = result with { Payment = payment };
                var row = await db.AssistantConfirmations.SingleAsync(x => x.TokenHash == tokenHash, ct);
                row.ResultJson = mutations?.Protect(JsonSerializer.Serialize(result, AgentJson.Options)) ?? JsonSerializer.Serialize(result, AgentJson.Options);
                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { result = result with { Message = "Đơn đã tạo. Bạn có thể lấy lại đường dẫn thanh toán trong đơn." }; }
        }
        return result;
    }

    public async Task<object> PaymentLinkAsync(Guid conversationId, long userId, CancellationToken ct, Guid? operationId = null)
    {
        await ActorAsync(userId, ct);
        await OwnerAsync(conversationId, userId, ct);
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct);
        var bookingId = draft?.BookingId ?? await db.AssistantConfirmations.AsNoTracking()
            .Where(x => x.ConversationId == conversationId && x.UserId == userId && x.Kind == "booking" && x.ConsumedAt != null && x.BookingId != null)
            .OrderByDescending(x => x.ConsumedAt).Select(x => x.BookingId).FirstOrDefaultAsync(ct);
        if (bookingId == null) throw Conflict();
        await OwnedBookingAsync(bookingId.Value, userId, ct);
        var payload = new { bookingId = bookingId.Value, kind = "deposit" };
        if (operationId.HasValue && mutations != null)
        {
            await using var replayTx = await documents.BeginAsync(ct);
            await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
            await documents.AssertTurnAsync(conversationId, userId, ct);
            var replay = await mutations.ReplayAsync<object>(operationId, userId, conversationId, "payment.link", payload, ct);
            if (replay.Found) return replay.Result!;
            await replayTx.CommitAsync(ct);
        }
        var origin = configuration["Frontend:BaseUrl"] ?? configuration["FRONTEND_URL"];
        var url = string.IsNullOrWhiteSpace(origin) ? null : origin.TrimEnd('/') + "/customer/bookings/" + bookingId;
        var response = operationId.HasValue
            ? await payments.CreatePaymentLinkForOperationAsync(bookingId.Value, userId, operationId.Value, url, ct)
            : await payments.CreatePaymentLinkAsync(bookingId.Value, userId, url, ct);
        if (operationId.HasValue && mutations != null)
        {
            await using var completionTx = await documents.BeginAsync(ct);
            await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
            await ActorAsync(userId, ct);
            await documents.AssertTurnAsync(conversationId, userId, ct);
            var replay = await mutations.ReplayAsync<object>(operationId, userId, conversationId, "payment.link", payload, ct);
            if (replay.Found) return replay.Result!;
            mutations.Complete(operationId, userId, conversationId, "payment.link", payload, response, bookingId);
            await completionTx.CommitAsync(ct);
        }
        return response;
    }

    public async Task<object> PaymentStatusAsync(long bookingId, long userId, CancellationToken ct)
    {
        await OwnedBookingAsync(bookingId, userId, ct);
        var payment = await db.Payments.AsNoTracking().Where(x => x.BookingId == bookingId && x.PayerId == userId)
            .OrderByDescending(x => x.CreatedAt).FirstOrDefaultAsync(ct);
        if (payment?.OrderCode == null) return new { bookingId, status = "NotStarted" };
        var status = await payments.CheckPaymentStatusAsync(payment.OrderCode.Value, userId, false, ct);
        if (status.IsConfirmed)
        {
            var snapshot = await documents.FindAsync<AssistantBookingDraft>(x => x.BookingId == bookingId && x.UserId == userId, ct);
            if (snapshot != null && snapshot.Status != "Paid")
            {
                await using var tx = await documents.BeginAsync(ct);
                await documents.LockAsync(snapshot.ConversationId, ct);
                var draft = await documents.SingleAsync<AssistantBookingDraft>(x => x.Id == snapshot.Id, ct);
                if (draft.Status != "Paid")
                {
                    await documents.AssertTurnAsync(snapshot.ConversationId, userId, ct);
                    draft.Status = "Paid"; draft.Version++;
                    await tx.CommitAsync(ct);
                    if (AssistantTurnExecution.Current is { } turn && turn.ConversationId == snapshot.ConversationId)
                        turn.AdvanceDraftVersion(draft.Version);
                }
            }
        }
        return new { bookingId, status };
    }

    private async Task ValidateAsync(DraftSlots slots, AssistantConversation conversation, CancellationToken ct)
    {
        if (slots.StartAt < DateTimeOffset.UtcNow.AddMinutes(RentalAvailabilityRules.TurnaroundMinutes))
            throw Invalid("Vui lòng chọn giờ nhận cách hiện tại ít nhất 60 phút để chủ xe chuẩn bị xe.");
        if (slots.EndAt < DateTimeOffset.UtcNow || slots.StartAt.HasValue && slots.EndAt <= slots.StartAt)
            throw Invalid("Ngày nhận phải ở tương lai và ngày trả phải sau ngày nhận.");
        if (slots.PickupMode is not (null or "self_pickup" or "delivery")) throw Invalid("Cách nhận xe không hợp lệ.");
        foreach (var (latitude, longitude) in new[] { (slots.PickupLatitude, slots.PickupLongitude), (slots.ReturnLatitude, slots.ReturnLongitude) })
            if (latitude.HasValue != longitude.HasValue || latitude is < -90 or > 90 || longitude is < -180 or > 180)
                throw Invalid("Tọa độ địa chỉ không hợp lệ. Vui lòng chọn lại từ danh sách gợi ý.");
        if (new[] { slots.PickupAddress, slots.ReturnAddress, slots.CustomerNote }.Any(x => x?.Length > 500) || slots.PromoCode?.Length > 50)
            throw Invalid("Thông tin quá dài.");
        if (slots.VehicleId.HasValue)
        {
            var vehicle = await db.Vehicles.PublicListings().AsNoTracking().Include(x => x.Area).SingleOrDefaultAsync(x => x.Id == slots.VehicleId, ct)
                ?? throw new AppException(ErrorCode.NOT_FOUND);
            var state = JsonSerializer.Deserialize<ConversationState>(conversation.StateJson, AgentJson.Options) ?? new();
            var province = state.ActiveFilters["province"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(province) && !(vehicle.Area != null && LocationText.Matches(vehicle.Area.Province, LocationText.Normalize(province))))
                throw Invalid("Xe không thuộc tỉnh đang tìm. Hãy xác nhận lại khu vực.");
            if (state.ActiveFilters["seatsMin"]?.GetValue<int>() is int seats)
            {
                var variant = vehicle.VariantId.HasValue ? await db.VehicleModelVariant.AsNoTracking().SingleOrDefaultAsync(v => v.Id == vehicle.VariantId, ct) : null;
                if ((variant?.SeatCount ?? 0) < seats) throw Invalid("Xe không đáp ứng số ghế tối thiểu đang chọn. Vui lòng chọn lại xe.");
            }
            if (slots.StartAt.HasValue && slots.EndAt.HasValue && await bookingRepository.HasOverlapAsync(vehicle.Id, slots.StartAt.Value.UtcDateTime, slots.EndAt.Value.UtcDateTime, null, ct))
                throw new AppException(ErrorCode.BOOKING_OVERLAP);
        }
    }
    private async Task<string> TermsFingerprintAsync(Vehicle vehicle, CancellationToken ct, DeliveryQuote? delivery = null)
    {
        var variant = vehicle.VariantId.HasValue ? await db.VehicleModelVariant.AsNoTracking()
            .SingleOrDefaultAsync(v => v.Id == vehicle.VariantId, ct) : null;
        var fees = db.Model.FindEntityType(typeof(VehicleSurchargePolicy)) == null ? [] : await db.VehicleSurchargePolicies.AsNoTracking().Where(p => p.VehicleId == vehicle.Id && p.IsActive)
            .OrderBy(p => p.Id).Select(p => new { p.Id, p.FeeType, p.Name, p.Description, p.CalculationMethod,
                p.UnitPrice, p.IncludedKm, p.AllowanceScope, p.LateGraceHours, p.LateDayThresholdHours, p.LateDailyRate, p.MaxAmount }).ToListAsync(ct);
        var pages = db.Model.FindEntityType(typeof(CmsPage)) == null ? [] : await db.CmsPages.AsNoTracking().Where(p => p.IsActive && p.Status == CmsPageStatus.Published).ToListAsync(ct);
        var policies = MoveVN.Application.Modules.CmsPages.Services.CmsPolicyResolver.Resolve(pages, DateTime.UtcNow, "customer")
            .Where(p => !string.IsNullOrWhiteSpace(p.PolicyKey)).OrderBy(p => p.Id)
            .Select(p => new { p.Id, p.Version, p.PolicyKey, p.PolicyScope, p.ContentHash, p.EffectiveFromUtc, p.EffectiveToUtc });
        return AssistantBusinessMutationStore.PayloadHash(new { vehicle.DepositPercent, vehicle.SecurityRequiresDeposit,
            vehicle.SecurityDepositAmount, vehicle.Address, vehicle.Latitude, vehicle.Longitude,
            delivery, variant?.RequiredLicenseClassId, variant?.SeatCount, fees, policies });
    }

    public static IReadOnlyList<string> Missing(DraftSlots slots)
    {
        var missing = new List<string>();
        if (!slots.StartAt.HasValue) missing.Add("startAt");
        if (!slots.EndAt.HasValue) missing.Add("endAt");
        if (!slots.VehicleId.HasValue) missing.Add("vehicleId");
        if (slots.PickupMode == null) missing.Add("pickupMode");
        if (slots.PickupMode == "delivery" && string.IsNullOrWhiteSpace(slots.PickupAddress)) missing.Add("pickupAddress");
        if (slots.PickupMode == "delivery" && (!slots.PickupLatitude.HasValue || !slots.PickupLongitude.HasValue)) missing.Add("pickupCoordinates");
        if (!string.IsNullOrWhiteSpace(slots.ReturnAddress) && (!slots.ReturnLatitude.HasValue || !slots.ReturnLongitude.HasValue)) missing.Add("returnCoordinates");
        return missing;
    }
    private async Task<string> NewTokenAsync(AssistantBookingDraft draft, AssistantQuote quote, CancellationToken ct)
    {
        await RatePrepareAsync(draft.UserId, ct);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.AssistantConfirmations.Add(new() { TokenHash = Hash(token), ConversationId = draft.ConversationId,
            UserId = draft.UserId, DraftId = draft.Id, DraftVersion = draft.Version, QuoteHash = QuoteHash(quote),
            DraftSnapshotJson = draft.SlotsJson,
            QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options) });
        return token;
    }
    private async Task RatePrepareAsync(long userId, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddHours(-1);
        if (await db.AssistantConfirmations.CountAsync(x => x.UserId == userId && x.CreatedAt >= since, ct) >= 30) throw Conflict();
    }
    private async Task OwnerAsync(Guid id, long userId, CancellationToken ct)
    {
        if (!await documents.AnyAsync<AssistantConversation>(x => x.Id == id && x.UserId == userId, ct)) throw new AppException(ErrorCode.NOT_FOUND);
    }
    private async Task CustomerAsync(AssistantConversation conversation, long userId, CancellationToken ct, bool allowHandoff = false)
    {
        if (conversation.UserId != userId) throw new AppException(ErrorCode.NOT_FOUND);
        if (conversation.Status == "Closed" || (!allowHandoff && conversation.Status != "BotActive")) throw Conflict();
        await ActorAsync(userId, ct);
    }
    private async Task ActorAsync(long userId, CancellationToken ct)
    {
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.Status == "Active", ct))
            throw new AppException(ErrorCode.FORBIDDEN);
        if (!await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == userId && r.Name == "Customer" select ur).AnyAsync(ct))
            throw new AppException(ErrorCode.FORBIDDEN);
    }
    private async Task OwnedBookingAsync(long id, long userId, CancellationToken ct)
    {
        if (!await db.Bookings.AnyAsync(x => x.Id == id && x.CustomerId == userId, ct)) throw new AppException(ErrorCode.NOT_FOUND);
    }
    private async Task PublishAsync(long userId, Guid id, CancellationToken ct)
    {
        if (events != null) await events.PublishAsync(userId, id, "DraftUpdated", ct);
    }
    private static DraftSlots ReadSlots(AssistantBookingDraft d) => JsonSerializer.Deserialize<DraftSlots>(d.SlotsJson, AgentJson.Options)!;
    private static DraftSlots MergeSlots(string original, JsonElement patch)
    {
        var node = JsonNode.Parse(original)!.AsObject();
        if (patch.ValueKind != JsonValueKind.Object) throw Invalid("patch phải là một object.");
        foreach (var (address, latitude, longitude) in new[] { ("pickupAddress", "pickupLatitude", "pickupLongitude"), ("returnAddress", "returnLatitude", "returnLongitude") })
            if (patch.TryGetProperty(address, out var changed) && node[address]?.GetValue<string>() != (changed.ValueKind == JsonValueKind.String ? changed.GetString() : null)
                && !(patch.TryGetProperty(latitude, out _) && patch.TryGetProperty(longitude, out _)))
                { node[latitude] = null; node[longitude] = null; }
        foreach (var field in patch.EnumerateObject()) node[field.Name] = JsonNode.Parse(field.Value.GetRawText());
        try { return node.Deserialize<DraftSlots>(AgentJson.Options)!; }
        catch (JsonException) { throw Invalid("Trường draft không hợp lệ."); }
    }
    private static AssistantQuote? ReadQuote(AssistantBookingDraft d) => d.QuoteJson == null ? null : JsonSerializer.Deserialize<AssistantQuote>(d.QuoteJson, AgentJson.Options);
    private static DraftResponse Map(AssistantBookingDraft d, string? token = null) => new(d.Id, d.Version, d.Status, ReadSlots(d), Missing(ReadSlots(d)), ReadQuote(d), d.PreviousTotal, token, d.BookingId, d.ExpiresAt);
    private static string CancelHash(BookingCancellationQuote q) => Hash(JsonSerializer.Serialize(new { q.BookingId, q.CanCancel, q.HasPaidDeposit, q.PaidDepositAmount, q.RefundPercent, q.RefundAmount, q.ForfeitedAmount }, AgentJson.Options));
    private static AppException Conflict() => new(ErrorCode.ASSISTANT_CONFLICT);
    private static ValidationException Invalid(string text) => new([text]);
}
