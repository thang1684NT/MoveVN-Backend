using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Contracts.DTOs;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Contracts.Services;

public class ContractService : IContractService
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IContractRepository _contractRepository;
    private readonly IBookingRepository _bookingRepository;
    private readonly IOtpService _otpService;

    public ContractService(IContractRepository contractRepository, IBookingRepository bookingRepository, IOtpService otpService)
    {
        _contractRepository = contractRepository;
        _bookingRepository = bookingRepository;
        _otpService = otpService;
    }

    public async Task<Contract> CreateAsync(long bookingId, long createdBy, CancellationToken cancellationToken = default)
    {
        var source = await _contractRepository.GetSnapshotSourceAsync(bookingId, cancellationToken);
        var booking = source.Booking
            ?? throw new NotFoundException("Booking không tồn tại.");

        if (booking.Status != "Approved")
            throw new ValidationException(["Chỉ có thể tạo hợp đồng khi booking đã được duyệt (Approved)."]);

        var hasLive = await _contractRepository.HasLiveContractAsync(bookingId, cancellationToken);
        if (hasLive)
            throw new ValidationException(
                ["Booking này đã có hợp đồng đang soạn / chờ ký / quá hạn / đang hiệu lực. Hoàn tất hợp đồng hiện tại trước khi tạo hợp đồng mới."]);

        var now = DateTime.UtcNow;
        var contract = new Contract
        {
            BookingId = booking.Id,
            ContractNumber = $"HD-{booking.BookingCode}",
            Version = "1.0",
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

        var now = DateTime.UtcNow;
        var nextVersionValue = decimal.Parse(previous.Version, CultureInfo.InvariantCulture) + 0.1m;
        var contract = new Contract
        {
            BookingId = previous.BookingId,
            ContractNumber = previous.ContractNumber,
            Version = nextVersionValue.ToString("0.0", CultureInfo.InvariantCulture),
            VerificationCode = GenerateVerificationCode(),
            Status = ContractStatus.PendingSigning,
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

        previous.Status = ContractStatus.Overdue;
        previous.UpdatedAt = now;

        var booking = await _bookingRepository.GetByIdAsync(previous.BookingId, cancellationToken);
        if (booking is not null)
        {
            booking.EndDate = previousSnapshot.Schedule.EndDate.AddDays(additionalDays);
            booking.TotalDays = previousSnapshot.Schedule.TotalDays + additionalDays;
            _bookingRepository.Update(booking);
        }

        await _contractRepository.AddAsync(contract, cancellationToken);
        _contractRepository.Update(previous);
        await _contractRepository.SaveChangesAsync(cancellationToken);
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

        _contractRepository.Update(contract);
        await _contractRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task SendViewOtpAsync(long contractId, long userId, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        await _otpService.CreateOtpAsync(email, OtpPurpose.ContractView, userId, ipAddress, cancellationToken);
        await _contractRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task<ContractContentDto> VerifyViewOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default)
    {
        var (contract, email) = await EnsurePartyAsync(contractId, userId, cancellationToken);

        await _otpService.VerifyOtpAsync(email, otp, OtpPurpose.ContractView, cancellationToken);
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

        await _otpService.CreateOtpAsync(email, OtpPurpose.ContractSign, userId, ipAddress, cancellationToken);
        await _contractRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task VerifySignOtpAsync(long contractId, long userId, string otp, CancellationToken cancellationToken = default)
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

            await _otpService.VerifyOtpAsync(email, otp, OtpPurpose.ContractSign, cancellationToken);

            contract.OwnerSignStatus = ContractSignStatus.Signed;
            contract.OwnerSignedAt = now;
        }
        else
        {
            if (contract.CustomerSignStatus == ContractSignStatus.Signed)
                throw new ValidationException(["Bạn đã ký hợp đồng này rồi."]);

            await _otpService.VerifyOtpAsync(email, otp, OtpPurpose.ContractSign, cancellationToken);

            contract.CustomerSignStatus = ContractSignStatus.Signed;
            contract.CustomerSignedAt = now;
        }

        if (contract.OwnerSignStatus == ContractSignStatus.Signed
            && contract.CustomerSignStatus == ContractSignStatus.Signed)
        {
            contract.Status = ContractStatus.Active;
        }

        contract.UpdatedAt = now;
        _contractRepository.Update(contract);
        await _contractRepository.SaveChangesAsync(cancellationToken);
    }

    public async Task<ContractContentDto> GetContentAsync(long contractId, CancellationToken cancellationToken = default)
    {
        var contract = await _contractRepository.GetByIdAsync(contractId, cancellationToken)
            ?? throw new NotFoundException("Hợp đồng không tồn tại.");

        return BuildContent(contract);
    }

    public async Task<Contract?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => await _contractRepository.GetByIdAsync(id, cancellationToken);

    public async Task<List<Contract>> GetByBookingAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _contractRepository.GetByBookingAsync(bookingId, cancellationToken);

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
            },
            Customer = new ContractPartyInfo
            {
                UserId = booking.CustomerId,
                FullName = source.Customer?.FullName ?? string.Empty,
                Phone = source.Customer?.Phone,
                Email = source.Customer?.Email,
                NationalId = source.CustomerProfile?.NationalIdMasked,
                Address = source.CustomerProfile?.Address,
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
        var dailyRate = previous.Schedule.TotalDays > 0
            ? Math.Round(previous.Money.BasePrice / previous.Schedule.TotalDays, 0)
            : previous.Money.BasePrice;

        var extensionAmount = Math.Round(dailyRate * additionalDays, 0);
        var newBasePrice = previous.Money.BasePrice + extensionAmount;
        var platformFeeRate = previous.Money.BasePrice > 0
            ? previous.Money.PlatformFee / previous.Money.BasePrice
            : 0m;
        var newPlatformFee = Math.Round(newBasePrice * platformFeeRate, 0);
        var newTotalAmount = newBasePrice + newPlatformFee - previous.Money.PromotionDiscount;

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
            PricingDetails = previous.PricingDetails,
        };
    }

    private static string GenerateVerificationCode()
    {
        var value = BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4), 0) % 1_000_000;
        return value.ToString("D6");
    }
}