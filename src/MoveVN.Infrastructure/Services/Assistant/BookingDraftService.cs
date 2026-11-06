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
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Infrastructure.Services.Assistant;

public sealed class BookingDraftService(AppDbContext db, AssistantDocumentSession documents, IDynamicPricingService pricing, IPromotionService promotions,
    IBookingRepository bookingRepository, IBookingService bookings, IPaymentService payments,
    IConfiguration configuration, IAssistantEvents? events = null)
{
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    public static string QuoteHash(AssistantQuote q) => Hash(JsonSerializer.Serialize(new {
        q.VehicleId, q.StartAt, q.EndAt, q.Rental, q.RentalDiscount, q.PromotionDiscount, q.Total, q.Deposit,
        q.SecurityDeposit, q.DeliveryFee }, AgentJson.Options));

    public async Task<DraftResponse?> GetAsync(Guid conversationId, long userId, CancellationToken ct)
    {
        await OwnerAsync(conversationId, userId, ct);
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct);
        if (draft == null) return null;
        var response = Map(draft);
        return draft.ExpiresAt <= DateTime.UtcNow && draft.Status is not ("Paid" or "PaymentPending")
            ? response with { Status = "Expired", ConfirmToken = null } : response;
    }

    public async Task<DraftResponse> PatchAsync(Guid conversationId, long userId, int? version, JsonElement patch, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
        await CustomerAsync(conversation, userId, ct);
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
        var node = JsonNode.Parse(draft.SlotsJson)!.AsObject();
        if (patch.ValueKind != JsonValueKind.Object) throw Invalid("patch phải là một object.");
        foreach (var field in patch.EnumerateObject()) node[field.Name] = JsonNode.Parse(field.Value.GetRawText());
        DraftSlots slots;
        try { slots = node.Deserialize<DraftSlots>(AgentJson.Options)!; }
        catch (JsonException) { throw Invalid("Trường draft không hợp lệ."); }
        await ValidateAsync(slots, conversation, ct);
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
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await PublishAsync(userId, conversationId, ct);
        return Map(draft, token);
    }

    public async Task<DraftResponse> PrepareAsync(Guid conversationId, long userId, int? version, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        var conversation = await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct);
        await CustomerAsync(conversation, userId, ct);
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct) ?? throw Conflict();
        documents.Track(draft);
        if (version.HasValue && version != draft.Version || draft.BookingId != null || draft.Status == "Discarded" || draft.ExpiresAt <= DateTime.UtcNow) throw Conflict();
        var slots = ReadSlots(draft);
        if (Missing(slots).Count != 0) throw Invalid("Cần điền đủ thông tin trước khi báo giá.");
        await ValidateAsync(slots, conversation, ct);
        var quote = await QuoteAsync(slots, userId, ct);
        draft.PreviousTotal = ReadQuote(draft)?.Total ?? draft.PreviousTotal;
        draft.QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options);
        draft.Version++;
        draft.Status = "AwaitingConfirm";
        var token = await NewTokenAsync(draft, quote, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await PublishAsync(userId, conversationId, ct);
        return Map(draft, token);
    }

    public async Task<DraftResponse?> DiscardAsync(Guid conversationId, long userId, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        await CustomerAsync(await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct), userId, ct);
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
        await tx.CommitAsync(ct);
        await PublishAsync(userId, conversationId, ct);
        return draft == null ? null : Map(draft);
    }

    public async Task<AssistantQuote> QuoteAsync(DraftSlots slots, long userId, CancellationToken ct)
    {
        if (slots.VehicleId is not > 0 || slots.StartAt == null || slots.EndAt == null || slots.EndAt <= slots.StartAt)
            throw Invalid("Báo giá cần xe, ngày nhận và ngày trả hợp lệ.");
        if (slots.PickupMode == "delivery")
            throw Invalid("Chưa có bảng phí giao xe xác thực; vui lòng nhận tại xe hoặc gặp nhân viên để báo phí giao.");
        var vehicle = await db.Vehicles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == slots.VehicleId && x.Status == VehicleStatus.Approved, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        var quote = await pricing.CreateQuoteAsync(vehicle.Id, slots.StartAt.Value.UtcDateTime, slots.EndAt.Value.UtcDateTime, true, ct);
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
        var deposit = Math.Round(total * Math.Clamp(Math.Max(20m, vehicle.DepositPercent), 0, 100) / 100, 0);
        return new(quote.QuoteId, vehicle.Id, slots.StartAt.Value, slots.EndAt.Value, quote.TotalDynamicPrice,
            discount, promotionDiscount, total, deposit, vehicle.SecurityRequiresDeposit ? vehicle.SecurityDepositAmount : 0,
            0, quote.ExpiresAt);
    }

    public async Task<object> ProposeCancellationAsync(Guid conversationId, long userId, long bookingId, CancellationToken ct)
    {
        await using var tx = await documents.BeginAsync(ct);
        await CustomerAsync(await AssistantTransactions.ConversationAsync(db, documents, conversationId, ct), userId, ct);
        await OwnedBookingAsync(bookingId, userId, ct);
        var quote = await bookings.GetCancellationQuoteAsync(bookingId, userId, ct);
        if (!quote.CanCancel) throw Invalid("Đơn chưa thể hủy; vui lòng gặp nhân viên.");
        await RatePrepareAsync(userId, ct);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        db.AssistantConfirmations.Add(new() { TokenHash = Hash(token), ConversationId = conversationId, UserId = userId,
            Kind = "cancel", BookingId = bookingId, QuoteJson = JsonSerializer.Serialize(quote, AgentJson.Options), QuoteHash = CancelHash(quote) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new { kind = "cancel", bookingId, quote, confirmToken = token, expiresAt = DateTime.UtcNow.AddMinutes(10) };
    }

    public async Task<ConfirmActionResponse> ConfirmAsync(string token, long userId, ConfirmActionRequest request, CancellationToken ct)
    {
        if (token.Length != 64 || !token.All(Uri.IsHexDigit)) throw new AppException(ErrorCode.NOT_FOUND);
        var tokenHash = Hash(token);
        var snapshot = await db.AssistantConfirmations.AsNoTracking().SingleOrDefaultAsync(x => x.TokenHash == tokenHash && x.UserId == userId, ct)
            ?? throw new AppException(ErrorCode.NOT_FOUND);
        if (snapshot.ConsumedAt != null)
            return JsonSerializer.Deserialize<ConfirmActionResponse>(snapshot.ResultJson!, AgentJson.Options)!;
        ConfirmActionResponse result;
        await using (var tx = await documents.BeginAsync(ct))
        {
            var conversation = await AssistantTransactions.ConversationAsync(db, documents, snapshot.ConversationId, ct);
            await CustomerAsync(conversation, userId, ct, allowHandoff: true);
            var action = await (db.Database.IsRelational()
                ? db.AssistantConfirmations.FromSqlInterpolated($"SELECT * FROM assistant_confirmations WHERE token_hash = {tokenHash} FOR UPDATE")
                : db.AssistantConfirmations.Where(x => x.TokenHash == tokenHash)).SingleAsync(ct);
            await db.Entry(action).ReloadAsync(ct);
            if (action.ConsumedAt != null)
                return JsonSerializer.Deserialize<ConfirmActionResponse>(action.ResultJson!, AgentJson.Options)!;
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
                await ValidateAsync(slots, conversation, ct);
                var fresh = await QuoteAsync(slots, userId, ct);
                if (QuoteHash(fresh) != action.QuoteHash)
                {
                    draft.PreviousTotal = oldQuote.Total;
                    draft.QuoteJson = JsonSerializer.Serialize(fresh, AgentJson.Options);
                    draft.Version++;
                    var newToken = await NewTokenAsync(draft, fresh, ct);
                    result = new("PriceChanged", Draft: Map(draft, newToken), Message: "Báo giá đã thay đổi. Vui lòng xem và xác nhận lại.");
                }
                else
                {
                    if (draft.PreviousTotal.HasValue && fresh.Total > draft.PreviousTotal && !request.AcceptPriceChange)
                        throw Invalid("Cần đồng ý giá mới trước khi đặt.");
                    var vehicle = await db.Vehicles.AsNoTracking().SingleAsync(x => x.Id == slots.VehicleId, ct);
                    var booking = await bookings.CreateAsync(new CreateBookingRequest {
                        QuoteId = fresh.QuoteId, VehicleId = slots.VehicleId!.Value, StartDate = slots.StartAt!.Value.UtcDateTime,
                        EndDate = slots.EndAt!.Value.UtcDateTime, PickupAddress = slots.PickupMode == "self_pickup" ? vehicle.Address : slots.PickupAddress!,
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
            action.ResultJson = JsonSerializer.Serialize(result, AgentJson.Options);
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        await PublishAsync(userId, snapshot.ConversationId, ct);
        // External PayOS call occurs only after booking/token commit. Retrying this endpoint replays the booking.
        if (result.Status == "PaymentPending" && result.BookingId.HasValue)
        {
            try
            {
                var payment = await PaymentLinkAsync(snapshot.ConversationId, userId, ct);
                result = result with { Payment = payment };
                var row = await db.AssistantConfirmations.SingleAsync(x => x.TokenHash == tokenHash, ct);
                row.ResultJson = JsonSerializer.Serialize(result, AgentJson.Options);
                await db.SaveChangesAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { result = result with { Message = "Đơn đã tạo. Bạn có thể lấy lại đường dẫn thanh toán trong đơn." }; }
        }
        return result;
    }

    public async Task<object> PaymentLinkAsync(Guid conversationId, long userId, CancellationToken ct)
    {
        await OwnerAsync(conversationId, userId, ct);
        var draft = await documents.FindAsync<AssistantBookingDraft>(x => x.ConversationId == conversationId, ct);
        var bookingId = draft?.BookingId ?? await db.AssistantConfirmations.AsNoTracking()
            .Where(x => x.ConversationId == conversationId && x.UserId == userId && x.Kind == "booking" && x.ConsumedAt != null && x.BookingId != null)
            .OrderByDescending(x => x.ConsumedAt).Select(x => x.BookingId).FirstOrDefaultAsync(ct);
        if (bookingId == null) throw Conflict();
        await OwnedBookingAsync(bookingId.Value, userId, ct);
        var origin = configuration["Frontend:BaseUrl"] ?? configuration["FRONTEND_URL"];
        var url = string.IsNullOrWhiteSpace(origin) ? null : origin.TrimEnd('/') + "/customer/bookings/" + bookingId;
        return await payments.CreatePaymentLinkAsync(bookingId.Value, userId, url, ct);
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
            if (snapshot != null)
            {
                await using var tx = await documents.BeginAsync(ct);
                await documents.LockAsync(snapshot.ConversationId, ct);
                var draft = await documents.SingleAsync<AssistantBookingDraft>(x => x.Id == snapshot.Id, ct);
                draft.Status = "Paid"; draft.Version++;
                await tx.CommitAsync(ct);
            }
        }
        return new { bookingId, status };
    }

    private async Task ValidateAsync(DraftSlots slots, AssistantConversation conversation, CancellationToken ct)
    {
        if (slots.StartAt < DateTimeOffset.UtcNow || slots.EndAt < DateTimeOffset.UtcNow || slots.StartAt.HasValue && slots.EndAt <= slots.StartAt)
            throw Invalid("Ngày nhận phải ở tương lai và ngày trả phải sau ngày nhận.");
        if (slots.PickupMode is not (null or "self_pickup" or "delivery")) throw Invalid("Cách nhận xe không hợp lệ.");
        if (new[] { slots.PickupAddress, slots.ReturnAddress, slots.CustomerNote }.Any(x => x?.Length > 500) || slots.PromoCode?.Length > 50)
            throw Invalid("Thông tin quá dài.");
        if (slots.VehicleId.HasValue)
        {
            var vehicle = await db.Vehicles.AsNoTracking().Include(x => x.Area).SingleOrDefaultAsync(x => x.Id == slots.VehicleId && x.Status == VehicleStatus.Approved, ct)
                ?? throw new AppException(ErrorCode.NOT_FOUND);
            var state = JsonSerializer.Deserialize<ConversationState>(conversation.StateJson, AgentJson.Options) ?? new();
            var province = state.ActiveFilters["province"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(province) && !(vehicle.Area != null && LocationText.Matches(vehicle.Area.Province, LocationText.Normalize(province))))
                throw Invalid("Xe không thuộc tỉnh đang tìm. Hãy xác nhận lại khu vực.");
            if (slots.StartAt.HasValue && slots.EndAt.HasValue && await bookingRepository.HasOverlapAsync(vehicle.Id, slots.StartAt.Value.UtcDateTime, slots.EndAt.Value.UtcDateTime, null, ct))
                throw new AppException(ErrorCode.BOOKING_OVERLAP);
        }
    }
    public static IReadOnlyList<string> Missing(DraftSlots slots)
    {
        var missing = new List<string>();
        if (!slots.StartAt.HasValue) missing.Add("startAt");
        if (!slots.EndAt.HasValue) missing.Add("endAt");
        if (!slots.VehicleId.HasValue) missing.Add("vehicleId");
        if (slots.PickupMode == null) missing.Add("pickupMode");
        if (slots.PickupMode == "delivery" && string.IsNullOrWhiteSpace(slots.PickupAddress)) missing.Add("pickupAddress");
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
        if (!allowHandoff && conversation.Status != "BotActive") throw Conflict();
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
    private static AssistantQuote? ReadQuote(AssistantBookingDraft d) => d.QuoteJson == null ? null : JsonSerializer.Deserialize<AssistantQuote>(d.QuoteJson, AgentJson.Options);
    private static DraftResponse Map(AssistantBookingDraft d, string? token = null) => new(d.Id, d.Version, d.Status, ReadSlots(d), Missing(ReadSlots(d)), ReadQuote(d), d.PreviousTotal, token, d.BookingId, d.ExpiresAt);
    private static string CancelHash(BookingCancellationQuote q) => Hash(JsonSerializer.Serialize(new { q.BookingId, q.CanCancel, q.HasPaidDeposit, q.PaidDepositAmount, q.RefundPercent, q.RefundAmount, q.ForfeitedAmount }, AgentJson.Options));
    private static AppException Conflict() => new(ErrorCode.ASSISTANT_CONFLICT);
    private static ValidationException Invalid(string text) => new([text]);
}
