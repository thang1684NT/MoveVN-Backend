using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Contracts.Services;

public class ContractService : IContractService
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IContractRepository _contractRepository;
    private readonly IBookingRepository _bookingRepository;
    private readonly IOtpService _otpService;
    private readonly IEmailSender _emailSender;
    private readonly IContractPdfGenerator _pdfGenerator;
    private readonly INotificationService _notificationService;

    public ContractService(
        IContractRepository contractRepository,
        IBookingRepository bookingRepository,
        IOtpService otpService,
        IEmailSender emailSender,
        IContractPdfGenerator pdfGenerator,
        INotificationService notificationService)
    {
        _contractRepository = contractRepository;
        _bookingRepository = bookingRepository;
        _otpService = otpService;
        _emailSender = emailSender;
        _pdfGenerator = pdfGenerator;
        _notificationService = notificationService;
    }

    public async Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default)
    {
        var source = await _contractRepository.GetSnapshotSourceAsync(bookingId, cancellationToken);
        var booking = source.Booking
            ?? throw new NotFoundException("Booking không tồn tại.");

        var creatableStatuses = new[] { "Approved", "DepositPaid" };
        if (!creatableStatuses.Contains(booking.Status))
            throw new ValidationException(["Chỉ có thể tạo hợp đồng khi booking đã được duyệt (Approved), đã đặt cọc hoặc đã xác nhận."]);

        var hasLive = await _contractRepository.HasLiveContractAsync(bookingId, cancellationToken);
        if (hasLive)
            throw new ValidationException(
                ["Booking này đã có hợp đồng đang soạn / chờ ký / quá hạn / đang hiệu lực. Hoàn tất hợp đồng hiện tại trước khi tạo hợp đồng mới."]);

        // Cho phép dựng lại hợp đồng sau khi phiên bản cũ ở trạng thái kết thúc
        // (Cancelled/Terminated/Completed/Superseded) mà không vi phạm unique index
        // (contract_number, version): version mới phải tăng lên so với phiên bản gần nhất.
        var latest = await _contractRepository.GetLatestByBookingAsync(bookingId, cancellationToken);

        var now = DateTime.UtcNow;
        var contract = new Contract
        {
            BookingId = booking.Id,
            ContractNumber = $"HD-{booking.BookingCode}",
            Version = latest is null ? "1.0" : NextMajorVersion(latest.Version),
            VerificationCode = GenerateVerificationCode(),
            Status = ContractStatus.Draft,
            SignMethod = "OTP",
            OwnerId = booking.OwnerId,
            OwnerSignStatus = ContractSignStatus.Unsigned,
            CustomerId = booking.CustomerId,
            CustomerSignStatus = ContractSignStatus.Unsigned,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };

        contract.DataSnapshotJson = JsonSerializer.Serialize(BuildSnapshot(source, contract), SnapshotJsonOptions);

        await _contractRepository.AddAsync(contract, cancellationToken);
        await _contractRepository.SaveChangesAsync(cancellationToken);
        return contract;
    }

    public async Task<Contract> CreateExtensionAsync(long previousContractId, int additionalDays, long createdBy, CancellationToken cancellationToken = default)
    {
        if (additionalDays < 1)
            throw new ValidationException(["Số ngày gia hạn phải lớn hơn 0."]);
        if (additionalDays > 90)
            throw new ValidationException(["Số ngày gia hạn tối đa là 90 ngày."]);

        var previous = await _contractRepository.GetByIdAsync(previousContractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        var latest = await _contractRepository.GetLatestByBookingAsync(previous.BookingId, cancellationToken);
        if (latest is null || latest.Id != previous.Id)
            throw new ValidationException(["Chỉ được gia hạn phiên bản hợp đồng mới nhất của booking."]);

        if (previous.Status != ContractStatus.Active && previous.Status != ContractStatus.Overdue)
            throw new ValidationException(["Chỉ có thể gia hạn hợp đồng đang hiệu lực (Active) hoặc đã quá hạn (Overdue)."]);

        var previousSnapshot = string.IsNullOrWhiteSpace(previous.DataSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<ContractSnapshot>(previous.DataSnapshotJson, SnapshotJsonOptions);
        if (previousSnapshot is null)
            throw new ValidationException(["Không thể đọc nội dung hợp đồng hiện tại."]);

        var extendedEndDate = previousSnapshot.Schedule.EndDate.AddDays(additionalDays);
        var hasOverlap = await _bookingRepository.HasOverlapAsync(
            previousSnapshot.Vehicle.VehicleId,
            previousSnapshot.Schedule.StartDate,
            extendedEndDate,
            previous.BookingId,
            cancellationToken);
        if (hasOverlap)
            throw new ValidationException(["Không thể gia hạn: xe đã có booking/lịch chặn khác trong khoảng thời gian gia hạn."]);

        var now = DateTime.UtcNow;
        var nextVersionValue = decimal.Parse(previous.Version, CultureInfo.InvariantCulture) + 0.1m;
        var contract = new Contract
        {
            BookingId = previous.BookingId,
            ContractNumber = previous.ContractNumber,
            Version = nextVersionValue.ToString("0.0", CultureInfo.InvariantCulture),
            VerificationCode = GenerateVerificationCode(),
            Status = ContractStatus.PendingSigning,
            SentAt = now,
            SignMethod = previous.SignMethod,
            OwnerId = previous.OwnerId,
            OwnerSignStatus = ContractSignStatus.Unsigned,
            CustomerId = previous.CustomerId,
            CustomerSignStatus = ContractSignStatus.Unsigned,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
        };

        contract.DataSnapshotJson = JsonSerializer.Serialize(
            BuildExtensionSnapshot(previousSnapshot, contract, additionalDays), SnapshotJsonOptions);

        // Phiên bản cũ bị thay thế (Superseded) khi phiên bản mới được tạo, dù bản cũ đã ký (Active) hay chưa ký (Overdue).
        previous.Status = ContractStatus.Superseded;
        previous.UpdatedAt = now;

        var booking = await _bookingRepository.GetByIdAsync(previous.BookingId, cancellationToken);
        if (booking is not null)
        {
            var extensionSnapshot = JsonSerializer.Deserialize<ContractSnapshot>(contract.DataSnapshotJson, SnapshotJsonOptions) ?? previousSnapshot;
            booking.EndDate = extensionSnapshot.Schedule.EndDate;
            booking.TotalDays = extensionSnapshot.Schedule.TotalDays;
            booking.BasePrice = extensionSnapshot.Money.BasePrice;
            booking.PlatformFee = extensionSnapshot.Money.PlatformFee;
            booking.TotalAmount = extensionSnapshot.Money.TotalAmount;

            var existingDates = (await _bookingRepository.GetPricingDetailsAsync(booking.Id, cancellationToken))
                .Select(x => x.RentalDate)
                .ToHashSet();
            var newPricing = extensionSnapshot.PricingDetails
                .Where(x => !existingDates.Contains(x.RentalDate))
                .Select(x => new BookingPricingDetail
                {
                    BookingId = booking.Id,
                    RentalDate = x.RentalDate,
                    BasePrice = x.BasePrice,
                    DemandRate = x.DemandRate,
                    TotalAdjustment = x.TotalAdjustment,
                    FinalMultiplier = x.FinalDailyPrice > 0 ? x.FinalDailyPrice / x.BasePrice : 1m,
                    FinalDailyPrice = x.FinalDailyPrice,
                    AppliedRuleNames = "[]",
                    CreatedAt = now,
                })
                .ToList();
            if (newPricing.Count > 0)
                await _bookingRepository.AddPricingDetailsAsync(newPricing, cancellationToken);
        }

        await _contractRepository.AddAsync(contract, cancellationToken);
        await _contractRepository.SaveChangesAsync(cancellationToken);
        await NotifySendForSigningAsync(contract, cancellationToken);
        return contract;
    }

    public async Task SendForSigningAsync(long contractId, long senderId, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        if (contract.Status != ContractStatus.Draft)
            throw new ValidationException(["Chỉ hợp đồng ở trạng thái soạn thảo (Draft) mới được gửi để ký."]);

        var now = DateTime.UtcNow;
        contract.Status = ContractStatus.PendingSigning;
        contract.SentAt = now;
        contract.UpdatedAt = now;

        await _contractRepository.SaveChangesAsync(cancellationToken);

        await NotifySendForSigningAsync(contract, cancellationToken);
    }

    public async Task SendViewOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        await _otpService.CreateOtpAsync(email, OtpPurpose.ContractView, userId, ipAddress, cancellationToken, contractId);
        await _contractRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task<ContractContentDto> VerifyViewOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        await _otpService.VerifyOtpAsync(email, otp, OtpPurpose.ContractView, cancellationToken, contractId);
        await _contractRepository.SaveChangesAsync(cancellationToken);

        return BuildContent(contract);
    }

    public async Task SendSignOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        if (contract.Status != ContractStatus.PendingSigning)
            throw new ValidationException(["Hợp đồng chưa ở trạng thái chờ ký (PendingSigning) hoặc đã ký xong."]);

        var isOwner = contract.OwnerId == userId;
        if ((isOwner && contract.OwnerSignStatus == ContractSignStatus.Signed)
            || (!isOwner && contract.CustomerSignStatus == ContractSignStatus.Signed))
            throw new ValidationException(["Bạn đã ký hợp đồng này rồi."]);

        await _otpService.CreateOtpAsync(email, OtpPurpose.ContractSign, userId, ipAddress, cancellationToken, contractId);
        await _contractRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task VerifySignOtpAsync(long contractId, long userId, string otp, string? ipAddress = null, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        if (contract.Status != ContractStatus.PendingSigning)
            throw new ValidationException(["Hợp đồng chưa ở trạng thái chờ ký (PendingSigning) hoặc đã ký xong."]);

        var isOwner = contract.OwnerId == userId;
        var now = DateTime.UtcNow;

        if (isOwner)
        {
            if (contract.OwnerSignStatus == ContractSignStatus.Signed)
                throw new ValidationException(["Bạn đã ký hợp đồng này rồi."]);

            await _otpService.VerifyOtpAsync(email, otp, OtpPurpose.ContractSign, cancellationToken, contractId);

            contract.OwnerSignStatus = ContractSignStatus.Signed;
            contract.OwnerSignedAt = now;
            contract.OwnerSignedByIp = ipAddress;
        }
        else
        {
            if (contract.CustomerSignStatus == ContractSignStatus.Signed)
                throw new ValidationException(["Bạn đã ký hợp đồng này rồi."]);

            await _otpService.VerifyOtpAsync(email, otp, OtpPurpose.ContractSign, cancellationToken, contractId);

            contract.CustomerSignStatus = ContractSignStatus.Signed;
            contract.CustomerSignedAt = now;
            contract.CustomerSignedByIp = ipAddress;
        }

        // Chống signing race: 2 bên ký đồng thời trong 2 request, nếu mỗi request lưu theo dữ
        // liệu đọc ban đầu sẽ ghi đè chữ ký của bên kia (lost update). Refresh lại trạng thái
        // đã persist của bên kia rồi mới chốt — chỉ ghi đúng cột của mình, giữ cột bên kia theo
        // giá trị mới nhất.
        var refreshed = await _contractRepository.GetByIdAsNoTrackingAsync(contractId, cancellationToken);
        if (refreshed is not null)
        {
            if (isOwner)
            {
                contract.CustomerSignStatus = refreshed.CustomerSignStatus;
                contract.CustomerSignedAt = refreshed.CustomerSignedAt;
                contract.CustomerSignedByIp = refreshed.CustomerSignedByIp;
            }
            else
            {
                contract.OwnerSignStatus = refreshed.OwnerSignStatus;
                contract.OwnerSignedAt = refreshed.OwnerSignedAt;
                contract.OwnerSignedByIp = refreshed.OwnerSignedByIp;
            }
        }

        if (contract.OwnerSignStatus == ContractSignStatus.Signed
            && contract.CustomerSignStatus == ContractSignStatus.Signed)
        {
            contract.Status = ContractStatus.Active;
        }

        contract.UpdatedAt = now;
        await _contractRepository.SaveChangesAsync(cancellationToken);

        if (contract.Status == ContractStatus.Active)
        {
            await NotifyParticipantsAsync(
                contract,
                "Hợp đồng đã có hiệu lực",
                $"Hợp đồng {contract.ContractNumber} (phiên bản {contract.Version}) đã được hai bên ký và có hiệu lực.",
                cancellationToken);
        }
    }

    public async Task<ContractContentDto> GetContentAsync(long contractId, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        return BuildContent(contract);
    }

    public async Task<byte[]> ExportPdfAsync(long contractId, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        if (contract.OwnerSignStatus != ContractSignStatus.Signed
            || contract.CustomerSignStatus != ContractSignStatus.Signed)
        {
            throw new ValidationException(["Chỉ có thể xuất PDF hợp đồng đã được hai bên ký điện tử."]);
        }

        var content = await GetContentAsync(contractId, cancellationToken);
        return _pdfGenerator.GeneratePdf(content);
    }

    public async Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => await _contractRepository.GetByIdAsync(id, cancellationToken);

    public async Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _contractRepository.GetByBookingAsync(bookingId, cancellationToken);

    public async Task<bool> HasActiveContractAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _contractRepository.HasActiveContractAsync(bookingId, cancellationToken);

    public async Task CancelLiveForBookingAsync(long bookingId, string reason, long? cancelledBy, CancellationToken cancellationToken = default)
    {
        var live = await _contractRepository.GetActiveByBookingAsync(bookingId, cancellationToken);
        if (live.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var changed = new List<Contract>();
        foreach (var contract in live)
        {
            if (contract.Status == ContractStatus.Completed || contract.Status == ContractStatus.Cancelled)
                continue;

            contract.Status = contract.Status == ContractStatus.Active
                ? ContractStatus.Terminated
                : ContractStatus.Cancelled;
            contract.CancelledBy = cancelledBy;
            contract.CancelReason = reason;
            contract.CancelledAt = now;
            contract.UpdatedAt = now;
            changed.Add(contract);
        }

        await _contractRepository.SaveChangesAsync(cancellationToken);
        foreach (var contract in changed)
        {
            var action = contract.Status == ContractStatus.Terminated ? "chấm dứt" : "hủy";
            await NotifyParticipantsAsync(
                contract,
                $"Hợp đồng đã bị {action}",
                $"Hợp đồng {contract.ContractNumber} (phiên bản {contract.Version}) đã bị {action}. Lý do: {reason}",
                cancellationToken);
        }
    }

    public async Task CompleteLiveForBookingAsync(long bookingId, long? completedBy, CancellationToken cancellationToken = default)
    {
        var live = await _contractRepository.GetActiveByBookingAsync(bookingId, cancellationToken);
        if (live.Count == 0)
            return;

        var now = DateTime.UtcNow;
        var completed = new List<Contract>();
        foreach (var contract in live)
        {
            if (contract.Status != ContractStatus.Active)
                continue;

            contract.Status = ContractStatus.Completed;
            contract.CompletedBy = completedBy;
            contract.CompletedAt = now;
            contract.UpdatedAt = now;
            completed.Add(contract);
        }

        await _contractRepository.SaveChangesAsync(cancellationToken);
        foreach (var contract in completed)
        {
            await NotifyParticipantsAsync(
                contract,
                "Hợp đồng đã hoàn tất",
                $"Hợp đồng {contract.ContractNumber} (phiên bản {contract.Version}) đã hoàn tất sau khi check-out và đối soát.",
                cancellationToken);
        }
    }

    public async Task CancelContractAsync(long contractId, long cancelledBy, string reason, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        if (contract.Status != ContractStatus.Draft)
            throw new ValidationException(["Chỉ có thể hủy hợp đồng đang soạn thảo (Draft). Phải chấm dứt hợp đồng đã ký qua luồng hủy booking."]);

        var now = DateTime.UtcNow;
        contract.Status = ContractStatus.Cancelled;
        contract.CancelledBy = cancelledBy;
        contract.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Hủy hợp đồng đang soạn thảo." : reason.Trim();
        contract.CancelledAt = now;
        contract.UpdatedAt = now;

        await _contractRepository.SaveChangesAsync(cancellationToken);

        await NotifyParticipantsAsync(
            contract,
            "Hợp đồng đã bị hủy",
            $"Hợp đồng {contract.ContractNumber} (phiên bản {contract.Version}) đã bị hủy. Lý do: {contract.CancelReason}",
            cancellationToken);
    }

    private async Task NotifySendForSigningAsync(Contract contract, CancellationToken cancellationToken)
    {
        try
        {
            var source = await _contractRepository.GetSnapshotSourceAsync(contract.BookingId, cancellationToken);
            var title = "Hợp đồng chờ ký";
            var body = $"Hợp đồng {contract.ContractNumber} (phiên bản {contract.Version}) đã sẵn sàng để ký. " +
                       $"Mã xác minh hợp đồng: {contract.VerificationCode}. Vui lòng vào mục Hợp đồng của booking để xem và ký bằng OTP.";

            if (source.Owner is not null && !string.IsNullOrWhiteSpace(source.Owner.Email))
            {
                await _emailSender.SendNotificationAsync(
                    source.Owner.Email,
                    source.Owner.FullName ?? "Chủ xe",
                    title,
                    body,
                    cancellationToken);
            }

            if (source.Customer is not null && !string.IsNullOrWhiteSpace(source.Customer.Email))
            {
                await _emailSender.SendNotificationAsync(
                    source.Customer.Email,
                    source.Customer.FullName ?? "Khách hàng",
                    title,
                    body,
                    cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Email không thành công không làm hỏng thao tác gửi ký.
        }
    }

    private async Task NotifyParticipantsAsync(
        Contract contract,
        string title,
        string body,
        CancellationToken cancellationToken)
    {
        try
        {
            var source = await _contractRepository.GetSnapshotSourceAsync(contract.BookingId, cancellationToken);

            if (source.Owner is not null && !string.IsNullOrWhiteSpace(source.Owner.Email))
            {
                await _emailSender.SendNotificationAsync(
                    source.Owner.Email,
                    source.Owner.FullName ?? "Chủ xe",
                    title,
                    body,
                    cancellationToken);
            }

            if (source.Customer is not null && !string.IsNullOrWhiteSpace(source.Customer.Email))
            {
                await _emailSender.SendNotificationAsync(
                    source.Customer.Email,
                    source.Customer.FullName ?? "Khách hàng",
                    title,
                    body,
                    cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A notification failure must not roll back a legally recorded state transition.
        }

        await NotifyInAppAsync(contract, title, body, cancellationToken);
    }

    private async Task NotifyInAppAsync(
        Contract contract,
        string title,
        string body,
        CancellationToken cancellationToken)
    {
        var participants = new[]
        {
            new { UserId = contract.OwnerId, Role = "owner" },
            new { UserId = contract.CustomerId, Role = "customer" },
        }
        .Where(x => x.UserId > 0)
        .ToList();

        foreach (var participant in participants)
        {
            try
            {
                var dedupeKey = $"contract:{contract.Id}:{contract.Status}:{participant.Role}";
                await _notificationService.CreateAsync(new CreateNotificationRequest
                {
                    UserId = participant.UserId,
                    Type = "Contract",
                    Title = title,
                    Body = body,
                    DataJson = JsonSerializer.Serialize(new
                    {
                        contractId = contract.Id,
                        contractNumber = contract.ContractNumber,
                        version = contract.Version,
                        bookingId = contract.BookingId,
                        status = contract.Status,
                        roleTarget = participant.Role,
                        targetPath = participant.Role == "owner"
                            ? $"/owner/bookings/{contract.BookingId}"
                            : $"/customer/bookings/{contract.BookingId}",
                        action = $"Contract{contract.Status}"
                    }),
                    Channel = "InApp",
                    DeduplicationKey = dedupeKey
                }, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // A notification failure must not roll back a legally recorded state transition.
            }
        }
    }

    private async Task<(Contract Contract, string Email)> EnsurePartyAsync(long contractId, long userId, CancellationToken cancellationToken)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        if (contract.OwnerId != userId && contract.CustomerId != userId)
            throw new ValidationException(["Bạn không phải là bên trong hợp đồng này."]);

        var email = await _contractRepository.GetUserEmailByIdAsync(userId, cancellationToken);
        if (string.IsNullOrWhiteSpace(email))
            throw new ValidationException(["Không tìm thấy email của bạn. Vui lòng cập nhật email trước khi thực hiện thao tác này."]);

        return (contract, email);
    }

    private static ContractContentDto BuildContent(Contract contract)
    {
        var snapshot = string.IsNullOrWhiteSpace(contract.DataSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<ContractSnapshot>(contract.DataSnapshotJson, SnapshotJsonOptions);

        return new ContractContentDto
        {
            Id = contract.Id,
            BookingId = contract.BookingId,
            ContractNumber = contract.ContractNumber,
            VerificationCode = contract.VerificationCode,
            Version = contract.Version,
            Status = contract.Status,
            SignMethod = contract.SignMethod,
            OwnerId = contract.OwnerId,
            OwnerSignStatus = contract.OwnerSignStatus,
            OwnerSignedAt = contract.OwnerSignedAt,
            CustomerId = contract.CustomerId,
            CustomerSignStatus = contract.CustomerSignStatus,
            CustomerSignedAt = contract.CustomerSignedAt,
            CreatedBy = contract.CreatedBy,
            CreatedAt = contract.CreatedAt,
            SentAt = contract.SentAt,
            CancelledBy = contract.CancelledBy,
            CancelReason = contract.CancelReason,
            CancelledAt = contract.CancelledAt,
            CompletedBy = contract.CompletedBy,
            CompletedAt = contract.CompletedAt,
            Data = snapshot,
        };
    }

    private static ContractSnapshot BuildSnapshot(ContractSnapshotSource source, Contract contract)
    {
        var booking = source.Booking!;
        var vehicle = source.Vehicle;

        return new ContractSnapshot
        {
            ContractNumber = contract.ContractNumber,
            Version = contract.Version,
            SignMethod = contract.SignMethod,
            BookingCode = booking.BookingCode,
            CreatedAt = contract.CreatedAt,
            Owner = new ContractPartyInfo
            {
                UserId = booking.OwnerId,
                FullName = source.Owner?.FullName ?? string.Empty,
                Phone = source.Owner?.Phone,
                Email = source.Owner?.Email,
                NationalIdMasked = source.OwnerProfile?.NationalIdMasked,
                Address = source.OwnerProfile?.Address,
            },
            Customer = new ContractPartyInfo
            {
                UserId = booking.CustomerId,
                FullName = source.CustomerProfile?.VerifiedFullName
                    ?? source.Customer?.FullName
                    ?? string.Empty,
                Phone = source.Customer?.Phone,
                Email = source.Customer?.Email,
                NationalIdMasked = source.CustomerProfile?.NationalIdMasked,
                Address = source.CustomerProfile?.Address,
                DriverLicenseClass = source.CustomerLicense?.LicenseClass,
                DriverLicenseNumber = MaskLicense(source.CustomerLicense?.LicenseNumber),
            },
            Vehicle = vehicle is null
                ? new ContractVehicleInfo()
                : new ContractVehicleInfo
                {
                    VehicleId = vehicle.Id,
                    Brand = vehicle.Brand?.Name ?? string.Empty,
                    Model = vehicle.Model?.Name ?? string.Empty,
                    Variant = vehicle.Variant?.Name,
                    VehicleType = vehicle.VehicleType,
                    LicensePlate = vehicle.LicensePlate,
                    Year = vehicle.Year,
                    Address = vehicle.Address,
                    PricePerDay = vehicle.PricePerDay,
                },
            Schedule = new ContractScheduleInfo
            {
                StartDate = booking.StartDate,
                EndDate = booking.EndDate,
                TotalDays = booking.TotalDays,
                PickupAddress = booking.PickupAddress,
                ReturnAddress = booking.ReturnAddress,
                CustomerNote = booking.CustomerNote,
            },
            Money = new ContractMoneyInfo
            {
                BasePrice = booking.BasePrice,
                PlatformFee = booking.PlatformFee,
                PromotionDiscount = booking.PromotionDiscount,
                DepositAmount = booking.DepositAmount,
                SecurityDepositAmount = booking.SecurityDepositAmount,
                TotalAmount = booking.TotalAmount,
            },
            SurchargeTerms = source.SurchargeTerms.Select(t => new ContractSurchargeTerm
            {
                FeeType = t.FeeType,
                Name = t.Name,
                Description = t.Description,
                CalculationMethod = t.CalculationMethod,
                UnitPrice = t.UnitPrice,
                IncludedKm = t.IncludedKm,
                AllowanceScope = t.AllowanceScope,
                LateGraceHours = t.LateGraceHours,
                LateDayThresholdHours = t.LateDayThresholdHours,
                LateDailyRate = t.LateDailyRate,
                MaxAmount = t.MaxAmount,
            }).ToList(),
            PricingDetails = source.PricingDetails.Select(p => new ContractPricingDay
            {
                RentalDate = p.RentalDate,
                BasePrice = p.BasePrice,
                DemandRate = p.DemandRate,
                TotalAdjustment = p.TotalAdjustment,
                FinalDailyPrice = p.FinalDailyPrice,
            }).ToList(),
        };
    }

    private static ContractSnapshot BuildExtensionSnapshot(ContractSnapshot previous, Contract contract, int additionalDays)
    {
        // Ưu tiên giá trung bình FinalDailyPrice từ pricing details; fallback BasePrice / TotalDays.
        var dailyRate = previous.PricingDetails.Count > 0
            ? Math.Round(previous.PricingDetails.Average(p => p.FinalDailyPrice), 0)
            : previous.Schedule.TotalDays > 0
                ? Math.Round(previous.Money.BasePrice / previous.Schedule.TotalDays, 0)
                : previous.Money.BasePrice;

        var extensionAmount = Math.Round(dailyRate * additionalDays, 0);
        var newBasePrice = previous.Money.BasePrice + extensionAmount;
        var platformFeeRate = previous.Money.BasePrice > 0
            ? previous.Money.PlatformFee / previous.Money.BasePrice
            : 0m;
        var newPlatformFee = Math.Round(newBasePrice * platformFeeRate, 0);
        var newTotalAmount = newBasePrice + newPlatformFee - previous.Money.PromotionDiscount;

        var existingPricing = previous.PricingDetails.ToList();
        var nextRentalDate = previous.Schedule.EndDate;
        for (var i = 0; i < additionalDays; i++)
        {
            nextRentalDate = nextRentalDate.Date.AddDays(1);
            existingPricing.Add(new ContractPricingDay
            {
                RentalDate = DateOnly.FromDateTime(nextRentalDate),
                BasePrice = dailyRate,
                DemandRate = 1m,
                TotalAdjustment = 0m,
                FinalDailyPrice = dailyRate,
            });
        }

        return new ContractSnapshot
        {
            ContractNumber = contract.ContractNumber,
            Version = contract.Version,
            SignMethod = contract.SignMethod,
            BookingCode = previous.BookingCode,
            CreatedAt = contract.CreatedAt,
            Owner = previous.Owner,
            Customer = previous.Customer,
            Vehicle = previous.Vehicle,
            Schedule = new ContractScheduleInfo
            {
                StartDate = previous.Schedule.StartDate,
                EndDate = previous.Schedule.EndDate.AddDays(additionalDays),
                TotalDays = previous.Schedule.TotalDays + additionalDays,
                PickupAddress = previous.Schedule.PickupAddress,
                ReturnAddress = previous.Schedule.ReturnAddress,
                CustomerNote = previous.Schedule.CustomerNote,
            },
            Money = new ContractMoneyInfo
            {
                BasePrice = newBasePrice,
                PlatformFee = newPlatformFee,
                PromotionDiscount = previous.Money.PromotionDiscount,
                DepositAmount = previous.Money.DepositAmount,
                SecurityDepositAmount = previous.Money.SecurityDepositAmount,
                TotalAmount = newTotalAmount,
            },
            SurchargeTerms = previous.SurchargeTerms,
            PricingDetails = existingPricing,
        };
    }

    private static string? MaskLicense(string? licenseNumber)
    {
        if (string.IsNullOrWhiteSpace(licenseNumber))
            return null;

        return licenseNumber.Length <= 4
            ? licenseNumber
            : $"****{licenseNumber[^4..]}";
    }

    private static string GenerateVerificationCode()
    {
        var value = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4), 0) % 1_000_000;
        return value.ToString("D6");
    }

    private static string NextMajorVersion(string currentVersion)
    {
        var major = decimal.TryParse(currentVersion, CultureInfo.InvariantCulture, out var parsed)
            ? (int)Math.Floor(parsed)
            : 0;
        return $"{major + 1}.0";
    }
}
