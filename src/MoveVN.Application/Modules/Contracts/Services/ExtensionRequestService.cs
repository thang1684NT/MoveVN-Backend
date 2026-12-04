using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Contracts.Services;

public class ExtensionRequestService : IExtensionRequestService
{
    private readonly IExtensionRequestRepository _extensionRequestRepository;
    private readonly IBookingRepository _bookingRepository;
    private readonly IContractRepository _contractRepository;
    private readonly IContractService _contractService;
    private readonly INotificationService _notificationService;
    private readonly IEmailSender _emailSender;

    public ExtensionRequestService(
        IExtensionRequestRepository extensionRequestRepository,
        IBookingRepository bookingRepository,
        IContractRepository contractRepository,
        IContractService contractService,
        INotificationService notificationService,
        IEmailSender emailSender)
    {
        _extensionRequestRepository = extensionRequestRepository;
        _bookingRepository = bookingRepository;
        _contractRepository = contractRepository;
        _contractService = contractService;
        _notificationService = notificationService;
        _emailSender = emailSender;
    }

    public async Task<ExtensionRequestResponse> CreateAsync(long bookingId, int additionalDays, string? note, long customerId, CancellationToken cancellationToken = default)
    {
        if (additionalDays < 1)
            throw new ValidationException(["Số ngày gia hạn phải lớn hơn 0."]);
        if (additionalDays > 90)
            throw new ValidationException(["Số ngày gia hạn tối đa là 90 ngày."]);

        var booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != customerId)
            throw new ValidationException(["Chỉ khách thuê của booking mới được gửi yêu cầu gia hạn."]);

        await _bookingRepository.EnsureAvailableAsync(booking, cancellationToken);
        if (booking.Status is not ("DepositPaid" or "InProgress"))
            throw new ValidationException(["Chỉ có thể yêu cầu gia hạn khi booking đã đặt cọc hoặc đang thuê xe."]);

        var latest = await _contractRepository.GetLatestByBookingAsync(bookingId, cancellationToken)
            ?? throw new ValidationException(["Booking chưa có hợp đồng để gia hạn."]);

        if (latest.Status != ContractStatus.Active && latest.Status != ContractStatus.Overdue)
            throw new ValidationException(["Chỉ có thể yêu cầu gia hạn khi hợp đồng đang hiệu lực (Active) hoặc đã quá hạn (Overdue)."]);

        var pending = await _extensionRequestRepository.GetPendingByBookingAsync(bookingId, cancellationToken);
        if (pending is not null)
            throw new ValidationException(["Đã có yêu cầu gia hạn đang chờ chủ xe xử lý."]);

        var request = new ExtensionRequest
        {
            BookingId = bookingId,
            ContractId = latest.Id,
            CustomerId = customerId,
            AdditionalDays = additionalDays,
            Note = string.IsNullOrWhiteSpace(note) ? null : note.Trim(),
            Status = "Pending",
            CreatedAt = DateTime.UtcNow,
        };

        await _extensionRequestRepository.AddAsync(request, cancellationToken);
        await _extensionRequestRepository.SaveChangesAsync(cancellationToken);
        await NotifyAsync(request, booking.OwnerId, "Yêu cầu gia hạn hợp đồng",
            $"Khách thuê yêu cầu gia hạn hợp đồng {latest.ContractNumber} thêm {additionalDays} ngày." +
            (request.Note is null ? "" : $"\nGhi chú: {request.Note}") +
            $"\nMở MoveVN để duyệt hoặc từ chối yêu cầu.",
            $"extension-request:{request.Id}:create", cancellationToken);

        return ExtensionRequestResponse.From(request);
    }

    public async Task<List<ExtensionRequestResponse>> GetByBookingAsync(long bookingId, long userId, CancellationToken cancellationToken = default)
    {
        var booking = await _bookingRepository.GetByIdAsync(bookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.CustomerId != userId && booking.OwnerId != userId)
            throw new ValidationException(["Chỉ chủ xe hoặc khách thuê của booking được xem yêu cầu gia hạn."]);

        var requests = await _extensionRequestRepository.GetByBookingAsync(bookingId, cancellationToken);
        return requests.Select(x => ExtensionRequestResponse.From(x)).ToList();
    }

    public async Task<ExtensionRequestResponse> ApproveAsync(long id, long ownerId, CancellationToken cancellationToken = default)
    {
        var request = await _extensionRequestRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Yêu cầu gia hạn không tồn tại.");

        if (request.Status != "Pending")
            throw new ValidationException(["Yêu cầu này đã được xử lý."]);

        var booking = await _bookingRepository.GetByIdAsync(request.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(["Chỉ chủ xe của booking mới được duyệt yêu cầu gia hạn."]);

        // Lỗi nghiệp vụ (lịch trùng, không đủ 60 phút kiểm tra, cọc chưa giữ...) sẽ ném ra
        // và yêu cầu vẫn giữ trạng thái Pending để chủ xe xử lý lại sau.
        var contract = await _contractService.CreateExtensionAsync(request.ContractId, request.AdditionalDays, ownerId, cancellationToken);

        request.Status = "Approved";
        request.RespondedBy = ownerId;
        request.RespondedAt = DateTime.UtcNow;
        _extensionRequestRepository.Update(request);
        await _extensionRequestRepository.SaveChangesAsync(cancellationToken);

        await NotifyAsync(request, booking.CustomerId, "Yêu cầu gia hạn được duyệt",
            $"Chủ xe đã duyệt yêu cầu gia hạn {request.AdditionalDays} ngày. Hợp đồng phiên bản {contract.Version} đang chờ hai bên ký lại.",
            $"extension-request:{request.Id}:approve", cancellationToken);

        return ExtensionRequestResponse.From(request, contract.Id);
    }

    public async Task<ExtensionRequestResponse> RejectAsync(long id, long ownerId, string reason, CancellationToken cancellationToken = default)
    {
        var request = await _extensionRequestRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException("Yêu cầu gia hạn không tồn tại.");

        if (request.Status != "Pending")
            throw new ValidationException(["Yêu cầu này đã được xử lý."]);

        var booking = await _bookingRepository.GetByIdAsync(request.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.OwnerId != ownerId)
            throw new ValidationException(["Chỉ chủ xe của booking mới được từ chối yêu cầu gia hạn."]);

        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException(["Cần lý do từ chối yêu cầu gia hạn."]);

        request.Status = "Rejected";
        request.RespondedBy = ownerId;
        request.RejectReason = reason.Trim();
        request.RespondedAt = DateTime.UtcNow;
        _extensionRequestRepository.Update(request);
        await _extensionRequestRepository.SaveChangesAsync(cancellationToken);

        await NotifyAsync(request, booking.CustomerId, "Yêu cầu gia hạn bị từ chối",
            $"Chủ xe đã từ chối yêu cầu gia hạn {request.AdditionalDays} ngày. Lý do: {request.RejectReason}",
            $"extension-request:{request.Id}:reject", cancellationToken);

        return ExtensionRequestResponse.From(request);
    }

    private async Task NotifyAsync(ExtensionRequest request, long recipientId, string title, string body, string dedupeKey, CancellationToken cancellationToken)
    {
        if (recipientId <= 0)
            return;

        try
        {
            await _notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = recipientId,
                Type = "Contract",
                Title = title,
                Body = body,
                DataJson = JsonSerializer.Serialize(new
                {
                    extensionRequestId = request.Id,
                    bookingId = request.BookingId,
                    contractId = request.ContractId,
                    status = request.Status,
                    targetPath = request.CustomerId == recipientId
                        ? $"/customer/bookings/{request.BookingId}"
                        : $"/owner/bookings/{request.BookingId}",
                    action = $"ExtensionRequest{request.Status}"
                }),
                Channel = "InApp",
                DeduplicationKey = dedupeKey
            }, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Thông báo lỗi không làm hỏng thao tác yêu cầu/duyệt gia hạn.
        }

        try
        {
            var source = await _contractRepository.GetSnapshotSourceAsync(request.BookingId, cancellationToken);
            var recipient = request.CustomerId == recipientId ? source.Customer : source.Owner;
            if (recipient is not null && !string.IsNullOrWhiteSpace(recipient.Email))
            {
                await _emailSender.SendNotificationAsync(
                    recipient.Email,
                    recipient.FullName ?? "MoveVN",
                    title,
                    body,
                    cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Email không thành công không làm hỏng thao tác yêu cầu/duyệt gia hạn.
        }
    }
}
