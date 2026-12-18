using System.Text.Json;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.SupportTickets;
using MoveVN.Application.Modules.SupportTickets.DTOs;
using MoveVN.Application.Modules.SupportTickets.Interfaces;
using MoveVN.Application.Modules.SupportQuality;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.SupportTickets.Services;

public class SupportTicketService : ISupportTicketService
{
    private const int MaxPageSize = 50;
    private static readonly string[] Priorities = ["Low", "Normal", "High", "Urgent"];
    private static readonly string[] Statuses = ["Open", "InProgress", "Resolved", "Closed"];

    private readonly ISupportTicketRepository _repository;
    private readonly INotificationService _notificationService;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly MoveVN.Application.Modules.Assistant.IAssistantTicketGuard? _assistantGuard;
    private readonly MoveVN.Application.Modules.SupportQuality.ISupportQualityTracker? _quality;
    private readonly TimeProvider _time;

    public SupportTicketService(
        ISupportTicketRepository repository,
        INotificationService notificationService,
        ICloudinaryService cloudinaryService,
        MoveVN.Application.Modules.Assistant.IAssistantTicketGuard? assistantGuard = null,
        MoveVN.Application.Modules.SupportQuality.ISupportQualityTracker? quality = null,
        TimeProvider? timeProvider = null)
    {
        _repository = repository;
        _notificationService = notificationService;
        _cloudinaryService = cloudinaryService;
        _assistantGuard = assistantGuard;
        _quality = quality;
        _time = timeProvider ?? TimeProvider.System;
    }

    public async Task<SupportTicketDetailResponse> CreateAsync(CreateSupportTicketRequest request, long customerId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Subject) || string.IsNullOrWhiteSpace(request.Message))
            throw new ValidationException(["Nhập tiêu đề và nội dung yêu cầu hỗ trợ."]);
        if (request.BookingId.HasValue)
        {
            var booking = await _repository.GetBookingAsync(request.BookingId.Value, cancellationToken)
                ?? throw new NotFoundException("Booking không tồn tại.");
            if (booking.CustomerId != customerId && booking.OwnerId != customerId) throw new AppException(ErrorCode.FORBIDDEN);
            var existing = await _repository.GetOpenForBookingAsync(booking.Id, customerId, cancellationToken);
            if (existing is not null)
            {
                var detail = await GetDetailOrThrowAsync(existing.Id, cancellationToken);
                if (detail.Messages.Any(m => m.SenderId == customerId && m.Message == request.Message.Trim()
                    && (m.AttachmentUrls ?? "") == (NormalizeNullable(request.AttachmentUrls) ?? ""))) return detail;
                return await AddMessageAsync(existing.Id, customerId, false, new AddTicketMessageRequest {
                    Message = request.Message, AttachmentUrls = request.AttachmentUrls
                }, cancellationToken);
            }
            request.Category = "Booking";
            request.Subject = $"[{booking.BookingCode}] {request.Subject.Trim()}";
        }
        var ticket = new SupportTicket
        {
            BookingId = request.BookingId,
            UserId = customerId,
            TicketNumber = GenerateTicketNumber(),
            Category = request.Category.Trim(),
            Subject = request.Subject.Trim(),
            Status = "Open",
            Priority = Normalize(request.Priority, Priorities, "Normal"),
            CreatedAt = DateTime.UtcNow
        };

        await _repository.ExecuteInTransactionAsync(async ct =>
        {
            await _repository.AddAsync(ticket, ct);
            await _repository.SaveChangesAsync(ct);

            await using var qualityLease = _quality == null ? null : await _quality.BeginAsync(ticket.Id, ct);
            if (_quality != null) await _quality.CreatedAsync(ticket, ct);
            await _repository.AddMessageAsync(new TicketMessage
            {
                TicketId = ticket.Id,
                SenderId = customerId,
                Message = request.Message.Trim(),
                AttachmentUrls = NormalizeNullable(request.AttachmentUrls),
                CreatedAt = DateTime.UtcNow
            }, ct);
            await _repository.SaveChangesAsync(ct);

            if (qualityLease != null) await qualityLease.CommitAsync(ct);
        }, cancellationToken);
        await NotifyStaffAsync(ticket, "Support ticket mới", $"{ticket.TicketNumber}: {ticket.Subject}", cancellationToken);

        return await GetDetailOrThrowAsync(ticket.Id, cancellationToken);
    }

    public async Task<PagedResult<SupportTicketListItem>> GetMineAsync(long customerId, SupportTicketListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizePaging(request);
        var (items, totalCount) = await _repository.GetUserTicketsAsync(customerId, request, cancellationToken);
        return ToPagedResult(items, totalCount, request);
    }

    public async Task<PagedResult<SupportTicketListItem>> GetStaffQueueAsync(SupportTicketListRequest request, CancellationToken cancellationToken = default)
    {
        NormalizePaging(request);
        var (items, totalCount) = await _repository.GetStaffTicketsAsync(request, cancellationToken);
        return ToPagedResult(items, totalCount, request);
    }

    public async Task<SupportTicketDetailResponse> GetByIdAsync(long ticketId, long currentUserId, bool isStaffOrAdmin, CancellationToken cancellationToken = default)
    {
        var ticket = await _repository.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new NotFoundException("Support ticket not found.");

        if (!isStaffOrAdmin && ticket.UserId != currentUserId)
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        return await GetDetailOrThrowAsync(ticketId, cancellationToken);
    }

    public async Task<SupportTicketDetailResponse> AddMessageAsync(long ticketId, long senderId, bool isStaffOrAdmin, AddTicketMessageRequest request, CancellationToken cancellationToken = default)
    {
        await using var lease = _assistantGuard == null ? null : await _assistantGuard.BeginAsync(ticketId, senderId, isStaffOrAdmin, cancellationToken);
        await using var qualityLease = _quality == null ? null : await _quality.BeginAsync(ticketId, cancellationToken);
        var ticket = await _repository.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new NotFoundException("Support ticket not found.");

        if (!isStaffOrAdmin && ticket.UserId != senderId)
        {
            throw new AppException(ErrorCode.FORBIDDEN);
        }

        if (ticket.Status is "Closed" or "Resolved")
        {
            throw new ValidationException(["Ticket is already closed."]);
        }

        if (isStaffOrAdmin)
        {
            ticket.AssignedStaffId ??= senderId;
            if (ticket.Status == "Open")
            {
                ticket.Status = "InProgress";
            }
        }

        await _repository.AddMessageAsync(new TicketMessage
        {
            TicketId = ticket.Id,
            SenderId = senderId,
            Message = request.Message.Trim(),
            AttachmentUrls = NormalizeNullable(request.AttachmentUrls),
            CreatedAt = DateTime.UtcNow
        }, cancellationToken);

        _repository.Update(ticket);
        if (_quality != null && isStaffOrAdmin) await _quality.HumanResponseAsync(ticket, senderId, cancellationToken);
        await _repository.SaveChangesAsync(cancellationToken);
        if (qualityLease != null) await qualityLease.CommitAsync(cancellationToken);

        if (lease is { IsAssistantTicket: false }) await lease.CommitAsync(cancellationToken);
        if (isStaffOrAdmin)
        {
            await NotifyUserAsync(
                ticket.UserId,
                ticket,
                "Staff đã phản hồi ticket",
                $"{ticket.TicketNumber}: {ticket.Subject}",
                SupportTicketNotificationTarget.ForCustomer(ticket.Id),
                cancellationToken);
        }
        else
        {
            await NotifyAssignedStaffOrQueueAsync(ticket, "Customer đã phản hồi ticket", $"{ticket.TicketNumber}: {ticket.Subject}", cancellationToken);
        }

        if (lease is { IsAssistantTicket: true }) await lease.CommitAsync(cancellationToken);
        return await GetDetailOrThrowAsync(ticket.Id, cancellationToken);
    }

    public async Task<SupportTicketDetailResponse> UpdateStatusAsync(long ticketId, long staffId, UpdateSupportTicketStatusRequest request, CancellationToken cancellationToken = default)
    {
        await using var lease = _assistantGuard == null ? null : await _assistantGuard.BeginAsync(ticketId, staffId, true, cancellationToken);
        await using var qualityLease = _quality == null ? null : await _quality.BeginAsync(ticketId, cancellationToken);
        var ticket = await _repository.GetByIdAsync(ticketId, cancellationToken)
            ?? throw new NotFoundException("Support ticket not found.");

        var previousStatus = ticket.Status;
        if (request.ExpectedReopenRequestedAt is { } expected && ticket.ReopenRequestedAt != expected)
            throw new ValidationException(["Yêu cầu mở lại đã thay đổi. Vui lòng tải lại."]);
        ticket.Status = Normalize(request.Status, Statuses, "Open");
        if (ticket.Status == previousStatus)
            return await GetDetailOrThrowAsync(ticket.Id, cancellationToken);
        ticket.AssignedStaffId ??= staffId;
        var now = _time.GetUtcNow().UtcDateTime;
        if (SupportQualityRules.Closed(ticket.Status))
        {
            ticket.ResolvedAt ??= now;
            ticket.ClosedAt = ticket.Status == "Closed" ? ticket.ClosedAt ?? now : null;
        }
        else
        {
            ticket.ResolvedAt = null;
            ticket.ClosedAt = null;
            ticket.ReopenRequestedAt = null;
        }

        _repository.Update(ticket);
        if (_quality != null) await _quality.StatusAsync(ticket, previousStatus, staffId, cancellationToken);
        await _repository.SaveChangesAsync(cancellationToken);
        if (qualityLease != null) await qualityLease.CommitAsync(cancellationToken);

        if (lease is { IsAssistantTicket: false }) await lease.CommitAsync(cancellationToken);
        await NotifyUserAsync(
            ticket.UserId,
            ticket,
            "Ticket hỗ trợ đã cập nhật",
            $"{ticket.TicketNumber} chuyển sang {ticket.Status}.",
            SupportTicketNotificationTarget.ForCustomer(ticket.Id),
            cancellationToken);

        if (lease is { IsAssistantTicket: true }) await lease.CommitAsync(cancellationToken);
        return await GetDetailOrThrowAsync(ticket.Id, cancellationToken);
    }

    public Task<SupportTicketDetailResponse> RequestReopenAsync(long ticketId, long customerId, SupportTicketReopenRequest request, CancellationToken cancellationToken = default)
        => ChangeReopenRequestAsync(ticketId, customerId, request, requestedByCustomer: true, cancellationToken);

    public Task<SupportTicketDetailResponse> DeclineReopenAsync(long ticketId, long staffId, SupportTicketReopenRequest request, CancellationToken cancellationToken = default)
        => ChangeReopenRequestAsync(ticketId, staffId, request, requestedByCustomer: false, cancellationToken);

    private async Task<SupportTicketDetailResponse> ChangeReopenRequestAsync(
        long ticketId, long actorId, SupportTicketReopenRequest request, bool requestedByCustomer, CancellationToken ct)
    {
        var text = request.Reason?.Trim();
        if (text is null || text.Length is < 10 or > 2000)
            throw new ValidationException(["Lý do phải có từ 10 đến 2.000 ký tự."]);

        await using var lease = _assistantGuard == null ? null : await _assistantGuard.BeginAsync(ticketId, actorId, !requestedByCustomer, ct);
        await using var qualityLease = _quality == null ? null : await _quality.BeginAsync(ticketId, ct);
        var ticket = await _repository.GetByIdAsync(ticketId, ct) ?? throw new NotFoundException("Không tìm thấy yêu cầu hỗ trợ.");
        if (requestedByCustomer && ticket.UserId != actorId)
            throw new AppException(ErrorCode.FORBIDDEN);
        if (!SupportQualityRules.Closed(ticket.Status))
            throw new ValidationException(["Yêu cầu hỗ trợ đang được xử lý."]);
        if (!requestedByCustomer && request.ExpectedReopenRequestedAt is { } expected && ticket.ReopenRequestedAt != expected)
            throw new ValidationException(["Yêu cầu mở lại đã thay đổi. Vui lòng tải lại."]);
        if (requestedByCustomer == ticket.ReopenRequestedAt.HasValue)
            return await GetDetailOrThrowAsync(ticket.Id, ct);

        var now = _time.GetUtcNow().UtcDateTime;
        ticket.ReopenRequestedAt = requestedByCustomer ? now : null;
        var title = requestedByCustomer ? "Khách yêu cầu mở lại ticket" : "Yêu cầu mở lại ticket bị từ chối";
        _repository.Update(ticket);
        await _repository.AddMessageAsync(new TicketMessage
        {
            TicketId = ticketId,
            SenderId = actorId,
            Message = title + ": " + text,
            CreatedAt = now
        }, ct);
        await _repository.SaveChangesAsync(ct);
        if (qualityLease != null) await qualityLease.CommitAsync(ct);
        if (lease is { IsAssistantTicket: false }) await lease.CommitAsync(ct);

        if (!requestedByCustomer)
            await NotifyUserAsync(ticket.UserId, ticket, title, ticket.TicketNumber, SupportTicketNotificationTarget.ForCustomer(ticket.Id), ct);
        else if (ticket.AssignedStaffId is long assigned)
            await NotifyUserAsync(assigned, ticket, title, ticket.TicketNumber, SupportTicketNotificationTarget.ForStaff(ticket.Id), ct);
        else
            await NotifyStaffAsync(ticket, title, ticket.TicketNumber, ct);
        if (lease is { IsAssistantTicket: true }) await lease.CommitAsync(ct);
        return await GetDetailOrThrowAsync(ticket.Id, ct);
    }

    public async Task<string> UploadAttachmentAsync(Stream fileStream, string fileName, long userId, CancellationToken cancellationToken = default)
    {
        var folder = $"movevn/support-tickets/{userId}/attachments";
        var result = await _cloudinaryService.UploadAsync(fileStream, fileName, folder, cancellationToken);
        return result.Url;
    }

    private async Task<SupportTicketDetailResponse> GetDetailOrThrowAsync(long ticketId, CancellationToken cancellationToken)
        => await _repository.GetDetailByIdAsync(ticketId, cancellationToken)
            ?? throw new NotFoundException("Support ticket not found.");

    private async Task NotifyAssignedStaffOrQueueAsync(SupportTicket ticket, string title, string body, CancellationToken cancellationToken)
    {
        if (ticket.AssignedStaffId.HasValue)
        {
            await NotifyUserAsync(
                ticket.AssignedStaffId.Value,
                ticket,
                title,
                body,
                SupportTicketNotificationTarget.ForStaff(ticket.Id),
                cancellationToken);
            return;
        }

        await NotifyStaffAsync(ticket, title, body, cancellationToken);
    }

    private async Task NotifyStaffAsync(SupportTicket ticket, string title, string body, CancellationToken cancellationToken)
    {
        var staffIds = await _repository.GetStaffAndAdminUserIdsAsync(cancellationToken);
        foreach (var staffId in staffIds.Distinct())
        {
            await NotifyUserAsync(
                staffId,
                ticket,
                title,
                body,
                SupportTicketNotificationTarget.ForStaff(ticket.Id),
                cancellationToken);
        }
    }

    private async Task NotifyUserAsync(
        long userId,
        SupportTicket ticket,
        string title,
        string body,
        string targetPath,
        CancellationToken cancellationToken)
    {
        var notification = new CreateNotificationRequest
        {
            UserId = userId,
            Type = "SupportTicket",
            Title = title,
            Body = body,
            DataJson = JsonSerializer.Serialize(new
            {
                ticketId = ticket.Id,
                bookingId = ticket.BookingId,
                ticketNumber = ticket.TicketNumber,
                status = ticket.Status,
                targetPath
            }),
            Channel = "InApp"
        };
        if (_assistantGuard != null && await _assistantGuard.TryQueueNotificationAsync(ticket.Id, notification, cancellationToken)) return;
        await _notificationService.CreateAsync(notification, cancellationToken);
    }

    private static void NormalizePaging(SupportTicketListRequest request)
    {
        request.Page = Math.Max(request.Page, 1);
        request.PageSize = Math.Clamp(request.PageSize, 1, MaxPageSize);
        request.Status = NormalizeNullable(request.Status);
        request.Priority = NormalizeNullable(request.Priority);
        request.Category = NormalizeNullable(request.Category);
        request.Keyword = NormalizeNullable(request.Keyword);
    }

    private static PagedResult<SupportTicketListItem> ToPagedResult(List<SupportTicketListItem> items, int totalCount, SupportTicketListRequest request)
        => new()
        {
            Items = items,
            TotalCount = totalCount,
            Page = request.Page,
            PageSize = request.PageSize
        };

    private static string GenerateTicketNumber()
    {
        var now = DateTime.UtcNow;
        return $"TK{now:yyyyMMddHHmmss}{Random.Shared.Next(100, 999)}";
    }

    private static string Normalize(string value, string[] allowed, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        return allowed.FirstOrDefault(option => string.Equals(option, value.Trim(), StringComparison.OrdinalIgnoreCase)) ?? fallback;
    }

    private static string? NormalizeNullable(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
