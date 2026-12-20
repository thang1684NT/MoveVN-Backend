using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Disputes.Services;

public class DisputeService : IDisputeService
{
    private const int MaxPageSize = 50;
    private static readonly string[] ReportTypes = ["Damage", "Payment", "LateReturn", "Accident", "TrafficFine", "Other"];
    private static readonly string[] EvidenceTargets = ["Customer", "Owner", "Both"];
    private readonly IDisputeRepository _repository;
    private readonly INotificationService _notificationService;
    private readonly TrafficFineService? _trafficFines;
    private readonly MoveVN.Application.Modules.SystemConfigs.Interfaces.ISystemConfigService? _config;
    private readonly ILogger<DisputeService> _logger;

    public DisputeService(IDisputeRepository repository, INotificationService notificationService, IBookingWalletService walletService, CheckoutReportService? checkout = null, TrafficFineService? trafficFines = null, MoveVN.Application.Modules.SystemConfigs.Interfaces.ISystemConfigService? config = null, ILogger<DisputeService>? logger = null)
    {
        _repository = repository;
        _notificationService = notificationService;
        // Keep constructor compatibility for existing composition roots. Dispute
        // proposals never read wallets, collect/refund money or apply checkout fees.
        _trafficFines = trafficFines;
        _config = config;
        _logger = logger ?? NullLogger<DisputeService>.Instance;
    }

    public async Task<DisputeDetailResponse> CreateAsync(CreateDisputeRequest request, long userId, string actorRole, CancellationToken cancellationToken = default)
    {
        var booking = await _repository.GetBookingByIdAsync(request.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");

        if (booking.CustomerId != userId && booking.OwnerId != userId)
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        var reportType = Normalize(request.ReportType, ReportTypes, "");
        if (reportType.Length == 0)
            throw new ValidationException(["Loại vấn đề không hợp lệ."]);
        if (reportType != "TrafficFine" && await _repository.HasOpenDisputeForBookingAsync(booking.Id, cancellationToken))
        {
            throw new ValidationException(["Booking này đã có tranh chấp đang xử lý."]);
        }

        var now = DateTime.UtcNow;
        var pendingCheckOutReport = booking.Status == "Returning"
            ? await _repository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken)
            : null;
        if (reportType != "TrafficFine" && pendingCheckOutReport is { RequiresRevision: true })
            throw new ValidationException(["Biên bản trả xe đang chờ chủ xe lập lại. Vui lòng đợi chủ xe cập nhật biên bản mới trước khi mở tranh chấp."]);
        var pendingCheckout = pendingCheckOutReport is not null;
        if (reportType == "TrafficFine" ? booking.Status is not ("InProgress" or "Returning" or "Returned" or "Completed")
            : booking.Status != "Completed" && booking.Status != "Returned" && !pendingCheckout)
            throw new ValidationException(["Chỉ có thể tạo tranh chấp cho booking đã hoàn tất hoặc đã trả xe."]);
        if (reportType == "Payment" && (request.PaymentScope is not ("BookingDeposit" or "PlatformCommission")
            || !await _repository.HasPlatformPaymentAsync(booking.Id, request.PaymentScope, cancellationToken)))
            throw new ValidationException(["Chỉ tiếp nhận khoản cọc booking hoặc phí đã ghi nhận qua nền tảng. Tiền thế chấp và tiền thuê còn lại do hai bên giải quyết trực tiếp."]);
        if (reportType != "TrafficFine" && !pendingCheckout)
        {
            var completedAt = booking.CompletedAt ?? booking.ReturnedAt;
            if (reportType == "Damage" || !completedAt.HasValue)
            {
                var checkOut = await _repository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken);
                if (reportType == "Damage" && checkOut is null)
                    throw new ValidationException(["Tranh chấp hư hại xe cần có biên bản trả xe."]);
                completedAt ??= checkOut?.CreatedAt;
            }
            if (!completedAt.HasValue)
                throw new ValidationException(["Không xác định được thời điểm hoàn tất trả xe để kiểm tra hạn tạo tranh chấp."]);
            if (!DisputeWorkflowRules.IsDisputeWindowOpen(completedAt.Value, now))
                throw new ValidationException(["Chỉ có thể tạo tranh chấp trong vòng 48 giờ kể từ khi hoàn tất trả xe, trừ phạt nguội."]);
        }
        var report = new Report
        {
            BookingId = booking.Id,
            ReporterId = userId,
            ReportType = reportType,
            Description = RequireText(request.Description, "Vui lòng nhập mô tả sự việc."),
            EvidenceUrls = ValidateEvidenceUrls(request.EvidenceUrls),
            Status = "Open",
            CreatedAt = now
        };

        TrafficFineCase? fine = null;
        if (reportType == "TrafficFine")
            fine = await (_trafficFines ?? throw new ValidationException(["Chưa cấu hình xử lý phạt nguội."]))
                .PrepareAsync(booking, request.TrafficFine, report.EvidenceUrls, userId, cancellationToken);
        Dispute dispute = null!;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            if (fine is null) booking.UpdatedAt = now; // Monetary disputes serialize with checkout/settlement.
            await _repository.AddReportAsync(report, ct);
            await _repository.SaveChangesAsync(ct);

            dispute = new Dispute
            {
                BookingId = booking.Id,
                IsTrafficFine = fine is not null,
                ReportId = report.Id,
                OpenedBy = userId,
                Status = "Open",
                CompensationDirection = "NoCompensation",
                SettlementMethod = "ExternalOnly",
                PaymentScope = reportType == "Payment" ? request.PaymentScope : null,
                UpdatedAt = now,
                CreatedAt = now
            };

            await _repository.AddDisputeAsync(dispute, ct);
            await _repository.SaveChangesAsync(ct);
            if (fine is not null)
            {
                fine.DisputeId = dispute.Id;
                await _trafficFines!.AddAsync(fine, ct);
                await _repository.SaveChangesAsync(ct);
            }
            await AddAuditAsync(dispute.Id, userId, actorRole, "DisputeCreated", null, JsonSerializer.Serialize(new
            {
                bookingId = booking.Id,
                reportId = report.Id,
                report.ReportType,
                trafficFine = fine is null ? null : TrafficFineService.Map(fine)
            }), ct);
        }, cancellationToken);

        if (fine is not null)
        {
            await _trafficFines!.NotifyAsync(fine, dispute, "Hồ sơ phạt nguội mới", "Hồ sơ đang chờ kiểm tra thông báo và thời gian thuê; chưa xác nhận trách nhiệm hoặc thanh toán.", true, cancellationToken);
            return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
        }
        await NotifyStaffAsync(dispute, "Tranh chấp mới", $"Booking {booking.BookingCode} vừa có tranh chấp mới.", cancellationToken);
        var newDisputeOtherParty = OtherPartyId(booking, userId);
        await NotifyUserAsync(newDisputeOtherParty, dispute, "Booking có tranh chấp mới", $"Booking {booking.BookingCode} vừa được mở tranh chấp.", newDisputeOtherParty == booking.CustomerId ? "customer" : "owner", cancellationToken);

        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    public async Task<PagedResult<DisputeListItem>> GetMineAsync(long userId, DisputeListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizePaging(request);
        var (items, totalCount) = await _repository.GetUserDisputesAsync(userId, request, cancellationToken);
        return ToPagedResult(items, totalCount, request);
    }

    public async Task<PagedResult<DisputeListItem>> GetStaffQueueAsync(DisputeListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizePaging(request);
        var (items, totalCount) = await _repository.GetStaffQueueAsync(request, cancellationToken);
        return ToPagedResult(items, totalCount, request);
    }

    public async Task<DisputeDetailResponse> GetByIdAsync(long id, long userId, bool isStaffOrAdmin, CancellationToken cancellationToken = default)
    {
        var detail = await GetDetailOrThrowAsync(id, cancellationToken);
        if (!isStaffOrAdmin && detail.CustomerId != userId && detail.OwnerId != userId)
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        return detail;
    }

    public async Task<DisputeDetailResponse> MarkInvestigatingAsync(long id, long staffId, string actorRole, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        DisputeHandlingRules.EnsureHandler(dispute, staffId, actorRole);
        EnsureStatus(dispute, actorRole == "Admin"
            ? ["Open", "Investigating", "Escalated", "NeedMoreEvidence", "DecisionIssued", "AwaitingExternalSettlement"]
            : ["Open", "Investigating", "NeedMoreEvidence"], "Không thể tiếp nhận xử lý ở trạng thái hiện tại.");
        if (actorRole == "Admin" ? await _repository.HasAdminReceivedAsync(id, staffId, cancellationToken)
            : dispute.Status is "Investigating" or "NeedMoreEvidence" && dispute.AssignedStaffId == staffId)
            return await GetDetailOrThrowAsync(id, cancellationToken);
        var oldStatus = dispute.Status;
        if (dispute.Status is "Open" or "Escalated") dispute.Status = "Investigating";
        dispute.AdminManaged |= actorRole == "Admin";
        if (actorRole == "Staff") dispute.AssignedStaffId ??= staffId;
        dispute.UpdatedAt = DateTime.UtcNow;

        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, staffId, actorRole, "DisputeInvestigating", oldStatus, dispute.Status, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Tranh chấp đang được xử lý", actorRole == "Admin" ? "Admin đã tiếp nhận và đang xem xét hồ sơ." : "Nhân viên phụ trách đã bắt đầu xác minh hồ sơ.", cancellationToken);
        if (actorRole == "Admin" && dispute.AssignedStaffId is long previousStaff && previousStaff != staffId)
            await NotifyUserAsync(previousStaff, dispute, "Admin đã tiếp nhận tranh chấp", "Admin tiếp tục xử lý hồ sơ. Bạn có thể theo dõi tiến trình và kết quả.", "staff", cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> RequestMoreEvidenceAsync(long id, long staffId, string actorRole, RequestMoreEvidenceRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        DisputeHandlingRules.EnsureHandler(dispute, staffId, actorRole);
        await DisputeHandlingRules.EnsureReceivedAsync(dispute, staffId, actorRole, _repository, cancellationToken);
        EnsureStatus(dispute, actorRole == "Admin"
            ? ["Open", "Investigating", "NeedMoreEvidence", "Escalated", "DecisionIssued", "AwaitingExternalSettlement"]
            : ["Open", "Investigating", "NeedMoreEvidence"], "Không thể yêu cầu bằng chứng ở trạng thái hiện tại.");
        if (dispute.Status == "Escalated" && actorRole != "Admin")
        {
            throw new ValidationException(["Only admin can request evidence for an escalated dispute."]);
        }
        EnsureFresh(dispute, request.UpdatedAt);

        var requestedFrom = Normalize(request.RequestedFrom, EvidenceTargets, "");
        if (requestedFrom.Length == 0)
        {
            throw new ValidationException(["Chọn khách thuê, chủ xe hoặc cả hai bên."]);
        }

        var oldStatus = dispute.Status;
        var wasAdminManaged = DisputeHandlingRules.IsAdminManaged(dispute);
        dispute.Status = "NeedMoreEvidence";
        dispute.AdminManaged |= actorRole == "Admin";
        if (actorRole == "Staff") dispute.AssignedStaffId ??= staffId;
        dispute.EvidenceRequestedFrom = requestedFrom;
        dispute.EvidenceRequestMessage = RequireText(request.Message, "Vui lòng nhập nội dung yêu cầu bổ sung.");
        dispute.EvidenceRequestedAt = DateTime.UtcNow;
        dispute.EvidenceRespondedAt = null;
        dispute.UpdatedAt = DateTime.UtcNow;

        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, staffId, actorRole, "DisputeNeedMoreEvidence", oldStatus, JsonSerializer.Serialize(new
            {
                dispute.EvidenceRequestedFrom,
                dispute.EvidenceRequestMessage
            }), ct);
        }, cancellationToken);
        await NotifyEvidenceTargetsAsync(dispute, requestedFrom, "Cần bổ sung bằng chứng", dispute.EvidenceRequestMessage, cancellationToken);
        if (actorRole == "Admin" && !wasAdminManaged && dispute.AssignedStaffId is long previousStaff && previousStaff != staffId)
            await NotifyUserAsync(previousStaff, dispute, "Admin đã tiếp nhận tranh chấp", "Admin đã yêu cầu bổ sung bằng chứng và sẽ tiếp tục xử lý hồ sơ.", "staff", cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> AddEvidenceAsync(long id, long userId, string actorRole, AddDisputeEvidenceRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        EnsureNotResolved(dispute);
        EnsureFresh(dispute, request.UpdatedAt);
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");

        if (booking.CustomerId != userId && booking.OwnerId != userId)
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        if (dispute.Status != "NeedMoreEvidence")
        {
            throw new ValidationException(["Tranh chấp hiện không chờ bổ sung bằng chứng."]);
        }

        if (!IsRequestedParty(dispute.EvidenceRequestedFrom, booking, userId))
        {
            throw new ValidationException(["Bạn không phải bên được yêu cầu bổ sung bằng chứng."]);
        }

        var message = NormalizeNullable(request.Message) ?? string.Empty;
        var evidenceUrls = ValidateEvidenceUrls(request.EvidenceUrls);
        if (message.Length == 0 && evidenceUrls is null)
            throw new ValidationException(["Cần có nội dung phản hồi hoặc ít nhất một ảnh mới."]);
        var submissionRole = booking.CustomerId == userId ? "Customer" : "Owner";
        var oldStatus = dispute.Status;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            await _repository.AddEvidenceSubmissionAsync(new DisputeEvidenceSubmission
            {
                DisputeId = dispute.Id,
                SubmittedBy = userId,
                SubmittedRole = submissionRole,
                Message = message,
                EvidenceUrls = evidenceUrls,
                CreatedAt = DateTime.UtcNow
            }, ct);
            var previousSubmissions = (await _repository.GetEvidenceSubmissionsAsync(dispute.Id, ct))
                .Where(item => !dispute.EvidenceRequestedAt.HasValue || item.CreatedAt >= dispute.EvidenceRequestedAt.Value)
                .ToList();
            var respondedRoles = DisputeHandlingRules.EvidenceRespondedRoles(dispute.EvidenceRequestedAt, previousSubmissions);
            respondedRoles.Add(submissionRole);
            var allRequestedPartiesResponded = DisputeWorkflowRules.HaveAllRequestedPartiesResponded(dispute.EvidenceRequestedFrom, respondedRoles);
            dispute.Status = allRequestedPartiesResponded ? (dispute.AdminManaged || dispute.EscalatedAt.HasValue ? "Escalated" : "Investigating") : "NeedMoreEvidence";
            dispute.EvidenceRespondedAt = allRequestedPartiesResponded ? DateTime.UtcNow : null;
            dispute.UpdatedAt = DateTime.UtcNow;

            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, userId, actorRole, "DisputeEvidenceSubmitted", oldStatus, JsonSerializer.Serialize(new
            {
                message,
                evidenceUrls
            }), ct);
        }, cancellationToken);

        await NotifyStaffAsync(dispute, "Đã bổ sung bằng chứng", "Hồ sơ có bằng chứng mới.", cancellationToken);
        var evidenceOtherParty = OtherPartyId(booking, userId);
        await NotifyUserAsync(evidenceOtherParty, dispute, "Đã bổ sung bằng chứng", "Bên còn lại đã gửi phản hồi bằng chứng. Mở hồ sơ để xem trạng thái mới.", evidenceOtherParty == booking.CustomerId ? "customer" : "owner", cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> ResolveAsync(long id, long actorId, string actorRole, ResolveDisputeRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        await EnsureNotTrafficFineAsync(dispute, cancellationToken);
        DisputeHandlingRules.EnsureHandler(dispute, actorId, actorRole);
        await DisputeHandlingRules.EnsureReceivedAsync(dispute, actorId, actorRole, _repository, cancellationToken);
        EnsureFresh(dispute, request.UpdatedAt);
        await DisputeHandlingRules.EnsureEvidenceCompleteAsync(dispute, actorRole, _repository, cancellationToken);
        if (actorRole != "Admin")
            EnsureStatus(dispute, ["Investigating", "NeedMoreEvidence"], "Cần bắt đầu điều tra trước khi ghi nhận kết quả.");
        var report = dispute.ReportId.HasValue ? await _repository.GetReportByIdAsync(dispute.ReportId.Value, cancellationToken) : null;
        if (request.CheckoutAdjustment is not null)
            throw new ValidationException(["Tranh chấp chỉ ghi nhận đề xuất để hai bên tự thỏa thuận. Nhập số tiền tham khảo và nội dung đề xuất; không điều chỉnh hoặc hoàn phụ phí qua ví."]);
        DisputeCompensationAllocation.Normalize(request);
        DisputeWorkflowRules.ValidateResolution(report?.ReportType ?? "Other", request.CompensationDirection, request.CompensationAmount, request.PaymentAdjustmentNote);
        var settlementBreakdown = DisputeSettlementCalculator.Calculate(request.CompensationDirection, "ExternalOnly", request.CompensationAmount ?? 0m, 0m);
        var oldStatus = dispute.Status;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            ApplyDecision(dispute, request, actorId, actorRole == "Admin", "ExternalOnly", settlementBreakdown);
            if (actorRole == "Staff") dispute.AssignedStaffId ??= actorId;
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, actorId, actorRole, "DisputeDecisionIssued", oldStatus, JsonSerializer.Serialize(new {
                dispute.Status, dispute.Resolution, dispute.CompensationDirection, dispute.CompensationAmount, dispute.CompensationTotalAmount,
                dispute.CustomerResponsibilityPercent, dispute.OwnerResponsibilityPercent, dispute.SettlementMethod, dispute.PlatformSettledAmount, dispute.ExternalSettlementAmount, dispute.PaymentAdjustmentNote, dispute.ContactAuthoritiesIfUnresolved
            }), ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Đề xuất xử lý tranh chấp", $"{dispute.Resolution}\nĐây là phương án tham khảo. Hai bên xác nhận đồng ý và tự thanh toán bên ngoài MoveVN.", cancellationToken);
        if (actorRole == "Admin")
        {
            await NotifyStaffAsync(dispute, "Admin đã xử lý tranh chấp", dispute.Resolution!, cancellationToken);
            if (dispute.Status != "Resolved" && dispute.AssignedStaffId is long originalStaff && originalStaff != actorId)
                await NotifyUserAsync(originalStaff, dispute, "Admin đã xử lý tranh chấp", dispute.Resolution!, "staff", cancellationToken);
        }
        return await GetDetailOrThrowAsync(id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> EscalateAsync(long id, long staffId, string actorRole, ResolveDisputeRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        EnsureNotResolved(dispute);
        EnsureFresh(dispute, request.UpdatedAt);
        var review = request.RequestAdminReview;
        if (review != DisputeHandlingRules.IsAdminManaged(dispute))
            throw new ValidationException(["Vui lòng kiểm tra lại người phụ trách hồ sơ trước khi gửi phản hồi."]);
        if (review && (actorRole is not ("Customer" or "Owner") || !request.UpdatedAt.HasValue))
            throw new ValidationException(["Chỉ khách thuê và chủ xe được phản hồi phương án hiện tại của Admin."]);
        EnsureStatus(dispute, ["Open", "Investigating", "NeedMoreEvidence", "DecisionIssued"], "Không thể chuyển Admin ở trạng thái hiện tại.");
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");
        if (actorRole != "Staff" && booking.CustomerId != staffId && booking.OwnerId != staffId)
            throw new AppException(ErrorCode.FORBIDDEN);
        if (review)
        {
            await EnsureNotTrafficFineAsync(dispute, cancellationToken);
            if (booking.CustomerId == staffId ? dispute.CustomerAccepted : dispute.OwnerAccepted)
                throw new ValidationException(["Bạn đã đồng ý với phương án này."]);
        }
        if (actorRole == "Staff") DisputeHandlingRules.EnsureHandler(dispute, staffId, actorRole);
        var report = dispute.ReportId.HasValue ? await _repository.GetReportByIdAsync(dispute.ReportId.Value, cancellationToken) : null;
        if (dispute.IsTrafficFine || report?.ReportType == "TrafficFine")
        {
            var detail = await GetDetailOrThrowAsync(id, cancellationToken);
            if (dispute.Status != "Investigating" || detail.TrafficFine?.Status != "ResponsibilityDisputed"
                || !detail.TrafficFine.VerifiedAt.HasValue || string.IsNullOrWhiteSpace(detail.TrafficFine.VerificationNote))
                throw new ValidationException(["Nhân viên phải tiếp nhận và xác minh hồ sơ phạt nguội trước. Chỉ chuyển Admin khi khách đã phản đối trách nhiệm và đã hoàn tất bổ sung bằng chứng."]);
        }
        else if (dispute.Status != "DecisionIssued" || !DisputeHandlingRules.HasRecordedProposal(dispute))
            throw new ValidationException(["Nhân viên phải hoàn tất đối chiếu và ghi nhận phương án xử lý trước khi chuyển Admin."]);
        if (actorRole == "Staff")
        {
            await DisputeHandlingRules.EnsureReceivedAsync(dispute, staffId, actorRole, _repository, cancellationToken);
            if (!request.AgreementFailed)
                throw new ValidationException(["Xác nhận đã trao đổi phương án với hai bên nhưng chưa đạt được thỏa thuận trước khi chuyển Admin."]);
        }
        var reason = RequireText(request.Resolution, "Vui lòng nhập lý do chuyển Admin.");
        var oldStatus = dispute.Status;
        dispute.Status = review ? "Investigating" : "Escalated";
        dispute.AdminManaged = true;
        if (!review)
        {
            dispute.EscalatedBy = staffId;
            dispute.EscalatedAt = DateTime.UtcNow;
        }
        dispute.UpdatedAt = DateTime.UtcNow;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, staffId, actorRole, review ? "DisputeReviewRequested" : "DisputeEscalated", oldStatus, reason, ct);
        }, cancellationToken);
        await NotifyAdminsAsync(dispute, "Tranh chấp cần Admin xử lý", reason, cancellationToken);
        var title = review ? "Đề nghị Admin xem xét lại phương án" : "Tranh chấp đã chuyển Admin";
        await NotifyParticipantsAsync(dispute, title, reason, cancellationToken);
        if (dispute.AssignedStaffId is long assignedStaff && assignedStaff != staffId)
            await NotifyUserAsync(assignedStaff, dispute, title, reason, "staff", cancellationToken);
        return await GetDetailOrThrowAsync(id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> AdminOverrideAsync(long id, long adminId, string actorRole, ResolveDisputeRequest request, CancellationToken cancellationToken = default)
    {
        if (actorRole != "Admin") throw new AppException(ErrorCode.FORBIDDEN);
        return await ResolveAsync(id, adminId, actorRole, request, cancellationToken);
    }

    public async Task<DisputeDetailResponse> AcceptResolutionAsync(long id, long userId, string actorRole, ConfirmExternalSettlementRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        await EnsureNotTrafficFineAsync(dispute, cancellationToken);
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");
        if (booking.CustomerId != userId && booking.OwnerId != userId)
            throw new AppException(ErrorCode.FORBIDDEN);
        if (booking.CustomerId == userId ? dispute.CustomerAccepted : dispute.OwnerAccepted)
            return await GetDetailOrThrowAsync(id, cancellationToken);
        EnsureStatus(dispute, ["DecisionIssued"], "Tranh chấp hiện không chờ xác nhận kết quả.");
        EnsureFresh(dispute, request.UpdatedAt);
        UseExternalSettlement(dispute);
        var now = DateTime.UtcNow;
        if (booking.CustomerId == userId) { dispute.CustomerAccepted = true; dispute.CustomerAcceptedAt = now; }
        else { dispute.OwnerAccepted = true; dispute.OwnerAcceptedAt = now; }
        var oldStatus = dispute.Status;
        if (dispute.CustomerAccepted && dispute.OwnerAccepted)
        {
            if (dispute.ExternalSettlementAmount > 0) dispute.Status = "AwaitingExternalSettlement";
            else CloseDispute(dispute, userId, null, now);
        }
        dispute.UpdatedAt = now;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            await CloseReportIfResolvedAsync(dispute, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, userId, actorRole, "DisputeResultAccepted", oldStatus, dispute.Status, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Đã ghi nhận chấp nhận kết quả", "Trạng thái hồ sơ đã được cập nhật.", cancellationToken);
        await NotifyStaffAsync(dispute, dispute.Status == "Resolved" ? "Tranh chấp đã đóng" : "Đã ghi nhận chấp nhận kết quả", dispute.Status == "Resolved" ? "Hai bên đã chấp nhận kết quả." : "Hồ sơ có xác nhận kết quả mới. Kiểm tra phản hồi và bước quyết toán tiếp theo.", cancellationToken);
        return await GetDetailOrThrowAsync(id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> ConfirmExternalSettlementAsync(long id, long userId, string actorRole, ConfirmExternalSettlementRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        await EnsureNotTrafficFineAsync(dispute, cancellationToken);
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");
        var confirmationRole = actorRole;
        if (booking.CustomerId == userId)
        {
            if (dispute.CustomerExternalConfirmed)
            {
                return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
            }
            confirmationRole = "Customer";
        }
        else if (booking.OwnerId == userId)
        {
            if (dispute.OwnerExternalConfirmed)
            {
                return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
            }
            confirmationRole = "Owner";
        }
        else
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        EnsureStatus(dispute, ["AwaitingExternalSettlement"], "Tranh chấp hiện không chờ xác nhận quyết toán.");
        EnsureFresh(dispute, request.UpdatedAt);
        UseExternalSettlement(dispute);
        var now = DateTime.UtcNow;
        if (confirmationRole == "Customer")
        {
            dispute.CustomerExternalConfirmed = true;
            dispute.CustomerExternalConfirmedAt = now;
        }
        else
        {
            dispute.OwnerExternalConfirmed = true;
            dispute.OwnerExternalConfirmedAt = now;
        }

        var oldStatus = dispute.Status;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            if (dispute.CustomerExternalConfirmed && dispute.OwnerExternalConfirmed)
            {
                CloseDispute(dispute, userId, null, now);
            }
            dispute.UpdatedAt = now;
            await CloseReportIfResolvedAsync(dispute, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, userId, confirmationRole, "ExternalSettlementConfirmed", oldStatus, dispute.Status, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Đã ghi nhận quyết toán", "Đã lưu xác nhận thanh toán trực tiếp giữa hai bên.", cancellationToken);
        await NotifyStaffAsync(dispute, dispute.Status == "Resolved" ? "Tranh chấp đã đóng" : "Đã ghi nhận xác nhận quyết toán", dispute.Status == "Resolved" ? "Hai bên đã xác nhận quyết toán." : "Một bên đã xác nhận quyết toán. Hồ sơ vẫn chờ bên còn lại.", cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    internal static bool CanWithdraw(Dispute dispute, long customerId)
        => dispute.OpenedBy == customerId && !dispute.IsTrafficFine && dispute.Status == "Open"
            && !dispute.AssignedStaffId.HasValue && !dispute.AdminManaged && !dispute.DecidedBy.HasValue;

    public async Task<DisputeDetailResponse> WithdrawAsync(long id, long customerId, DateTime updatedAt, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken);
        if (booking?.CustomerId != customerId || dispute.OpenedBy != customerId)
            throw new ValidationException(["Chỉ khách thuê đã mở tranh chấp mới có thể hủy."]);
        await EnsureNotTrafficFineAsync(dispute, cancellationToken);
        EnsureFresh(dispute, updatedAt);
        if (!CanWithdraw(dispute, customerId))
            throw new ValidationException(["Chỉ có thể hủy tranh chấp chưa được tiếp nhận."]);

        const string reason = "Khách thuê đã hủy tranh chấp trước khi tiếp nhận.";
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTime.UtcNow;
            booking.UpdatedAt = now;
            dispute.Resolution = reason;
            CloseDispute(dispute, customerId, null, now);
            await CloseReportIfResolvedAsync(dispute, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, customerId, "Customer", "DisputeWithdrawn", "Open", reason, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Đã hủy tranh chấp", reason, cancellationToken);
        await NotifyStaffAsync(dispute, "Đã hủy tranh chấp", reason, cancellationToken);
        return await GetDetailOrThrowAsync(id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> AdminCloseAsync(long id, long adminId, AdminCloseDisputeRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        DisputeHandlingRules.EnsureHandler(dispute, adminId, "Admin");
        await DisputeHandlingRules.EnsureReceivedAsync(dispute, adminId, "Admin", _repository, cancellationToken);
        EnsureFresh(dispute, request.UpdatedAt);
        EnsureNotResolved(dispute);

        var report = dispute.ReportId.HasValue ? await _repository.GetReportByIdAsync(dispute.ReportId.Value, cancellationToken) : null;
        var isTrafficFine = dispute.IsTrafficFine || report?.ReportType == "TrafficFine";
        TrafficFineCase? trafficFine = null;
        if (isTrafficFine)
        {
            trafficFine = await (_trafficFines ?? throw new ValidationException(["Chưa cấu hình xử lý phạt nguội."]))
                .PrepareAdminCloseAsync(dispute.Id, cancellationToken);
        }

        var reason = RequireText(request.Reason, "Vui lòng nhập lý do đóng hồ sơ.");
        var oldStatus = dispute.Status;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            var now = DateTime.UtcNow;
            CloseDispute(dispute, adminId, reason, now);
            if (trafficFine is not null)
            {
                trafficFine.Status = "Closed";
                trafficFine.ResolvedAt = now;
                trafficFine.UpdatedAt = now;
                dispute.Resolution = reason;
                dispute.IsTrafficFine = true;
            }
            await CloseReportIfResolvedAsync(dispute, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, adminId, "Admin", "DisputeAdminClosed", oldStatus, reason, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Tranh chấp đã được đóng", reason, cancellationToken);
        await NotifyStaffAsync(dispute, "Tranh chấp đã được đóng", reason, cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    private async Task<Dispute> GetMutableOrThrowAsync(long id, CancellationToken cancellationToken)
        => await _repository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Dispute not found.");

    private async Task EnsureNotTrafficFineAsync(Dispute dispute, CancellationToken ct)
    {
        var report = dispute.ReportId.HasValue ? await _repository.GetReportByIdAsync(dispute.ReportId.Value, ct) : null;
        if (dispute.IsTrafficFine || report?.ReportType == "TrafficFine")
            throw new ValidationException(["Phạt nguội cần xử lý tại hồ sơ riêng và xác minh chứng từ trước khi ghi nhận hoàn tất. Không dùng quyết toán/đóng tranh chấp thông thường."]);
    }

    private async Task<DisputeDetailResponse> GetDetailOrThrowAsync(long id, CancellationToken cancellationToken)
    {
        var detail = await _repository.GetDetailByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Dispute not found.");
        var responseHours = _config is null ? 72 : await _config.GetIntAsync(MoveVN.Application.Modules.SystemConfigs.DTOs.SystemConfigKeys.DisputeResponseHours, 72, cancellationToken);
        var settlementHours = _config is null ? 72 : await _config.GetIntAsync(MoveVN.Application.Modules.SystemConfigs.DTOs.SystemConfigKeys.DisputeSettlementHours, 72, cancellationToken);
        var followUp = DisputeFollowUpRules.Deadline(detail, responseHours, settlementHours);
        detail.FollowUpDueAt = followUp?.DueAt;
        detail.FollowUpStage = followUp?.Stage;
        detail.FollowUpOverdue = followUp.HasValue && followUp.Value.DueAt <= DateTime.UtcNow;
        return detail;
    }

    private async Task AddAuditAsync(long disputeId, long? actorId, string actorRole, string action, string? oldValue, string? newValue, CancellationToken cancellationToken)
    {
        await _repository.AddAuditLogAsync(new AuditLog
        {
            ActorId = actorId,
            ActorRole = actorRole,
            Action = action,
            EntityType = "Dispute",
            EntityId = disputeId,
            OldValue = oldValue,
            NewValue = newValue,
            CreatedAt = DateTime.UtcNow
        }, cancellationToken);
        await _repository.SaveChangesAsync(cancellationToken);
    }

    private async Task NotifyParticipantsAsync(Dispute dispute, string title, string body, CancellationToken cancellationToken)
    {
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken);
        if (booking is null)
        {
            return;
        }

        await NotifyUserAsync(booking.CustomerId, dispute, title, body, "customer", cancellationToken);
        await NotifyUserAsync(booking.OwnerId, dispute, title, body, "owner", cancellationToken);
    }

    private async Task NotifyEvidenceTargetsAsync(Dispute dispute, string requestedFrom, string title, string body, CancellationToken cancellationToken)
    {
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken);
        if (booking is null)
        {
            return;
        }

        if (requestedFrom is "Customer" or "Both")
        {
            await NotifyUserAsync(booking.CustomerId, dispute, title, body, "customer", cancellationToken);
        }

        if (requestedFrom is "Owner" or "Both")
        {
            await NotifyUserAsync(booking.OwnerId, dispute, title, body, "owner", cancellationToken);
        }
    }

    private async Task NotifyStaffAsync(Dispute dispute, string title, string body, CancellationToken cancellationToken)
    {
        var staffIds = (await _repository.GetStaffUserIdsAsync(cancellationToken)).Distinct().ToList();
        var adminIds = (await _repository.GetAdminUserIdsAsync(cancellationToken)).Distinct().ToList();

        foreach (var userId in DisputeHandlingRules.NotificationHandlers(dispute, staffIds, adminIds))
        {
            await NotifyUserAsync(userId, dispute, title, body, adminIds.Contains(userId) ? "admin" : "staff", cancellationToken);
        }
    }

    private async Task NotifyAdminsAsync(Dispute dispute, string title, string body, CancellationToken cancellationToken)
    {
        foreach (var userId in await _repository.GetAdminUserIdsAsync(cancellationToken))
        {
            await NotifyUserAsync(userId, dispute, title, body, "admin", cancellationToken);
        }
    }

    private async Task NotifyUserAsync(long userId, Dispute dispute, string title, string body, string prefix, CancellationToken cancellationToken)
    {
        try
        {
        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            Type = "Dispute",
            Title = title,
            Body = body,
            DataJson = JsonSerializer.Serialize(new
            {
                disputeId = dispute.Id,
                bookingId = dispute.BookingId,
                status = dispute.Status,
                // Web đọc targetPath để điều hướng; mobile đọc disputeId trực tiếp.
                targetPath = $"/{prefix}/disputes?disputeId={dispute.Id}"
            }),
            Channel = "InApp"
        }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            _logger.LogWarning(exception, "Không gửi được thông báo tranh chấp {DisputeId} cho người dùng {UserId}", dispute.Id, userId);
        }
    }

    private static void UseExternalSettlement(Dispute dispute)
    {
        // Never execute pending wallet instructions from historical records. Keep
        // completed historical payments intact and track only the remaining amount.
        var completed = dispute.PlatformSettlementCompletedAt.HasValue ? dispute.PlatformSettledAmount : 0m;
        var proposed = dispute.AdminApprovedAmount ?? dispute.CompensationAmount
            ?? dispute.ExternalSettlementAmount + dispute.PlatformSettledAmount;
        dispute.SettlementMethod = "ExternalOnly";
        dispute.PlatformSettledAmount = completed;
        dispute.ExternalSettlementAmount = Math.Max(proposed - completed, 0m);
    }

    private async Task CloseReportIfResolvedAsync(Dispute dispute, CancellationToken ct)
    {
        if (dispute.Status != "Resolved" || !dispute.ReportId.HasValue) return;
        var report = await _repository.GetReportByIdAsync(dispute.ReportId.Value, ct);
        if (report is not null) { report.Status = "Closed"; _repository.UpdateReport(report); }
    }

    private static void ApplyDecision(Dispute dispute, ResolveDisputeRequest request, long actorId, bool isAdmin, string settlementMethod, DisputeSettlementBreakdown settlementBreakdown)
    {
        var now = DateTime.UtcNow;
        dispute.Resolution = RequireText(request.Resolution, "Vui lòng nhập nội dung kết quả xử lý.");
        dispute.ContactAuthoritiesIfUnresolved = request.ContactAuthoritiesIfUnresolved;
        dispute.CheckoutAdjustmentJson = request.CheckoutAdjustment is null ? null : JsonSerializer.Serialize(request.CheckoutAdjustment);
        dispute.CheckoutAdjustmentAppliedAt = null;
        dispute.CompensationDirection = request.CompensationDirection;
        dispute.PaymentAdjustmentNote = NormalizeNullable(request.PaymentAdjustmentNote);
        dispute.SettlementMethod = settlementMethod;
        dispute.CompensationAmount = request.CompensationDirection == "NoCompensation" ? null : request.CompensationAmount;
        dispute.CompensationTotalAmount = request.CompensationTotalAmount;
        dispute.CustomerResponsibilityPercent = request.CustomerResponsibilityPercent;
        dispute.OwnerResponsibilityPercent = request.OwnerResponsibilityPercent;
        dispute.AdminApprovedAmount = null;
        dispute.PlatformSettledAmount = settlementBreakdown.PlatformAmount;
        dispute.ExternalSettlementAmount = settlementBreakdown.ExternalAmount;
        dispute.PlatformSettlementCompletedAt = null;
        dispute.CustomerAccepted = dispute.OwnerAccepted = false;
        dispute.CustomerAcceptedAt = dispute.OwnerAcceptedAt = null;
        dispute.CustomerExternalConfirmed = dispute.OwnerExternalConfirmed = false;
        dispute.CustomerExternalConfirmedAt = dispute.OwnerExternalConfirmedAt = null;
        dispute.AdminManaged |= isAdmin;
        dispute.DecidedBy = actorId;
        dispute.DecisionIssuedAt = now;
        dispute.UpdatedAt = now;
        dispute.Status = DisputeWorkflowRules.DecisionStatus(isAdmin, dispute.ExternalSettlementAmount);
        if (dispute.Status == "Resolved") CloseDispute(dispute, actorId, null, now);
    }

    private static string? ValidateEvidenceUrls(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var urls = value.Split(['\n', '\r', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (urls.Length > 6 || urls.Any(url => !Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https"))
            throw new ValidationException(["Provide at most six HTTPS evidence image URLs."]);
        return string.Join("\n", urls);
    }

    private static void CloseDispute(Dispute dispute, long actorId, string? adminReason, DateTime now)
    {
        dispute.Status = "Resolved";
        dispute.ResolvedAt = now;
        dispute.ClosedAt = now;
        dispute.ClosedBy = actorId;
        dispute.AdminCloseReason = adminReason;
        dispute.UpdatedAt = now;
        // Closing a case records its support outcome only; no payment is executed.
    }

    private static void EnsureNotResolved(Dispute dispute)
    {
        if (dispute.Status == "Resolved")
        {
            throw new ValidationException(["Tranh chấp đã được xử lý."]);
        }
    }

    private static void EnsureFresh(Dispute dispute, DateTime? expectedUpdatedAt)
    {
        if (!expectedUpdatedAt.HasValue)
        {
            return;
        }

        var delta = (dispute.UpdatedAt - expectedUpdatedAt.Value).Duration();
        if (delta > TimeSpan.FromTicks(10))
        {
            throw new ValidationException(["Hồ sơ vừa được cập nhật. Vui lòng tải lại trước khi tiếp tục."]);
        }
    }

    private static void EnsureStatus(Dispute dispute, string[] allowedStatuses, string message)
    {
        if (!allowedStatuses.Contains(dispute.Status, StringComparer.OrdinalIgnoreCase))
        {
            throw new ValidationException([message]);
        }
    }

    private static bool IsRequestedParty(string? requestedFrom, Booking booking, long userId)
        => requestedFrom == "Both"
            || (requestedFrom == "Customer" && booking.CustomerId == userId)
            || (requestedFrom == "Owner" && booking.OwnerId == userId);

    private static long OtherPartyId(Booking booking, long userId)
        => booking.CustomerId == userId ? booking.OwnerId : booking.CustomerId;

    private static void NormalizePaging(DisputeListRequest request)
    {
        request.Page = Math.Max(request.Page, 1);
        request.PageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        request.Status = NormalizeNullable(request.Status);
        request.Keyword = NormalizeNullable(request.Keyword);
    }

    private static PagedResult<DisputeListItem> ToPagedResult(List<DisputeListItem> items, int totalCount, DisputeListRequest request)
        => new()
        {
            Items = items,
            TotalCount = totalCount,
            Page = request.Page,
            PageSize = request.PageSize
        };

    private static string RequireText(string? value, string message)
    {
        var normalized = NormalizeNullable(value);
        if (normalized is null)
        {
            throw new ValidationException([message]);
        }

        return normalized;
    }

    private static string? NormalizeNullable(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Normalize(string? value, string[] allowed, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return allowed.FirstOrDefault(option => string.Equals(option, value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? fallback;
    }
}
