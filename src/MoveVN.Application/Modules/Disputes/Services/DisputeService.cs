using System.Text.Json;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Disputes.DTOs;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Disputes.Services;

public class DisputeService : IDisputeService
{
    private const int MaxPageSize = 50;
    private static readonly string[] ReportTypes = ["Damage", "Payment", "LateReturn", "Accident", "TrafficFine", "Other"];
    private static readonly string[] EvidenceTargets = ["Customer", "Owner", "Both"];
    // "DepositThenExternal" giữ tên cũ cho tương thích FE, nhưng nay nghĩa là "ví trước, ngoài sau"
    // (bồi thường chuyển từ ví bên thua sang bên thắng, thiếu thì ra ngoài). Không còn dùng escrow.
    private static readonly string[] SettlementMethods = ["ExternalOnly", "DepositThenExternal"];

    private readonly IDisputeRepository _repository;
    private readonly INotificationService _notificationService;
    private readonly IBookingWalletService _walletService;
    private readonly CheckoutReportService? _checkout;
    private readonly TrafficFineService? _trafficFines;
    private readonly MoveVN.Application.Modules.SystemConfigs.Interfaces.ISystemConfigService? _config;

    public DisputeService(IDisputeRepository repository, INotificationService notificationService, IBookingWalletService walletService, CheckoutReportService? checkout = null, TrafficFineService? trafficFines = null, MoveVN.Application.Modules.SystemConfigs.Interfaces.ISystemConfigService? config = null)
    {
        _repository = repository;
        _notificationService = notificationService;
        _walletService = walletService;
        _checkout = checkout;
        _trafficFines = trafficFines;
        _config = config;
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
        var pendingCheckout = booking.Status == "Returning"
            && await _repository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken) is not null;
        if (reportType == "TrafficFine" ? booking.Status is not ("InProgress" or "Returning" or "Returned" or "Completed")
            : booking.Status != "Completed" && booking.Status != "Returned" && !pendingCheckout)
            throw new ValidationException(["Chỉ có thể tạo tranh chấp cho booking đã hoàn tất hoặc đã trả xe."]);
        if (reportType == "Payment" && (request.PaymentScope is not ("BookingDeposit" or "PlatformCommission")
            || !await _repository.HasPlatformPaymentAsync(booking.Id, request.PaymentScope, cancellationToken)))
            throw new ValidationException(["Chỉ tiếp nhận khoản cọc booking hoặc phí đã ghi nhận qua nền tảng. Tiền thế chấp và tiền thuê còn lại do hai bên giải quyết trực tiếp."]);
        if (reportType == "Damage")
        {
            var checkOut = await _repository.GetInspectionReportAsync(booking.Id, "CheckOut", cancellationToken)
                ?? throw new ValidationException(["Tranh chấp hư hại xe cần có biên bản trả xe."]);
            var completionAnchor = booking.CompletedAt ?? booking.ReturnedAt ?? checkOut.CreatedAt;
            if (!pendingCheckout && !DisputeWorkflowRules.IsDamageDisputeWindowOpen(checkOut.CreatedAt, completionAnchor, now))
            {
                throw new ValidationException(["Đã quá 48 giờ kể từ khi hoàn tất trả xe, không thể tạo tranh chấp hư hại."]);
            }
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
        EnsureHandler(dispute, actorRole);
        EnsureStatus(dispute, ["Open", "Investigating"], "Dispute cannot be moved to investigating from its current status.");
        var oldStatus = dispute.Status;
        dispute.Status = "Investigating";
        dispute.AdminManaged |= actorRole == "Admin";
        dispute.AssignedStaffId ??= staffId;
        dispute.UpdatedAt = DateTime.UtcNow;

        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, staffId, actorRole, "DisputeInvestigating", oldStatus, dispute.Status, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Tranh chấp đang được xử lý", "Nhân viên đã bắt đầu điều tra tranh chấp.", cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> RequestMoreEvidenceAsync(long id, long staffId, string actorRole, RequestMoreEvidenceRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        EnsureHandler(dispute, actorRole);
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
        dispute.Status = "NeedMoreEvidence";
        dispute.AdminManaged |= actorRole == "Admin";
        dispute.AssignedStaffId ??= staffId;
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
            var respondedRoles = previousSubmissions.Select(item => item.SubmittedRole).Append(submissionRole).ToHashSet(StringComparer.OrdinalIgnoreCase);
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
        EnsureHandler(dispute, actorRole);
        EnsureFresh(dispute, request.UpdatedAt);
        if (actorRole != "Admin")
            EnsureStatus(dispute, ["Investigating", "NeedMoreEvidence"], "Cần bắt đầu điều tra trước khi ghi nhận kết quả.");
        var report = dispute.ReportId.HasValue ? await _repository.GetReportByIdAsync(dispute.ReportId.Value, cancellationToken) : null;
        // Legacy clients resolving a late-return dispute with no compensation waive
        // the late fee. New clients submit an explicit final fee, including "keep".
        if (request.CheckoutAdjustment is null && report?.ReportType == "LateReturn"
            && request.CompensationDirection == "NoCompensation" && _checkout is not null)
        {
            var checkOut = await _repository.GetInspectionReportAsync(dispute.BookingId, "CheckOut", cancellationToken);
            if (checkOut is not null) request.CheckoutAdjustment = new CheckoutAdjustmentRequest
                { ExpectedVersion = checkOut.Version, FinalLateReturnFee = 0m };
        }
        if (request.CheckoutAdjustment is not null)
        {
            if (_checkout is null) throw new ValidationException(["Chưa cấu hình dịch vụ điều chỉnh checkout."]);
            if (request.CompensationDirection != "NoCompensation" || request.CompensationAmount.HasValue)
                throw new ValidationException(["Điều chỉnh phụ phí checkout đã bao gồm thu/hoàn chênh lệch. Không nhập thêm khoản bồi thường để tránh thanh toán hai lần."]);
            var checkOut = await _repository.GetInspectionReportAsync(dispute.BookingId, "CheckOut", cancellationToken)
                ?? throw new ValidationException(["Không có biên bản checkout để điều chỉnh."]);
            if (checkOut.Version != request.CheckoutAdjustment.ExpectedVersion)
                throw new ValidationException(["Biên bản đã thay đổi, vui lòng tải lại trước khi ra quyết định."]);
            if (request.CheckoutAdjustment.FinalLateReturnFee < 0m
                || request.CheckoutAdjustment.FinalLateReturnFee != decimal.Truncate(request.CheckoutAdjustment.FinalLateReturnFee))
                throw new ValidationException(["Phụ phí cuối cùng phải là số nguyên VND không âm."]);
            await _checkout.ValidateAdjustmentAsync(dispute.BookingId, request.CheckoutAdjustment, cancellationToken);
        }
        DisputeWorkflowRules.ValidateResolution(report?.ReportType ?? "Other", request.CompensationDirection, request.CompensationAmount, request.PaymentAdjustmentNote);
        var settlementMethod = Normalize(request.SettlementMethod, SettlementMethods, "ExternalOnly");
        var settlementBreakdown = await ComputeSettlementBreakdownAsync(dispute, request.CompensationDirection, settlementMethod, request.CompensationAmount, cancellationToken);
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");
        var oldStatus = dispute.Status;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            ApplyDecision(dispute, request, actorId, actorRole == "Admin", settlementMethod, settlementBreakdown);
            dispute.AssignedStaffId ??= actorId;
            await SettleResolvedDisputeAsync(dispute, booking, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, actorId, actorRole, "DisputeDecisionIssued", oldStatus, JsonSerializer.Serialize(new {
                dispute.Status, dispute.Resolution, dispute.CompensationDirection, dispute.CompensationAmount, dispute.SettlementMethod, dispute.PlatformSettledAmount, dispute.ExternalSettlementAmount, dispute.PaymentAdjustmentNote
            }), ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Kết quả xử lý tranh chấp", dispute.Resolution!, cancellationToken);
        if (actorRole == "Admin") await NotifyStaffAsync(dispute, "Admin đã xử lý tranh chấp", dispute.Resolution!, cancellationToken);
        return await GetDetailOrThrowAsync(id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> EscalateAsync(long id, long staffId, string actorRole, ResolveDisputeRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        EnsureNotResolved(dispute);
        EnsureFresh(dispute, request.UpdatedAt);
        if (dispute.AdminManaged || dispute.EscalatedAt.HasValue) throw new ValidationException(["Hồ sơ này do Admin xử lý."]);
        EnsureStatus(dispute, ["Open", "Investigating", "NeedMoreEvidence", "DecisionIssued"], "Không thể chuyển Admin ở trạng thái hiện tại.");
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");
        if (actorRole != "Staff" && booking.CustomerId != staffId && booking.OwnerId != staffId)
            throw new AppException(ErrorCode.FORBIDDEN);
        if (actorRole == "Staff" && dispute.AssignedStaffId.HasValue && dispute.AssignedStaffId != staffId)
            throw new AppException(ErrorCode.FORBIDDEN);
        var reason = actorRole == "Staff" ? NormalizeNullable(request.Resolution) : RequireText(request.Resolution, "Vui lòng nhập lý do chuyển Admin.");
        var oldStatus = dispute.Status;
        dispute.Status = "Escalated";
        dispute.AdminManaged = true;
        dispute.EscalatedBy = staffId;
        dispute.EscalatedAt = DateTime.UtcNow;
        dispute.UpdatedAt = DateTime.UtcNow;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, staffId, actorRole, "DisputeEscalated", oldStatus, reason, ct);
        }, cancellationToken);
        await NotifyAdminsAsync(dispute, "Tranh chấp cần Admin xử lý", reason ?? "Nhân viên chuyển hồ sơ.", cancellationToken);
        await NotifyParticipantsAsync(dispute, "Tranh chấp đã chuyển Admin", reason ?? "Hồ sơ đang chờ Admin xem xét.", cancellationToken);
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
        // Chỉ kiểm tra khi lượt chấp nhận này là lượt cuối và không còn phần trả ngoài
        // (lúc đó settle mới thực sự chuyển tiền từ ví).
        var completesAcceptance = booking.CustomerId == userId ? dispute.OwnerAccepted : dispute.CustomerAccepted;
        if (completesAcceptance && dispute.ExternalSettlementAmount <= 0m)
        {
            await EnsurePayerCanSettleAsync(dispute, booking, cancellationToken);
        }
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
            await SettleResolvedDisputeAsync(dispute, booking, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(id, userId, actorRole, "DisputeResultAccepted", oldStatus, dispute.Status, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Đã ghi nhận chấp nhận kết quả", "Trạng thái hồ sơ đã được cập nhật.", cancellationToken);
        if (dispute.Status == "Resolved") await NotifyStaffAsync(dispute, "Tranh chấp đã đóng", "Hai bên đã chấp nhận kết quả.", cancellationToken);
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
        // Lượt xác nhận cuối sẽ chốt hồ sơ và chuyển tiền ví ngay sau đó, nên phải
        // kiểm tra số dư trước khi ghi cờ — tránh rollback làm mất xác nhận đã lưu.
        var completesExternalSettlement = confirmationRole == "Customer" ? dispute.OwnerExternalConfirmed : dispute.CustomerExternalConfirmed;
        if (completesExternalSettlement)
        {
            await EnsurePayerCanSettleAsync(dispute, booking, cancellationToken);
        }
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
            await SettleResolvedDisputeAsync(dispute, booking, ct);
            _repository.Update(dispute);
            await _repository.SaveChangesAsync(ct);
            await AddAuditAsync(dispute.Id, userId, confirmationRole, "ExternalSettlementConfirmed", oldStatus, dispute.Status, ct);
        }, cancellationToken);
        await NotifyParticipantsAsync(dispute, "Đã ghi nhận quyết toán", "Đã lưu xác nhận thanh toán trực tiếp giữa hai bên.", cancellationToken);
        if (dispute.Status == "Resolved") await NotifyStaffAsync(dispute, "Tranh chấp đã đóng", "Hai bên đã xác nhận quyết toán.", cancellationToken);
        return await GetDetailOrThrowAsync(dispute.Id, cancellationToken);
    }

    public async Task<DisputeDetailResponse> AdminCloseAsync(long id, long adminId, AdminCloseDisputeRequest request, CancellationToken cancellationToken = default)
    {
        var dispute = await GetMutableOrThrowAsync(id, cancellationToken);
        await EnsureNotTrafficFineAsync(dispute, cancellationToken);
        EnsureFresh(dispute, request.UpdatedAt);
        EnsureNotResolved(dispute);

        var reason = RequireText(request.Reason, "Vui lòng nhập lý do đóng hồ sơ.");
        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking not found.");
        var oldStatus = dispute.Status;
        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            // Admin đóng hồ sơ vẫn phải tất toán phần ví đã quyết. Thiếu tiền thì báo lỗi
            // rõ ràng và rollback, thay vì đóng xong rồi bị settle ghi đè trạng thái.
            await EnsurePayerCanSettleAsync(dispute, booking, ct);
            var now = DateTime.UtcNow;
            CloseDispute(dispute, adminId, reason, now);
            await SettleResolvedDisputeAsync(dispute, booking, ct);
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

        foreach (var userId in staffIds.Except(adminIds))
        {
            await NotifyUserAsync(userId, dispute, title, body, "staff", cancellationToken);
        }

        foreach (var userId in adminIds)
        {
            await NotifyUserAsync(userId, dispute, title, body, "admin", cancellationToken);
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

    private async Task<DisputeSettlementBreakdown> ComputeSettlementBreakdownAsync(Dispute dispute, string direction, string settlementMethod, decimal? compensationAmount, CancellationToken cancellationToken)
    {
        var decisionAmount = Math.Max(compensationAmount ?? 0m, 0m);
        if (dispute.BookingId == 0)
        {
            return new DisputeSettlementBreakdown(0m, decisionAmount);
        }

        var booking = await _repository.GetBookingByIdAsync(dispute.BookingId, cancellationToken);
        if (booking is null)
        {
            return new DisputeSettlementBreakdown(0m, decisionAmount);
        }

        // Cọc = tiền thuê trả trước: bồi thường tranh chấp KHÔNG lấy từ escrow (tiền đã thuộc
        // owner). Với phương thức "DepositThenExternal" (nay = ví trước/ngoài sau), phần trả qua
        // ví = min(quyết định, số dư ví của bên PHẢI TRẢ); phần còn lại ra ngoài nền tảng.
        if (settlementMethod == "ExternalOnly")
        {
            return new DisputeSettlementBreakdown(0m, decisionAmount);
        }

        var payerUserId = direction == "CustomerPaysOwner" ? booking.CustomerId : booking.OwnerId;
        var payerWalletBalance = await _walletService.GetUserWalletBalanceAsync(payerUserId, cancellationToken);
        return DisputeSettlementCalculator.Calculate(direction, settlementMethod, decisionAmount, payerWalletBalance);
    }

    // Kiểm tra số dư ví TRƯỚC khi ghi nhận chấp nhận/xác nhận. Nhờ vậy không bao giờ
    // rơi vào cảnh đã set cờ rồi mới phát hiện ví thiếu => rollback mất cờ của người dùng.
    private async Task EnsurePayerCanSettleAsync(Dispute dispute, Booking booking, CancellationToken cancellationToken)
    {
        if (dispute.PlatformSettledAmount <= 0m || dispute.PlatformSettlementCompletedAt.HasValue)
        {
            return;
        }

        var payerUserId = dispute.CompensationDirection == "CustomerPaysOwner" ? booking.CustomerId : booking.OwnerId;
        var balance = await _walletService.GetUserWalletBalanceAsync(payerUserId, cancellationToken);
        if (balance >= dispute.PlatformSettledAmount)
        {
            return;
        }

        var missing = dispute.PlatformSettledAmount - balance;
        throw new ValidationException([
            $"Ví bên phải trả còn thiếu {missing:N0}đ để tất toán phần nội bộ. Vui lòng nạp thêm rồi xác nhận lại."
        ]);
    }

    private async Task SettleResolvedDisputeAsync(Dispute dispute, Booking booking, CancellationToken cancellationToken)
    {
        if (dispute.Status != "Resolved")
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (dispute.CheckoutAdjustmentJson is not null && dispute.CheckoutAdjustmentAppliedAt is null)
        {
            if (_checkout is null) throw new ValidationException(["Chưa cấu hình dịch vụ điều chỉnh checkout."]);
            var adjustment = JsonSerializer.Deserialize<CheckoutAdjustmentRequest>(dispute.CheckoutAdjustmentJson)
                ?? throw new ValidationException(["Không đọc được quyết định điều chỉnh checkout."]);
            await _checkout.ApplyDecisionAsync(booking, dispute, adjustment, cancellationToken);
            dispute.CheckoutAdjustmentAppliedAt = now;
        }
        if (dispute.PlatformSettledAmount <= 0m)
        {
            await CloseReportIfResolvedAsync(dispute, cancellationToken);
            return;
        }
        // Đã chuyển phần ví ở lần settle trước (vd. hồ sơ được xác nhận lại) => không chuyển lần 2.
        if (dispute.PlatformSettlementCompletedAt.HasValue)
        {
            await CloseReportIfResolvedAsync(dispute, cancellationToken);
            return;
        }

        var payerUserId = dispute.CompensationDirection == "CustomerPaysOwner" ? booking.CustomerId : booking.OwnerId;
        var payeeUserId = dispute.CompensationDirection == "CustomerPaysOwner" ? booking.OwnerId : booking.CustomerId;
        var note = $"Bồi thường tranh chấp #{dispute.Id} (booking {booking.BookingCode}): {dispute.PlatformSettledAmount:N0}đ";
        var transferred = await _walletService.TransferBetweenUsersAsync(
            booking,
            dispute.PlatformSettledAmount,
            payerUserId,
            payeeUserId,
            WalletTransactionType.DisputeCompensation,
            $"dispute_transfer_{dispute.Id}",
            note,
            now,
            cancellationToken);

        // Không tự đổi phần ví sang "trả ngoài": EnsurePayerCanSettleAsync đã chặn trước khi
        // ghi nhận xác nhận, nên tới đây chỉ còn race hiếm. Fail to thay vì âm thầm đổi nghĩa vụ.
        if (transferred != dispute.PlatformSettledAmount)
        {
            throw new ValidationException([
                "Không thể chuyển phần bồi thường qua ví. Vui lòng kiểm tra lại số dư ví của bên phải trả."
            ]);
        }

        dispute.PlatformSettlementCompletedAt = now;
        await CloseReportIfResolvedAsync(dispute, cancellationToken);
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
        dispute.CheckoutAdjustmentJson = request.CheckoutAdjustment is null ? null : JsonSerializer.Serialize(request.CheckoutAdjustment);
        dispute.CheckoutAdjustmentAppliedAt = null;
        dispute.CompensationDirection = request.CompensationDirection;
        dispute.PaymentAdjustmentNote = NormalizeNullable(request.PaymentAdjustmentNote);
        dispute.SettlementMethod = settlementMethod;
        dispute.CompensationAmount = request.CompensationDirection == "NoCompensation" ? null : request.CompensationAmount;
        dispute.AdminApprovedAmount = isAdmin ? dispute.CompensationAmount : null;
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

    private static void EnsureHandler(Dispute dispute, string actorRole)
    {
        EnsureNotResolved(dispute);
        if (actorRole is not ("Staff" or "Admin") || ((dispute.AdminManaged || dispute.EscalatedAt.HasValue || dispute.Status == "Escalated") && actorRole != "Admin"))
            throw new AppException(ErrorCode.FORBIDDEN);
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
        // PlatformSettlementCompletedAt chỉ được set sau khi chuyển ví thành công
        // (xem SettleResolvedDisputeAsync) để dùng làm guard idempotency.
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
