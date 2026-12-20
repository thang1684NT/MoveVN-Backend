using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Disputes.Services;

public class TrafficFineService(ITrafficFineRepository fines, IDisputeRepository disputes,
    IBookingRepository bookings, INotificationService notifications, ILogger<TrafficFineService> logger)
{
    public async Task<TrafficFineCase> PrepareAsync(Booking booking, CreateTrafficFineRequest? input, string? evidence, long actorId, CancellationToken ct)
    {
        if (input is null) throw Invalid("Cần nhập đầy đủ thông tin thông báo phạt nguội.");
        RequireEvidence(evidence);
        var plate = Text(input.LicensePlate, "biển số", 32);
        var vehicle = await bookings.GetVehicleByIdAsync(booking.VehicleId, ct) ?? throw Invalid("Không tìm thấy phương tiện.");
        if (NormalizePlate(plate) != NormalizePlate(vehicle.LicensePlate)) throw Invalid("Biển số không khớp xe trong booking.");
        var at = ToUtc(input.ViolationAt);
        var due = ToUtc(input.DueAt);
        if (at < booking.CreatedAt || at > DateTime.UtcNow || due < at) throw Invalid("Thời điểm vi phạm hoặc hạn xử lý không hợp lệ.");
        Money(input.Amount);
        if (input.PaymentMode is not ("CustomerPaysAuthority" or "ReimburseOwner")) throw Invalid("Hình thức xử lý phạt nguội không hợp lệ.");
        DateTime? ownerPaid = null;
        if (input.PaymentMode == "ReimburseOwner")
        {
            if (actorId != booking.OwnerId) throw new AppException(ErrorCode.FORBIDDEN);
            RequireEvidence(input.OwnerPaymentEvidenceUrls);
            if (!input.OwnerPaidAt.HasValue) throw Invalid("Cần nhập ngày chủ xe đã nộp phạt.");
            ownerPaid = ToUtc(input.OwnerPaidAt.Value);
            if (ownerPaid < at || ownerPaid > DateTime.UtcNow) throw Invalid("Ngày chủ xe nộp phạt không hợp lệ.");
        }
        else if (input.OwnerPaidAt.HasValue || !string.IsNullOrWhiteSpace(input.OwnerPaymentEvidenceUrls))
            throw Invalid("Chứng từ chủ xe ứng tiền chỉ dùng cho hình thức hoàn trả chủ xe.");
        var notice = Text(input.NoticeNumber, "mã thông báo/biên bản", 100);
        var authority = Text(input.IssuingAuthority, "đơn vị thông báo", 200);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{authority.Trim().ToUpperInvariant()}|{notice.Trim().ToUpperInvariant()}|{NormalizePlate(plate)}")));
        if (await fines.NoticeExistsAsync(key, ct)) throw Invalid("Thông báo phạt nguội này đã có hồ sơ; không được tạo khoản phải trả trùng.");
        var fine = new TrafficFineCase {
            NoticeKey = key, NoticeNumber = notice, IssuingAuthority = authority, LicensePlate = plate,
            ViolationAt = at, DueAt = due, Amount = input.Amount, PaymentMode = input.PaymentMode,
            OwnerPaidAt = ownerPaid, OwnerPaymentEvidenceUrls = ownerPaid.HasValue ? input.OwnerPaymentEvidenceUrls!.Trim() : null,
        };
        await RefreshRentalTimesAsync(fine, booking, ct);
        return fine;
    }

    public Task AddAsync(TrafficFineCase fine, CancellationToken ct) => fines.AddAsync(fine, ct);

    public async Task VerifyAsync(long id, long actor, string role, TrafficFineActionRequest request, CancellationToken ct)
    {
        var (fine, parent, booking) = await LoadAsync(id, request.ExpectedVersion, ct);
        DisputeHandlingRules.EnsureHandler(parent, actor, role);
        await DisputeHandlingRules.EnsureReceivedAsync(parent, actor, role, disputes, ct);
        await DisputeHandlingRules.EnsureEvidenceCompleteAsync(parent, role, disputes, ct);
        var canVerify = fine.Status is "Submitted" or "ResponsibilityDisputed"
            || (role == "Admin" && fine.Status is "AwaitingOwnerRejectionReview" or "RejectionDisputed");
        if (!canVerify) throw Invalid("Hồ sơ hiện không chờ xác minh trách nhiệm.");
        var note = Text(request.Note, "kết quả đối chiếu thông báo, lịch thuê và chứng từ", 2000);
        if (note.Length < 10) throw Invalid("Kết quả đối chiếu cần ít nhất 10 ký tự.");
        await RefreshRentalTimesAsync(fine, booking, ct);
        if (!fine.MatchesRentalPeriod) throw Invalid("Thời điểm vi phạm không thuộc khoảng thuê đối chiếu. Cần từ chối hồ sơ sai booking.");
        await ChangeAsync(fine, parent, actor, role, "TrafficFineVerified", async () => {
            fine.VerifiedBy = actor; fine.VerifiedAt = DateTime.UtcNow; fine.VerificationNote = note;
            fine.Status = "AwaitingCustomerResponse";
            if (request.ContactAuthoritiesIfUnresolved.HasValue)
                parent.ContactAuthoritiesIfUnresolved = request.ContactAuthoritiesIfUnresolved.Value;
            if (role == "Staff") parent.AssignedStaffId ??= actor;
            parent.AdminManaged |= role == "Admin";
            parent.Status = "Investigating";
            await Task.CompletedTask;
        }, ct);
        await NotifyAsync(fine, parent, "Đã xác minh hồ sơ phạt nguội", "Khách thuê cần phản hồi trách nhiệm. Xác nhận trách nhiệm chưa đồng nghĩa đã thanh toán.", true, ct);
    }

    public async Task RespondAsync(long id, long actor, RespondTrafficFineRequest request, CancellationToken ct)
    {
        var (fine, parent, booking) = await LoadAsync(id, request.ExpectedVersion, ct);
        if (actor != booking.CustomerId) throw new AppException(ErrorCode.FORBIDDEN);
        if (fine.Status != "AwaitingCustomerResponse") throw Invalid("Hồ sơ hiện không chờ khách phản hồi.");
        var note = request.AcceptResponsibility ? (request.Note ?? "").Trim() : Text(request.Note, "lý do phản đối", 2000);
        if (note.Length > 2000) throw Invalid("Phản hồi quá dài.");
        await ChangeAsync(fine, parent, actor, "Customer", "TrafficFineResponsibilityResponded", () => {
            fine.CustomerRespondedAt = DateTime.UtcNow;
            fine.CustomerResponse = note;
            fine.Status = request.AcceptResponsibility ? "AwaitingPayment" : "ResponsibilityDisputed";
            parent.CustomerAccepted = request.AcceptResponsibility;
            parent.CustomerAcceptedAt = request.AcceptResponsibility ? DateTime.UtcNow : null;
            return Task.CompletedTask;
        }, ct);
        await NotifyAsync(fine, parent, request.AcceptResponsibility ? "Khách đã xác nhận trách nhiệm" : "Khách phản đối hồ sơ phạt nguội",
            request.AcceptResponsibility ? "Hồ sơ tiếp tục chờ chứng từ thanh toán." : "Nhân viên cần xem phản hồi và bằng chứng trước khi xác minh lại.", true, ct);
    }

    public async Task SubmitPaymentAsync(long id, long actor, SubmitTrafficFinePaymentRequest request, CancellationToken ct)
    {
        var (fine, parent, booking) = await LoadAsync(id, request.ExpectedVersion, ct);
        if (actor != booking.CustomerId) throw new AppException(ErrorCode.FORBIDDEN);
        if (fine.Status != "AwaitingPayment") throw Invalid("Cần xác nhận trách nhiệm trước khi gửi chứng từ thanh toán.");
        Money(request.Amount);
        if (request.Amount != fine.Amount) throw Invalid("Chứng từ phải ghi đúng toàn bộ số tiền của hồ sơ.");
        RequireEvidence(request.EvidenceUrls);
        var paidAt = ToUtc(request.PaidAt);
        if (paidAt < fine.ViolationAt || paidAt > DateTime.UtcNow
            || (fine.OwnerPaidAt.HasValue && paidAt < fine.OwnerPaidAt.Value)) throw Invalid("Thời điểm thanh toán không hợp lệ.");
        var reference = Text(request.TransactionReference, "mã biên lai/giao dịch", 150);
        var note = (request.Note ?? "").Trim();
        if (note.Length > 2000) throw Invalid("Ghi chú quá dài.");
        await ChangeAsync(fine, parent, actor, "Customer", "TrafficFinePaymentProofSubmitted", () => {
            fine.PaymentProofs.Add(new TrafficFinePaymentProof {
                SubmittedBy = actor, Amount = request.Amount, PaidAt = paidAt, TransactionReference = reference,
                EvidenceUrls = request.EvidenceUrls.Trim(), Note = note,
            });
            fine.Status = "PaymentProofSubmitted";
            return Task.CompletedTask;
        }, ct);
        await NotifyAsync(fine, parent, "Có chứng từ xử lý phạt nguội", "Chứng từ đang chờ nhân viên xác minh; chưa ghi nhận đã thanh toán hoàn tất.", true, ct);
    }

    public async Task ConfirmOwnerReceiptAsync(long id, long actor, TrafficFineActionRequest request, CancellationToken ct)
    {
        var (fine, parent, booking) = await LoadAsync(id, request.ExpectedVersion, ct);
        if (actor != booking.OwnerId) throw new AppException(ErrorCode.FORBIDDEN);
        if (fine.PaymentMode != "ReimburseOwner" || fine.Status != "PaymentProofSubmitted")
            throw Invalid("Không có khoản hoàn trả chủ xe đang chờ xác nhận.");
        var proof = fine.PaymentProofs.Single(p => p.Status == "Pending");
        if (proof.OwnerReceiptConfirmedAt.HasValue) throw Invalid("Chủ xe đã xác nhận chứng từ này.");
        await ChangeAsync(fine, parent, actor, "Owner", "TrafficFineOwnerReceiptConfirmed", () => {
            proof.OwnerReceiptConfirmedAt = DateTime.UtcNow;
            return Task.CompletedTask;
        }, ct);
        await NotifyAsync(fine, parent, "Chủ xe xác nhận đã nhận tiền hoàn trả", "Nhân viên cần đối chiếu chứng từ trước khi đóng hồ sơ.", true, ct);
    }

    public async Task ReviewPaymentAsync(long id, long actor, string role, ReviewTrafficFinePaymentRequest request, CancellationToken ct)
    {
        var (fine, parent, _) = await LoadAsync(id, request.ExpectedVersion, ct);
        DisputeHandlingRules.EnsureHandler(parent, actor, role);
        await DisputeHandlingRules.EnsureReceivedAsync(parent, actor, role, disputes, ct);
        await DisputeHandlingRules.EnsureEvidenceCompleteAsync(parent, role, disputes, ct);
        if (fine.Status != "PaymentProofSubmitted") throw Invalid("Không có chứng từ đang chờ xác minh.");
        var proof = fine.PaymentProofs.SingleOrDefault(p => p.Id == request.ProofId && p.Status == "Pending")
            ?? throw Invalid("Chứng từ không thuộc hồ sơ hoặc đã được xử lý.");
        var note = Text(request.Note, "kết quả kiểm tra chứng từ", 2000);
        if (request.Accept && fine.PaymentMode == "ReimburseOwner" && !proof.OwnerReceiptConfirmedAt.HasValue)
            throw Invalid("Cần chủ xe xác nhận đã nhận đủ khoản hoàn trả trước khi duyệt chứng từ.");
        await ChangeAsync(fine, parent, actor, role, request.Accept ? "TrafficFinePaymentVerified" : "TrafficFinePaymentRejected", async () => {
            proof.Status = request.Accept ? "Approved" : "Rejected"; proof.ReviewedBy = actor;
            proof.ReviewedAt = DateTime.UtcNow; proof.ReviewNote = note;
            fine.Status = request.Accept ? "Resolved" : "AwaitingPayment";
            if (request.Accept) await CloseAsync(fine, parent, actor, note, ct);
        }, ct);
        await NotifyAsync(fine, parent, request.Accept ? "Đã xác minh hoàn tất phạt nguội" : "Chứng từ chưa được chấp nhận",
            request.Accept ? "Đã ghi nhận hoàn tất dựa trên chứng từ được kiểm tra; không có khoản trừ cọc hoặc ví tự động." : note, true, ct);
    }

    public async Task RejectAsync(long id, long actor, string role, TrafficFineActionRequest request, CancellationToken ct)
    {
        var (fine, parent, _) = await LoadAsync(id, request.ExpectedVersion, ct);
        DisputeHandlingRules.EnsureHandler(parent, actor, role);
        await DisputeHandlingRules.EnsureReceivedAsync(parent, actor, role, disputes, ct);
        await DisputeHandlingRules.EnsureEvidenceCompleteAsync(parent, role, disputes, ct);
        if (fine.Status == "PaymentProofSubmitted") throw Invalid("Cần xử lý chứng từ đang chờ trước khi từ chối hồ sơ.");
        if (role == "Staff" && fine.Status == "AwaitingOwnerRejectionReview")
            throw Invalid("Đã gửi đề xuất từ chối; đang chờ chủ xe phản hồi.");
        var reason = Text(request.Note, "lý do từ chối hồ sơ", 2000);
        if (role == "Staff")
        {
            await ChangeAsync(fine, parent, actor, role, "TrafficFineRejectionProposed", () => {
                fine.Status = "AwaitingOwnerRejectionReview";
                fine.RejectionReason = reason;
                parent.Status = "Investigating";
                return Task.CompletedTask;
            }, ct);
            await NotifyAsync(fine, parent, "Đề xuất từ chối hồ sơ phạt nguội",
                $"Nhân viên đề xuất từ chối hồ sơ với lý do: {reason}. Chủ xe cần xác nhận đồng ý hoặc phản đối để chuyển Admin xem xét.", true, ct);
            return;
        }
        await ChangeAsync(fine, parent, actor, role, "TrafficFineCaseRejected", async () => {
            fine.Status = "Rejected"; fine.RejectionReason = reason;
            await CloseAsync(fine, parent, actor, reason, ct);
        }, ct);
        await NotifyAsync(fine, parent, "Hồ sơ phạt nguội bị từ chối", $"Lý do: {reason}. Đây là kết quả hồ sơ trên MoveVN, không phải hủy thông báo phạt của cơ quan thông báo.", true, ct);
    }

    public async Task RespondRejectionAsync(long id, long actor, RespondTrafficFineRejectionRequest request, CancellationToken ct)
    {
        var (fine, parent, booking) = await LoadAsync(id, request.ExpectedVersion, ct);
        if (actor != booking.OwnerId) throw new AppException(ErrorCode.FORBIDDEN);
        if (fine.Status != "AwaitingOwnerRejectionReview") throw Invalid("Hồ sơ hiện không chờ chủ xe phản hồi kết quả từ chối.");
        if (request.AcceptRejection)
        {
            var reason = string.IsNullOrWhiteSpace(fine.RejectionReason)
                ? "Chủ xe đồng ý từ chối hồ sơ phạt nguội."
                : fine.RejectionReason;
            await ChangeAsync(fine, parent, actor, "Owner", "TrafficFineRejectionAccepted", async () => {
                fine.Status = "Rejected";
                await CloseAsync(fine, parent, actor, reason, ct);
            }, ct);
            await NotifyAsync(fine, parent, "Chủ xe đồng ý từ chối hồ sơ phạt nguội",
                $"Lý do: {reason}. Hồ sơ đã kết thúc trên MoveVN.", true, ct);
            return;
        }
        var objection = Text(request.Note, "lý do phản đối kết quả từ chối", 2000);
        await ChangeAsync(fine, parent, actor, "Owner", "TrafficFineRejectionDisputed", () => {
            fine.Status = "RejectionDisputed";
            parent.Status = "Escalated";
            parent.AdminManaged = true;
            parent.EscalatedBy = actor;
            parent.EscalatedAt = DateTime.UtcNow;
            return Task.CompletedTask;
        }, ct);
        await NotifyAsync(fine, parent, "Chủ xe phản đối kết quả từ chối phạt nguội",
            $"Lý do phản đối: {objection}. Hồ sơ đã được chuyển lên Admin xem xét và quyết định cuối cùng.", true, ct);
    }

    public async Task<TrafficFineCase> PrepareAdminCloseAsync(long disputeId, CancellationToken ct)
    {
        var fine = await fines.GetByDisputeIdAsync(disputeId, ct)
            ?? throw Invalid("Hồ sơ cũ chưa có thông tin phạt nguội cấu trúc. Cần lập hồ sơ mới với đầy đủ chứng từ.");
        if (fine.Status is "Resolved" or "Rejected" or "Closed")
            throw Invalid("Hồ sơ phạt nguội đã kết thúc.");
        if (fine.Status == "PaymentProofSubmitted")
            throw Invalid("Cần xử lý chứng từ thanh toán đang chờ trước khi đóng hồ sơ.");
        return fine;
    }

    private async Task<(TrafficFineCase Fine, Dispute Parent, Booking Booking)> LoadAsync(long id, int version, CancellationToken ct)
    {
        var parent = await disputes.GetByIdAsync(id, ct) ?? throw new NotFoundException("Không tìm thấy hồ sơ.");
        var fine = await fines.GetByDisputeIdAsync(id, ct) ?? throw Invalid("Hồ sơ cũ chưa có thông tin phạt nguội cấu trúc. Cần lập hồ sơ mới với đầy đủ chứng từ.");
        if (version <= 0 || fine.Version != version) throw Invalid("Hồ sơ đã thay đổi, vui lòng tải lại trước khi thao tác.");
        if (parent.Status == "Resolved" || fine.Status is "Resolved" or "Rejected" or "Closed") throw Invalid("Hồ sơ đã kết thúc.");
        var booking = await disputes.GetBookingByIdAsync(parent.BookingId, ct) ?? throw new NotFoundException("Không tìm thấy booking.");
        return (fine, parent, booking);
    }

    private async Task RefreshRentalTimesAsync(TrafficFineCase fine, Booking booking, CancellationToken ct)
    {
        var pickup = await fines.GetConfirmedPickupAtAsync(booking.Id, ct);
        var checkIn = await disputes.GetInspectionReportAsync(booking.Id, "CheckIn", ct);
        var checkOut = await disputes.GetInspectionReportAsync(booking.Id, "CheckOut", ct);
        var rentalStart = pickup ?? checkIn?.CreatedAt ?? booking.StartDate;
        var resolvedReturn = MoveVN.Application.Modules.Bookings.Services.CheckoutReportService.ResolveReturnAt(
            checkOut?.ActualReturnAt, pickup, checkOut?.CreatedAt);
        var rentalEnd = resolvedReturn ?? (booking.Status is "InProgress" or "Returning" ? DateTime.UtcNow : booking.EndDate);
        if (rentalEnd < rentalStart) rentalEnd = rentalStart;
        fine.RentalStartAt = rentalStart;
        fine.RentalEndAt = rentalEnd;
        fine.HasConfirmedRentalTimes = pickup.HasValue && checkOut?.ActualReturnAt is not null;
        var periodStart = rentalStart.AddTicks(-(rentalStart.Ticks % TimeSpan.TicksPerMinute));
        var periodEnd = rentalEnd.Ticks % TimeSpan.TicksPerMinute == 0
            ? rentalEnd
            : rentalEnd.AddTicks(TimeSpan.TicksPerMinute - (rentalEnd.Ticks % TimeSpan.TicksPerMinute));
        fine.MatchesRentalPeriod = fine.ViolationAt >= periodStart && fine.ViolationAt <= periodEnd;
    }

    private async Task CloseAsync(TrafficFineCase fine, Dispute parent, long actor, string reason, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        fine.ResolvedAt = now;
        parent.Status = "Resolved"; parent.Resolution = reason; parent.ResolvedAt = now; parent.ClosedAt = now; parent.ClosedBy = actor;
        if (parent.ReportId.HasValue) {
            var report = await disputes.GetReportByIdAsync(parent.ReportId.Value, ct);
            if (report is not null) { report.Status = "Closed"; disputes.UpdateReport(report); }
        }
    }

    private async Task ChangeAsync(TrafficFineCase fine, Dispute parent, long actor, string role, string action, Func<Task> change, CancellationToken ct)
    {
        var before = JsonSerializer.Serialize(new { fine.Status, fine.Version });
        var wasAdminManaged = DisputeHandlingRules.IsAdminManaged(parent);
        await disputes.ExecuteInTransactionAsync(async innerCt => {
            await change();
            if (role == "Staff") parent.AssignedStaffId ??= actor;
            if (role == "Admin") parent.AdminManaged = true;
            fine.UpdatedAt = DateTime.UtcNow; parent.UpdatedAt = fine.UpdatedAt; parent.IsTrafficFine = true;
            disputes.Update(parent);
            await disputes.SaveChangesAsync(innerCt);
            await disputes.AddAuditLogAsync(new AuditLog {
                ActorId = actor, ActorRole = role, Action = action, EntityType = "Dispute", EntityId = parent.Id,
                OldValue = before, NewValue = JsonSerializer.Serialize(new { fine.Status, fine.Version, fine.Amount, fine.PaymentMode, note = fine.VerificationNote, fine.CustomerResponse, fine.RejectionReason,
                    proofs = fine.PaymentProofs.Select(p => new { p.Id, p.Status, p.Amount, p.TransactionReference, p.OwnerReceiptConfirmedAt, p.ReviewedBy, p.ReviewedAt, p.ReviewNote }) }),
                CreatedAt = DateTime.UtcNow,
            }, innerCt);
            await disputes.SaveChangesAsync(innerCt);
        }, ct);
        if (role == "Admin" && !wasAdminManaged && parent.Status != "Resolved" && parent.AssignedStaffId is long previousStaff && previousStaff != actor)
        {
            try
            {
                await notifications.CreateAsync(new CreateNotificationRequest {
                    UserId = previousStaff, Type = "TrafficFine", Title = "Admin đã tiếp nhận hồ sơ phạt nguội",
                    Body = "Admin tiếp tục xử lý hồ sơ. Bạn có thể theo dõi tiến trình và kết quả.", Channel = "InApp",
                    DataJson = JsonSerializer.Serialize(new { disputeId = parent.Id, bookingId = parent.BookingId, targetPath = $"/staff/disputes?disputeId={parent.Id}" }),
                    DeduplicationKey = $"traffic-fine:{fine.Id}:v{fine.Version}:admin-takeover:{previousStaff}",
                }, ct);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            { logger.LogWarning(exception, "Không gửi được thông báo tiếp quản hồ sơ phạt nguội {FineId}", fine.Id); }
        }
    }

    public async Task NotifyAsync(TrafficFineCase fine, Dispute parent, string title, string body, bool includeStaff, CancellationToken ct)
    {
        var booking = await disputes.GetBookingByIdAsync(parent.BookingId, ct);
        if (booking is null) return;
        var recipients = new List<long> { booking.CustomerId, booking.OwnerId };
        var adminIds = includeStaff ? await disputes.GetAdminUserIdsAsync(ct) : [];
        if (includeStaff) recipients.AddRange(DisputeHandlingRules.NotificationHandlers(parent, await disputes.GetStaffUserIdsAsync(ct), adminIds));
        foreach (var userId in recipients.Where(id => id > 0).Distinct()) {
            try {
                var prefix = userId == booking.CustomerId ? "customer" : userId == booking.OwnerId ? "owner" : adminIds.Contains(userId) ? "admin" : "staff";
                await notifications.CreateAsync(new CreateNotificationRequest {
                    UserId = userId, Type = "TrafficFine", Title = title, Body = body, Channel = "InApp",
                    DataJson = JsonSerializer.Serialize(new { disputeId = parent.Id, bookingId = booking.Id, targetPath = $"/{prefix}/disputes?disputeId={parent.Id}" }),
                    DeduplicationKey = $"traffic-fine:{fine.Id}:v{fine.Version}:{title}:{userId}",
                }, ct);
            } catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Không gửi được thông báo hồ sơ phạt nguội {FineId}", fine.Id); }
        }
    }

    public async Task SendRemindersAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        long afterId = 0;
        while (true) {
            var batch = await fines.GetReminderBatchAsync(now.AddHours(24), afterId, 50, ct);
            if (batch.Count == 0) return;
            foreach (var fine in batch) {
                var parent = await disputes.GetByIdAsync(fine.DisputeId, ct);
                if (parent is null || parent.Status == "Resolved") continue;
                var dateKey = now.AddHours(7).ToString("yyyyMMdd");
                await NotifyAsync(fine, parent, $"Nhắc hồ sơ phạt nguội {dateKey}",
                    fine.Status == "PaymentProofSubmitted" ? "Chứng từ đang chờ nhân viên xác minh; vui lòng đối chiếu để cập nhật kết quả trước hạn xử lý."
                    : fine.DueAt < now ? "Hồ sơ đã quá hạn xử lý. Vui lòng phản hồi hoặc bổ sung chứng từ; chưa tự phát sinh khoản trừ tiền." : "Hồ sơ sắp đến hạn xử lý. Vui lòng kiểm tra trách nhiệm và chứng từ thanh toán.", true, ct);
            }
            afterId = batch[^1].Id;
        }
    }

    public static TrafficFineResponse Map(TrafficFineCase f) => new() {
        Id = f.Id, Version = f.Version, NoticeNumber = f.NoticeNumber, IssuingAuthority = f.IssuingAuthority,
        LicensePlate = f.LicensePlate, ViolationAt = f.ViolationAt, DueAt = f.DueAt, Amount = f.Amount,
        PaymentMode = f.PaymentMode, OwnerPaidAt = f.OwnerPaidAt, OwnerPaymentEvidenceUrls = f.OwnerPaymentEvidenceUrls,
        Status = f.Status, IsOverdue = f.VerifiedAt.HasValue && f.DueAt < DateTime.UtcNow && f.Status is "AwaitingCustomerResponse" or "AwaitingPayment" or "ResponsibilityDisputed",
        RentalStartAt = f.RentalStartAt, RentalEndAt = f.RentalEndAt < f.RentalStartAt ? f.RentalStartAt : f.RentalEndAt, HasConfirmedRentalTimes = f.HasConfirmedRentalTimes,
        MatchesRentalPeriod = f.MatchesRentalPeriod, VerifiedAt = f.VerifiedAt, VerifiedBy = f.VerifiedBy,
        VerificationNote = f.VerificationNote, CustomerRespondedAt = f.CustomerRespondedAt, CustomerResponse = f.CustomerResponse,
        RejectionReason = f.RejectionReason, ResolvedAt = f.ResolvedAt, PaymentProofs = f.PaymentProofs.OrderByDescending(p => p.Id).ToList(),
    };
    private static string NormalizePlate(string value) => Regex.Replace(value.ToUpperInvariant(), "[^A-Z0-9]", "");
    private static DateTime ToUtc(DateTime value)
    {
        if (value == default) throw Invalid("Cần nhập thời điểm đầy đủ cho hồ sơ phạt nguội.");
        try { return RentalAvailabilityRules.InputToUtc(value); }
        catch (ArgumentException) { throw Invalid("Thời điểm không hợp lệ."); }
    }
    private static string Text(string? value, string field, int max) {
        var text = value?.Trim() ?? "";
        if (text.Length == 0 || text.Length > max) throw Invalid($"Cần nhập {field} hợp lệ (tối đa {max} ký tự).");
        return text;
    }
    private static void Money(decimal amount) { if (amount <= 0m || amount > 999999999999999999m || amount != decimal.Truncate(amount)) throw Invalid("Số tiền phải là số nguyên VND lớn hơn 0 và không vượt giới hạn lưu trữ."); }
    private static void RequireEvidence(string? urls) {
        var entries = (urls ?? "").Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (entries.Length is < 1 or > 6 || entries.Any(url => !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps))
            throw Invalid("Cần từ 1 đến 6 ảnh chứng từ đã tải lên hệ thống.");
    }
    private static ValidationException Invalid(string message) => new([message]);
}
