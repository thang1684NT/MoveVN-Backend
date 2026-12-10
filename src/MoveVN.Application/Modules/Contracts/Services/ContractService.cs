using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.DriverLicenses.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.UserSecurity.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using Microsoft.Extensions.Configuration;

namespace MoveVN.Application.Modules.Contracts.Services;

public class ContractService : IContractService
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);
    private const string BookingDepositTopUpType = "BookingDepositTopUp";

    private readonly IContractRepository _contractRepository;
    private readonly IBookingRepository _bookingRepository;
    private readonly IWalletRepository _walletRepository;
    private readonly IPaymentRepository _paymentRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ISystemConfigService _systemConfigService;
    private readonly IRedisLockService _redisLockService;
    private readonly IOtpService _otpService;
    private readonly IEmailSender _emailSender;
    private readonly IContractPdfGenerator _pdfGenerator;
    private readonly INotificationService _notificationService;
    private readonly IContractViewGrantService _contractViewGrantService;
    private readonly IPinService _pinService;
    private readonly IEncryptionService _encryptionService;
    private readonly IContractAuditLogService _contractAuditLogService;
    private readonly IAuditLogService _auditLogService;
    private readonly IPayOsService _payOsService;
    private readonly ICustomerDriverLicenseRepository? _customerLicenseRepository;
    private readonly string _frontendUrl;

    public ContractService(
        IContractRepository contractRepository,
        IBookingRepository bookingRepository,
        IWalletRepository walletRepository,
        IPaymentRepository paymentRepository,
        IUnitOfWork unitOfWork,
        ISystemConfigService systemConfigService,
        IRedisLockService redisLockService,
        IOtpService otpService,
        IEmailSender emailSender,
        IContractPdfGenerator pdfGenerator,
        INotificationService notificationService,
        IContractViewGrantService contractViewGrantService,
        IPinService pinService,
        IEncryptionService encryptionService,
        IContractAuditLogService contractAuditLogService,
        IAuditLogService auditLogService,
        IPayOsService? payOsService = null,
        IConfiguration? configuration = null,
        ICustomerDriverLicenseRepository? customerLicenseRepository = null)
    {
        _contractRepository = contractRepository;
        _bookingRepository = bookingRepository;
        _walletRepository = walletRepository;
        _paymentRepository = paymentRepository;
        _unitOfWork = unitOfWork;
        _systemConfigService = systemConfigService;
        _redisLockService = redisLockService;
        _otpService = otpService;
        _emailSender = emailSender;
        _pdfGenerator = pdfGenerator;
        _notificationService = notificationService;
        _contractViewGrantService = contractViewGrantService;
        _pinService = pinService;
        _encryptionService = encryptionService;
        _contractAuditLogService = contractAuditLogService;
        _auditLogService = auditLogService;
        _payOsService = payOsService;
        _customerLicenseRepository = customerLicenseRepository;
        _frontendUrl = (configuration?["FRONTEND_URL"] ?? "http://localhost:5173").TrimEnd('/');
    }

    public async Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default)
    {
        var source = await _contractRepository.GetSnapshotSourceAsync(bookingId, cancellationToken);
        var booking = source.Booking
            ?? throw new NotFoundException("Booking không tồn tại.");

        var creatableStatuses = new[] { "Approved", "DepositPaid" };
        if (!creatableStatuses.Contains(booking.Status))
            throw new ValidationException(["Chỉ có thể tạo hợp đồng khi booking đã được duyệt (Approved), đã đặt cọc hoặc đã xác nhận."]);

        await _bookingRepository.EnsureAvailableAsync(booking, cancellationToken);
        var hasLive = await _contractRepository.HasLiveContractAsync(bookingId, cancellationToken);
        if (hasLive)
            throw new AppException(ErrorCode.CONTRACT_ALREADY_EXISTS);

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
            // Tạo là gửi ký luôn (không giữ bước nháp riêng): hợp đồng tạo ra
            // ở trạng thái chờ ký để hai bên ký OTP ngay, giống luồng gia hạn.
            Status = ContractStatus.PendingSigning,
            SignMethod = "OTP",
            OwnerId = booking.OwnerId,
            OwnerSignStatus = ContractSignStatus.Unsigned,
            CustomerId = booking.CustomerId,
            CustomerSignStatus = ContractSignStatus.Unsigned,
            CreatedBy = createdBy,
            CreatedAt = now,
            UpdatedAt = now,
            SentAt = now,
        };

        contract.DataSnapshotJson = _encryptionService.ProtectDocument(JsonSerializer.Serialize(BuildSnapshot(source, contract), SnapshotJsonOptions))!;

        await _contractRepository.AddAsync(contract, cancellationToken);
        await _contractRepository.SaveChangesAsync(cancellationToken);
        await LogContractAuditAsync(contract, createdBy, "Contract.Create", null, contract.Status,
            new { contract.ContractNumber, contract.Version }, cancellationToken);
        await LogContractAuditAsync(contract, createdBy, "Contract.SendForSigning", null, contract.Status,
            new { contract.ContractNumber, contract.Version }, cancellationToken);
        await NotifySendForSigningAsync(contract, cancellationToken);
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

        var contractLock = await _redisLockService.AcquireLockAsync($"contract:extend:{previous.BookingId}", TimeSpan.FromSeconds(30), cancellationToken);
        if (contractLock is null)
            throw new ValidationException(["Đang có yêu cầu gia hạn đang được xử lý cho booking này. Vui lòng thử lại sau."]);

        MoveVN.Application.Common.Interfaces.RedisLock? vehicleLock = null;
        try
        {
            var latest = await _contractRepository.GetLatestByBookingAsync(previous.BookingId, cancellationToken);
            if (latest is null || latest.Id != previous.Id)
                throw new ValidationException(["Chỉ được gia hạn phiên bản hợp đồng mới nhất của booking."]);

            if (previous.Status != ContractStatus.Active && previous.Status != ContractStatus.Overdue)
                throw new ValidationException(["Chỉ có thể gia hạn hợp đồng đang hiệu lực (Active) hoặc đã quá hạn (Overdue)."]);

            var previousSnapshot = string.IsNullOrWhiteSpace(previous.DataSnapshotJson)
                ? null
                : JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(previous.DataSnapshotJson)!, SnapshotJsonOptions);
            if (previousSnapshot is null)
                throw new ValidationException(["Không thể đọc nội dung hợp đồng hiện tại."]);

            var liveBooking = await _bookingRepository.GetByIdAsync(previous.BookingId, cancellationToken);
            if (liveBooking is null || liveBooking.Status is not ("DepositPaid" or "InProgress")
                || liveBooking.EscrowStatus != "Held" || liveBooking.EscrowSettledAt.HasValue)
                throw new ValidationException(["Chỉ gia hạn booking đang giữ cọc và chưa trả xe."]);

            await _bookingRepository.EnsureAvailableAsync(liveBooking, cancellationToken);
            vehicleLock = await _redisLockService.AcquireLockAsync($"booking:vehicle:{liveBooking.VehicleId}", TimeSpan.FromSeconds(30), cancellationToken);
            if (vehicleLock is null)
                throw new ValidationException(["Lịch xe đang được cập nhật. Vui lòng thử lại."]);

            var extendedEndDate = previousSnapshot.Schedule.EndDate.AddDays(additionalDays);

            // Gia hạn cũng phải tuân luật GPLX còn hạn đến ngày trả mới; nếu không,
            // khách có thể lách bằng cách đặt trong hạn rồi gia hạn vượt hạn GPLX.
            if (_customerLicenseRepository is not null && !string.IsNullOrWhiteSpace(previousSnapshot.Vehicle.VehicleType))
            {
                var customerLicense = await _customerLicenseRepository.GetByUserIdAndVehicleTypeAsync(
                    liveBooking.CustomerId, previousSnapshot.Vehicle.VehicleType, cancellationToken);
                BookingEligibilityRules.EnsureLicenseNotExpired(customerLicense, extendedEndDate);
            }

            var hasOverlap = await _bookingRepository.HasOverlapAsync(
                previousSnapshot.Vehicle.VehicleId,
                previousSnapshot.Schedule.StartDate,
                extendedEndDate,
                previous.BookingId,
                cancellationToken);
            if (hasOverlap)
                throw new ValidationException(["Không thể gia hạn: lịch xe bị trùng hoặc không còn đủ 60 phút kiểm tra, vệ sinh trước chuyến kế tiếp."]);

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

            var snapshot = BuildExtensionSnapshot(previousSnapshot, contract, additionalDays);
            snapshot.PreviousContractStatus = previous.Status;
            contract.DataSnapshotJson = _encryptionService.ProtectDocument(JsonSerializer.Serialize(snapshot, SnapshotJsonOptions))!;

            // Phiên bản cũ bị thay thế (Superseded) khi phiên bản mới được tạo, dù bản cũ đã ký (Active) hay chưa ký (Overdue).
            previous.Status = ContractStatus.Superseded;
            previous.UpdatedAt = now;

            var booking = await _bookingRepository.GetByIdAsync(previous.BookingId, cancellationToken);
            ExtensionDepositResult? depositResult = null;
            if (booking is not null)
            {
                var extensionSnapshot = JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(contract.DataSnapshotJson)!, SnapshotJsonOptions) ?? previousSnapshot;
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

                depositResult = await ApplyExtensionDepositAsync(booking, extensionSnapshot, previousSnapshot, contract, now, cancellationToken);
                extensionSnapshot.Money.DepositAmount = booking.DepositAmount;
                contract.DataSnapshotJson = _encryptionService.ProtectDocument(JsonSerializer.Serialize(extensionSnapshot, SnapshotJsonOptions))!;
            }

            await _contractRepository.AddAsync(contract, cancellationToken);
            await _contractRepository.SaveChangesAsync(cancellationToken);
            await LogContractAuditAsync(contract, createdBy, "Contract.Extend", previous.Status, contract.Status,
                new { FromVersion = previous.Version, ToVersion = contract.Version, additionalDays }, cancellationToken);
            await NotifySendForSigningAsync(contract, cancellationToken);
            if (booking is not null && depositResult is not null)
                await NotifyExtensionDepositOutcomeAsync(contract, depositResult, cancellationToken);
            return contract;
        }
        finally
        {
            if (vehicleLock is not null)
                await _redisLockService.ReleaseLockAsync(vehicleLock, cancellationToken);
            await _redisLockService.ReleaseLockAsync(contractLock, cancellationToken);
        }
    }

    private sealed record ExtensionDepositResult(decimal NewDeposit, decimal TopUp, bool CollectedByWallet, DateTime? PayDueAt);

    /// <summary>
    /// Tính cọc mới sau khi gia hạn và thu phần chênh lệch:
    /// - Ví đủ tiền: trừ ngay từ ví, cọc được giữ vào escrow, balance toàn bộ trong một lần SaveChanges (atomic).
    /// - Ví không đủ: tạo Payment Pending qua PayOS, khách phải thanh toán trước PaymentDueAt,
    ///   quá hạn job nền sẽ hủy yêu cầu gia hạn (CancelPendingExtensionAsync).
    /// </summary>
    private async Task<ExtensionDepositResult?> ApplyExtensionDepositAsync(
        Booking booking,
        ContractSnapshot extensionSnapshot,
        ContractSnapshot previousSnapshot,
        Contract contract,
        DateTime now,
        CancellationToken cancellationToken)
    {
        var vehicle = await _bookingRepository.GetVehicleByIdAsync(booking.VehicleId, cancellationToken);
        var effectiveDepositPercent = Math.Clamp(Math.Max(20m, vehicle?.DepositPercent ?? 20m), 0m, 100m);
        var newDeposit = Math.Round(extensionSnapshot.Money.TotalAmount * effectiveDepositPercent / 100m, 0);

        var paidDeposit = booking.EscrowStatus == "Held" && !booking.EscrowSettledAt.HasValue
            ? booking.EscrowAmount : 0m;

        var topUp = Math.Max(newDeposit - paidDeposit, 0m);
        if (topUp <= 0m)
        {
            booking.DepositAmount = Math.Max(booking.DepositAmount, newDeposit);
            return new ExtensionDepositResult(newDeposit, 0m, true, null);
        }

        var customerWallet = (await _walletRepository.FindAsync(w => w.UserId == booking.CustomerId, cancellationToken))
            .FirstOrDefault();

        var payment = new Payment
        {
            BookingId = booking.Id,
            PayerId = booking.CustomerId,
            Type = BookingDepositTopUpType,
            ContractVersion = contract.Version,
            Amount = topUp,
            Gateway = "Wallet",
            Status = PaymentStatus.Paid,
            IdempotencyKey = $"ext_topup_wallet_{booking.Id}_{contract.Version}",
            PaidAt = now,
            Note = $"Thanh toán cọc bổ sung khi gia hạn hợp đồng {contract.ContractNumber} (v{contract.Version})"
        };

        if (customerWallet is not null && customerWallet.Balance >= topUp)
        {
            payment.GatewayTransactionId = $"WALLET-TOPT-{booking.BookingCode}-{contract.Version}";
            await _paymentRepository.AddAsync(payment, cancellationToken);

            var walletTx = new WalletTransaction
            {
                WalletId = customerWallet.Id,
                Type = WalletTransactionType.BookingPayment,
                Amount = -topUp,
                BalanceAfter = customerWallet.Balance - topUp,
                ReferenceId = booking.Id,
                IdempotencyKey = $"bookingpayment_ext_topup_{booking.Id}_{contract.Version}",
                Note = $"Thanh toán cọc bổ sung khi gia hạn hợp đồng {contract.ContractNumber} (v{contract.Version})"
            };
            await _walletRepository.AddTransactionAsync(walletTx, cancellationToken);
            customerWallet.Balance -= topUp;
            customerWallet.TotalSpent += topUp;
            _walletRepository.Update(customerWallet);

            booking.DepositAmount = newDeposit;
            booking.EscrowAmount += topUp;
            booking.PaymentDueAt = null;
            booking.UpdatedAt = now;
            await _bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
            {
                BookingId = booking.Id,
                FromStatus = booking.Status,
                ToStatus = booking.Status,
                ChangedBy = booking.CustomerId,
                Note = $"Gia hạn hợp đồng {contract.ContractNumber} (v{contract.Version}): thu thêm cọc {topUp:N0}đ từ ví.",
                CreatedAt = now
            }, cancellationToken);

            return new ExtensionDepositResult(newDeposit, topUp, true, null);
        }

        // Ví không đủ: khách phải thanh toán PayOS trong thời gian cho phép; quá hạn job sẽ hủy gia hạn.
        var windowHours = await _systemConfigService.GetIntAsync(SystemConfigKeys.ExtTopupPayWindowHours, 24, cancellationToken);
        var dueAt = now.AddHours(Math.Max(1, windowHours));

        payment.Gateway = "PayOS";
        payment.Status = PaymentStatus.Pending;
        payment.PaidAt = null;
        await _paymentRepository.AddAsync(payment, cancellationToken);

        booking.DepositAmount = newDeposit;
        booking.PaymentDueAt = dueAt;
        booking.UpdatedAt = now;
        await _bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = booking.Status,
            ToStatus = booking.Status,
            ChangedBy = booking.CustomerId,
            Note = $"Gia hạn hợp đồng {contract.ContractNumber} (v{contract.Version}): cần thanh toán cọc bổ sung {topUp:N0}đ trước {dueAt:HH:mm dd/MM/yyyy} để hoàn tất.",
            CreatedAt = now
        }, cancellationToken);

        return new ExtensionDepositResult(newDeposit, topUp, false, dueAt);
    }

    /// <summary>
    /// Hủy một yêu cầu gia hạn đang chờ ký / chờ thanh toán cọc bổ sung (PaymentDueAt quá hạn
    /// hoặc người dùng hủy). Booking được khôi phục theo snapshot của phiên bản trước (Superseded),
    /// các giao dịch cọc bổ sung Pending bị hủy và hợp đồng trước quay lại Active.
    /// </summary>
    public async Task<bool> CancelPendingExtensionAsync(long contractId, string? reason, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        if (contract.Status != ContractStatus.PendingSigning)
            return false;

        var contractLock = await _redisLockService.AcquireLockAsync($"contract:extend:{contract.BookingId}", TimeSpan.FromSeconds(30), cancellationToken);
        if (contractLock is null)
            return false;

        try
        {
            var contracts = await _contractRepository.GetByBookingAsync(contract.BookingId, cancellationToken);
            var previous = contracts
                .Where(c => c.Id != contract.Id && c.ContractNumber == contract.ContractNumber)
                .Where(c => decimal.TryParse(c.Version, CultureInfo.InvariantCulture, out _))
                .Select(c => new { Contract = c, Version = decimal.Parse(c.Version, CultureInfo.InvariantCulture) })
                .Where(x => x.Version < decimal.Parse(contract.Version, CultureInfo.InvariantCulture))
                .OrderByDescending(x => x.Version)
                .FirstOrDefault()?.Contract;

            if (previous is null || previous.Status != ContractStatus.Superseded)
                return false;

            var unassigned = await _paymentRepository.FindAsync(p => p.BookingId == contract.BookingId
                && p.Type == BookingDepositTopUpType && p.ContractVersion == null
                && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.Pending), cancellationToken);
            if (unassigned.Count > 0)
                throw new ValidationException(["Có cọc gia hạn cũ chưa xác định phiên bản; cần đối soát trước khi hủy."]);

            var previousSnapshot = string.IsNullOrWhiteSpace(previous.DataSnapshotJson)
                ? null
                : JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(previous.DataSnapshotJson)!, SnapshotJsonOptions);
            if (previousSnapshot is null)
                return false;

            var booking = await _bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken);
            var pendingTopUps = (await _paymentRepository.FindAsync(
                p => p.BookingId == contract.BookingId
                     && p.Type == BookingDepositTopUpType
                     && p.ContractVersion == contract.Version
                     && p.Status == PaymentStatus.Pending,
                cancellationToken)).ToList();

            var now = DateTime.UtcNow;
            if (booking is not null)
            {
                booking.EndDate = previousSnapshot.Schedule.EndDate;
                // Snapshot hợp đồng không chứa giờ bù trả muộn (chỉ đổi EndDate booking):
                // giữ lại để hủy gia hạn không xóa giờ khách đã được bù.
                if (booking.LatePickupCompensatedAt is not null && booking.LatePickupCompensationHours > 0m)
                    booking.EndDate = booking.EndDate.AddHours((double)booking.LatePickupCompensationHours);
                booking.TotalDays = previousSnapshot.Schedule.TotalDays;
                booking.BasePrice = previousSnapshot.Money.BasePrice;
                booking.PlatformFee = previousSnapshot.Money.PlatformFee;
                booking.TotalAmount = previousSnapshot.Money.TotalAmount;
                booking.DepositAmount = previousSnapshot.Money.DepositAmount;
                booking.PaymentDueAt = null;
                booking.UpdatedAt = now;
                _bookingRepository.Update(booking);
                await _bookingRepository.RemovePricingDetailsAfterAsync(booking.Id, DateOnly.FromDateTime(previousSnapshot.Schedule.EndDate), cancellationToken);
                await _bookingRepository.AddStatusHistoryAsync(new BookingStatusHistory
                {
                    BookingId = booking.Id,
                    FromStatus = booking.Status,
                    ToStatus = booking.Status,
                    ChangedBy = null,
                    Note = $"Hủy yêu cầu gia hạn {contract.ContractNumber} (v{contract.Version}): khôi phục thông tin hợp đồng {previous.ContractNumber} (v{previous.Version}).",
                    CreatedAt = now
                }, cancellationToken);
            }

            foreach (var pending in pendingTopUps)
            {
                // Nếu đây là link PayOS đang chờ thanh toán (đã tạo link, có GatewayTransactionId),
                // hủy link tại PayOS để khách trả muộn không đổ tiền vào booking đã khôi phục về bản cũ.
                if (pending.Gateway == "PayOS" && pending.OrderCode.HasValue && _payOsService is not null)
                {
                    try
                    {
                        await _payOsService.CancelPaymentLinkAsync(
                            pending.OrderCode.Value,
                            $"Hủy yêu cầu gia hạn {contract.ContractNumber} (v{contract.Version}).");
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        // Best-effort: webhook cũng chặn payment không còn Pending.
                    }
                }
                pending.Status = PaymentStatus.Cancelled;
                pending.Note = (pending.Note ?? string.Empty) + " | Hết hạn thanh toán cọc bổ sung, yêu cầu gia hạn đã bị hủy.";
                _paymentRepository.Update(pending);
            }

            // Hoàn cọc bổ sung đã thu cho phiên bản gia hạn bị hủy (cọc chưa được dùng vì hợp đồng mới
            // không hiệu lực) — kể cả thanh toán bằng ví lẫn PayOS: trả lại ví khách, kéo giảm escrow
            // đúng bằng số tiền thu, tránh escrow phình vô lý và khách mất tiền mà không được lợi gì.
            var paidTopUps = (await _paymentRepository.FindAsync(
                p => p.BookingId == contract.BookingId
                     && p.Type == BookingDepositTopUpType
                     && p.ContractVersion == contract.Version
                     && p.Status == PaymentStatus.Paid,
                cancellationToken)).ToList();
            var refundKey = $"ext_topup_refund_{contract.BookingId}_{contract.Version}";
            if (booking is not null
                && paidTopUps.Count > 0
                && !await _walletRepository.TransactionExistsAsync(refundKey, cancellationToken))
            {
                var refunded = paidTopUps.Sum(p => p.Amount);
                if (booking.EscrowStatus != "Held" || booking.EscrowSettledAt.HasValue || refunded > booking.EscrowAmount)
                    throw new ValidationException(["Cọc gia hạn không khớp escrow; cần đối soát trước khi hoàn."]);
                var customerWallet = (await _walletRepository.FindAsync(w => w.UserId == booking.CustomerId, cancellationToken))
                    .FirstOrDefault() ?? throw new ValidationException(["Không tìm thấy ví nhận hoàn cọc."]);
                if (customerWallet is not null && refunded > 0m)
                {
                    customerWallet.Balance += refunded;
                    customerWallet.TotalSpent = Math.Max(customerWallet.TotalSpent - refunded, 0m);
                    customerWallet.UpdatedAt = now;
                    _walletRepository.Update(customerWallet);
                    await _walletRepository.AddTransactionAsync(new WalletTransaction
                    {
                        WalletId = customerWallet.Id,
                        Type = WalletTransactionType.Refund,
                        Amount = refunded,
                        BalanceAfter = customerWallet.Balance,
                        ReferenceId = contract.BookingId,
                        IdempotencyKey = refundKey,
                        Note = $"Hoàn cọc bổ sung {refunded:N0}đ khi hủy gia hạn {contract.ContractNumber} (v{contract.Version}).",
                        Status = "Completed",
                        CreatedAt = now,
                    }, cancellationToken);
                    booking.EscrowAmount = Math.Max(booking.EscrowAmount - refunded, 0m);
                }

                foreach (var paid in paidTopUps)
                {
                    paid.Status = PaymentStatus.Refunded;
                    paid.RefundedAt = now;
                    paid.RefundedAmount = paid.Amount;
                    paid.Note = (paid.Note ?? string.Empty) + $" | Hoàn cọc bổ sung về ví ({refundKey}).";
                    _paymentRepository.Update(paid);
                }
            }

            contract.Status = ContractStatus.Cancelled;
            contract.CancelReason = string.IsNullOrWhiteSpace(reason)
                ? "Hết hạn thanh toán cọc bổ sung khi gia hạn."
                : reason;
            contract.CancelledAt = now;
            contract.UpdatedAt = now;
            _contractRepository.Update(contract);

            var cancelledSnapshot = JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(contract.DataSnapshotJson)!, SnapshotJsonOptions);
            previous.Status = cancelledSnapshot?.PreviousContractStatus ??
                (previous.OwnerSignStatus == ContractSignStatus.Signed && previous.CustomerSignStatus == ContractSignStatus.Signed
                    ? ContractStatus.Active : ContractStatus.Overdue);
            previous.UpdatedAt = now;
            _contractRepository.Update(previous);

            await _contractRepository.SaveChangesAsync(cancellationToken);

            await NotifyExtensionCancelledAsync(contract, previous, cancellationToken);
            return true;
        }
        finally
        {
            await _redisLockService.ReleaseLockAsync(contractLock, cancellationToken);
        }
    }

    public async Task<bool> CancelPendingExtensionForBookingAsync(long bookingId, string? reason, CancellationToken cancellationToken = default)
    {
        var contracts = await _contractRepository.GetByBookingAsync(bookingId, cancellationToken);
        var pendingExtension = contracts.FirstOrDefault(c => c.Status == ContractStatus.PendingSigning
            && contracts.Any(x => x.Id != c.Id
                && x.ContractNumber == c.ContractNumber
                && x.Status == ContractStatus.Superseded));
        if (pendingExtension is null)
            return false;

        return await CancelPendingExtensionAsync(pendingExtension.Id, reason, cancellationToken);
    }

    private async Task NotifyExtensionDepositOutcomeAsync(Contract contract, ExtensionDepositResult result, CancellationToken cancellationToken)
    {
        var snapshot = string.IsNullOrWhiteSpace(contract.DataSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(contract.DataSnapshotJson)!, SnapshotJsonOptions);
        if (snapshot is null)
            return;

        var customerName = snapshot.Customer.FullName ?? "Khách hàng";
        var ownerName = snapshot.Owner.FullName ?? "Chủ xe";
        var bookingUrl = $"{_frontendUrl}/bookings/{contract.BookingId}";

        try
        {
            if (result.TopUp > 0m && result.CollectedByWallet && result.PayDueAt is null)
            {
                var title = "Đã thu thêm tiền cọc khi gia hạn hợp đồng";
                var body = $"Hợp đồng {contract.ContractNumber} (v{contract.Version}) được gia hạn. " +
                           $"Phần cọc bổ sung {result.TopUp:N0}đ đã được trừ tự động từ ví của bạn. " +
                           $"Cọc giữ hiện tại: {result.NewDeposit:N0}đ. Chi tiết: {bookingUrl}";
                await NotifyExtensionEmailAsync(snapshot.Customer, customerName, title, body, cancellationToken);
                await NotifyInAppSingleAsync(
                    contract,
                    contract.CustomerId,
                    title,
                    $"{contract.BookingId}: Đã thu thêm {result.TopUp:N0}đ tiền cọc từ ví khi gia hạn hợp đồng.", "customer", cancellationToken);
                await NotifyInAppSingleAsync(
                    contract,
                    contract.OwnerId,
                    "Khách đã thanh toán cọc bổ sung khi gia hạn",
                    $"{contract.BookingId}: Khách đã bổ sung {result.TopUp:N0}đ tiền cọc khi gia hạn hợp đồng.", "owner", cancellationToken);
            }
            else if (result.TopUp > 0m && !result.CollectedByWallet && result.PayDueAt is { } dueAt)
            {
                var title = "Cần thanh toán cọc bổ sung để hoàn tất gia hạn";
                var body = $"Bạn yêu cầu gia hạn hợp đồng {contract.ContractNumber} (v{contract.Version}). " +
                           $"Ví không đủ tiền, vui lòng thanh toán {result.TopUp:N0}đ qua PayOS trước {dueAt:HH:mm 'ngày' dd/MM/yyyy}. " +
                           $"Nếu quá hạn, yêu cầu gia hạn sẽ bị hủy. Thanh toán tại: {bookingUrl}";
                await NotifyExtensionEmailAsync(snapshot.Customer, customerName, title, body, cancellationToken);
                await NotifyInAppSingleAsync(
                    contract,
                    contract.CustomerId,
                    title,
                    body, "customer", cancellationToken);
                await NotifyInAppSingleAsync(
                    contract,
                    contract.OwnerId,
                    "Khách cần thanh toán cọc bổ sung khi gia hạn",
                    $"Booking {contract.BookingId}: khách cần thanh toán {result.TopUp:N0}đ trước {dueAt:HH:mm 'ngày' dd/MM/yyyy} để hoàn tất gia hạn.", "owner", cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Notification failure must not roll back the recorded finance state.
        }
    }

    private async Task NotifyExtensionCancelledAsync(Contract contract, Contract previous, CancellationToken cancellationToken)
    {
        var snapshot = string.IsNullOrWhiteSpace(contract.DataSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(contract.DataSnapshotJson)!, SnapshotJsonOptions);
        if (snapshot is null)
            return;

        var title = "Yêu cầu gia hạn hợp đồng đã bị hủy";
        var body = $"Yêu cầu gia hạn {contract.ContractNumber} (v{contract.Version}) đã bị hủy do chưa thanh toán cọc bổ sung đúng hạn. " +
                   $"Hợp đồng {previous.ContractNumber} (v{previous.Version}) tiếp tục hiệu lực.";

        try
        {
            await NotifyExtensionEmailAsync(snapshot.Customer, snapshot.Customer.FullName ?? "Khách hàng", title, body, cancellationToken);
            await NotifyExtensionEmailAsync(snapshot.Owner, snapshot.Owner.FullName ?? "Chủ xe", title, body, cancellationToken);
            await NotifyInAppSingleAsync(contract, contract.CustomerId, title, body, "customer", cancellationToken);
            await NotifyInAppSingleAsync(contract, contract.OwnerId, title, body, "owner", cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // Notification failure must not roll back the recorded state transition.
        }
    }

    private async Task NotifyExtensionEmailAsync(ContractPartyInfo party, string partyName, string title, string body, CancellationToken cancellationToken)
    {
        if (party is null || string.IsNullOrWhiteSpace(party.Email))
            return;

        await _emailSender.SendNotificationAsync(party.Email, partyName, title, body, cancellationToken);
    }

    private async Task NotifyInAppSingleAsync(
        Contract contract,
        long userId,
        string title,
        string body,
        string role,
        CancellationToken cancellationToken)
    {
        if (userId <= 0)
            return;

        try
        {
            var dedupeKey = $"contract:{contract.Id}:{contract.Status}:{role}:deposit";
            await _notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = userId,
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
                    roleTarget = role,
                    targetPath = role == "owner"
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
            // A notification failure must not roll back a recorded state transition.
        }
    }

    public async Task SendForSigningAsync(long contractId, long senderId, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        // Tạo là gửi luôn nên nút "Gửi để ký" chỉ còn ý nghĩa với nháp cũ:
        // đã ở chờ ký thì coi như xong (tránh gửi mail trùng khi bấm 2 lần).
        if (contract.Status == ContractStatus.PendingSigning)
        {
            return;
        }

        if (contract.Status != ContractStatus.Draft)
            throw new ValidationException(["Chỉ hợp đồng ở trạng thái soạn thảo (Draft) mới được gửi để ký."]);

        var booking = await _bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        await _bookingRepository.EnsureAvailableAsync(booking, cancellationToken);
        var now = DateTime.UtcNow;
        contract.Status = ContractStatus.PendingSigning;
        contract.SentAt = now;
        contract.UpdatedAt = now;

        await _contractRepository.SaveChangesAsync(cancellationToken);

        await LogContractAuditAsync(contract, senderId, "Contract.SendForSigning", ContractStatus.Draft, contract.Status,
            new { contract.ContractNumber, contract.Version }, cancellationToken);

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

        // Sau khi xác minh OTP thành công, cấp phiếu xem để không phải nhập OTP lại
        // trong phiên đăng nhập (hết hạn theo GrantTtl, Redis không khả dụng thì thôi).
        await _contractViewGrantService.GrantAsync(userId, contractId, cancellationToken);

        return BuildContent(contract);
    }

    public async Task<ContractContentDto> VerifyViewPinAsync(long contractId, long userId, string pinCode, CancellationToken cancellationToken = default)
    {
        var (contract, _) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        await _pinService.VerifyPinAsync(userId, pinCode, cancellationToken);

        // PIN đúng -> cấp phiếu xem để không phải nhập lại trong phiên đăng nhập.
        await _contractViewGrantService.GrantAsync(userId, contractId, cancellationToken);

        return BuildContent(contract);
    }

    public async Task<ContractContentDto> GetContentWithGrantAsync(long contractId, long userId, CancellationToken cancellationToken = default)
    {
        var (contract, _) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        if (!await _contractViewGrantService.HasAsync(userId, contractId, cancellationToken))
            throw new AppException(ErrorCode.FORBIDDEN);

        return BuildContent(contract);
    }

    public async Task EnsureViewGrantedAsync(long contractId, long userId, CancellationToken cancellationToken = default)
    {
        var (_, _) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        if (!await _contractViewGrantService.HasAsync(userId, contractId, cancellationToken))
            throw new AppException(ErrorCode.FORBIDDEN);
    }

    public async Task SendSignOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);
        var booking = await _bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        await _bookingRepository.EnsureAvailableAsync(booking, cancellationToken);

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
        var booking = await _bookingRepository.GetByIdAsync(contract.BookingId, cancellationToken)
            ?? throw new NotFoundException("Booking không tồn tại.");
        if (booking.Status is "Cancelled" or "Rejected" or "Completed")
            throw new ValidationException(["Booking đã kết thúc; không thể ký hợp đồng."]);
        await _bookingRepository.EnsureAvailableAsync(booking, cancellationToken);
        var topUps = await _paymentRepository.FindAsync(p => p.BookingId == contract.BookingId
            && p.Type == BookingDepositTopUpType && p.ContractVersion == contract.Version
            && p.Status == PaymentStatus.Pending, cancellationToken);
        if (topUps.Count > 0)
            throw new ValidationException(["Vui lòng thanh toán cọc bổ sung trước khi ký hợp đồng gia hạn."]);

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

        await LogContractAuditAsync(contract, userId, "Contract.Sign", ContractStatus.PendingSigning, contract.Status,
            new { SignedByOwner = isOwner, contract.OwnerSignStatus, contract.CustomerSignStatus }, cancellationToken);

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
            await LogContractAuditAsync(contract, cancelledBy,
                contract.Status == ContractStatus.Terminated ? "Contract.Terminate" : "Contract.Cancel",
                null, contract.Status,
                new { contract.CancelReason }, cancellationToken);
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
            await LogContractAuditAsync(contract, completedBy, "Contract.Complete", ContractStatus.Active, contract.Status,
                new { contract.ContractNumber, contract.Version }, cancellationToken);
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

        // Tạo là gửi luôn nên "chưa ký" bao gồm cả nháp (Draft) lẫn đã gửi
        // nhưng cả hai bên đều chưa ký. Đã có chữ ký thì phải đi luồng hủy booking.
        var neitherSigned = contract.OwnerSignStatus != ContractSignStatus.Signed
            && contract.CustomerSignStatus != ContractSignStatus.Signed;
        if ((contract.Status != ContractStatus.Draft && contract.Status != ContractStatus.PendingSigning) || !neitherSigned)
            throw new ValidationException(["Chỉ có thể hủy hợp đồng chưa được ký (Draft, hoặc đã gửi nhưng cả hai bên chưa ký). Phải chấm dứt hợp đồng đã ký qua luồng hủy booking."]);

        var fromStatus = contract.Status;
        if (await CancelPendingExtensionAsync(contractId, reason, cancellationToken))
            return;
        var now = DateTime.UtcNow;
        contract.Status = ContractStatus.Cancelled;
        contract.CancelledBy = cancelledBy;
        contract.CancelReason = string.IsNullOrWhiteSpace(reason) ? "Hủy hợp đồng chưa ký." : reason.Trim();
        contract.CancelledAt = now;
        contract.UpdatedAt = now;

        await _contractRepository.SaveChangesAsync(cancellationToken);

        await LogContractAuditAsync(contract, cancelledBy, "Contract.Cancel", fromStatus, contract.Status,
            new { contract.CancelReason }, cancellationToken);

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
                       $"Vui lòng mở MoveVN để xem nội dung và yêu cầu OTP tại bước ký.\n{BuildBookingUrl(contract)}";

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
            var emailBody = $"{body}\nXem hợp đồng, lịch sử và tải PDF trên MoveVN: {BuildBookingUrl(contract)}";

            if (source.Owner is not null && !string.IsNullOrWhiteSpace(source.Owner.Email))
            {
                await _emailSender.SendNotificationAsync(
                    source.Owner.Email,
                    source.Owner.FullName ?? "Chủ xe",
                    title,
                    emailBody,
                    cancellationToken);
            }

            if (source.Customer is not null && !string.IsNullOrWhiteSpace(source.Customer.Email))
            {
                await _emailSender.SendNotificationAsync(
                    source.Customer.Email,
                    source.Customer.FullName ?? "Khách hàng",
                    title,
                    emailBody,
                    cancellationToken);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // A notification failure must not roll back a legally recorded state transition.
        }

        await NotifyInAppAsync(contract, title, body, cancellationToken);
    }

    private string BuildBookingUrl(Contract contract) => $"{_frontendUrl}/booking/{contract.BookingId}";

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

    private ContractContentDto BuildContent(Contract contract)
    {
        var snapshot = string.IsNullOrWhiteSpace(contract.DataSnapshotJson)
            ? null
            : JsonSerializer.Deserialize<ContractSnapshot>(_encryptionService.Decrypt(contract.DataSnapshotJson)!, SnapshotJsonOptions);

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

    private ContractSnapshot BuildSnapshot(ContractSnapshotSource source, Contract contract)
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
                NationalId = DecryptValue(_encryptionService, source.OwnerProfile?.NationalId),
                NationalIdMasked = source.OwnerProfile?.NationalIdMasked,
                Address = _encryptionService.Decrypt(source.OwnerProfile?.Address),
            },
            Customer = new ContractPartyInfo
            {
                UserId = booking.CustomerId,
                FullName = _encryptionService.Decrypt(source.CustomerProfile?.VerifiedFullName)
                    ?? source.Customer?.FullName
                    ?? string.Empty,
                Phone = source.Customer?.Phone,
                Email = source.Customer?.Email,
                NationalId = DecryptValue(_encryptionService, source.CustomerProfile?.NationalId),
                NationalIdMasked = source.CustomerProfile?.NationalIdMasked,
                Address = _encryptionService.Decrypt(source.CustomerProfile?.Address),
                DriverLicenseClass = source.CustomerLicense?.LicenseClass,
                DriverLicenseNumber = DecryptValue(_encryptionService, source.CustomerLicense?.LicenseNumber),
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
                DeliveryFee = booking.DeliveryFee,
                RentalDiscountPercent = BookingService.GetDiscountPercent(booking.TotalDays),
                PlatformFeeType = booking.PlatformFeeType,
                PlatformFeeValue = booking.PlatformFeeValue,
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
        var discountPercent = BookingService.GetDiscountPercent(previous.Schedule.TotalDays + additionalDays);
        var afterDiscount = newBasePrice - Math.Round(newBasePrice * discountPercent / 100m, 0);
        var newTotalAmount = afterDiscount - previous.Money.PromotionDiscount + previous.Money.DeliveryFee;
        // Booking creation charges the platform fee on the post-voucher rental amount
        // (delivery excluded, voucher discount applied). An extension must keep the
        // same base or a large voucher leaves the deposit unable to cover the fee.
        var feeBase = Math.Max(newTotalAmount - previous.Money.DeliveryFee, 0m);
        var newPlatformFee = previous.Money.PlatformFeeType == "Fixed"
            ? previous.Money.PlatformFee
            : Math.Round(feeBase * (previous.Money.PlatformFeeType == "Percent" && previous.Money.PlatformFeeValue.HasValue
                ? previous.Money.PlatformFeeValue.Value / 100m : platformFeeRate), 0);
        if (newTotalAmount <= 0m)
            throw new ValidationException(["Tổng tiền gia hạn phải lớn hơn 0."]);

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
                DeliveryFee = previous.Money.DeliveryFee,
                RentalDiscountPercent = discountPercent,
                PlatformFeeType = previous.Money.PlatformFeeType,
                PlatformFeeValue = previous.Money.PlatformFeeValue,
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

    private async Task LogContractAuditAsync(
        Contract contract,
        long? actorId,
        string action,
        object? oldStatus,
        object? newStatus,
        object? note,
        CancellationToken cancellationToken)
    {
        var actorRole = actorId.HasValue && actorId.Value == contract.OwnerId
            ? "Owner"
            : actorId.HasValue && actorId.Value == contract.CustomerId
                ? "Customer"
                : "System";
        await _contractAuditLogService.LogAsync(
            contract.Id, actorId, string.Empty, actorRole, action,
            oldStatus?.ToString(), newStatus?.ToString(),
            note is null ? null : note is string text ? text : JsonSerializer.Serialize(note), cancellationToken);
    }

    private static string? DecryptValue(IEncryptionService encryption, string? cipherText)    {
        if (string.IsNullOrWhiteSpace(cipherText))
            return cipherText;

        try
        {
            return encryption.Decrypt(cipherText) ?? cipherText;
        }
        catch
        {
            return cipherText;
        }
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
