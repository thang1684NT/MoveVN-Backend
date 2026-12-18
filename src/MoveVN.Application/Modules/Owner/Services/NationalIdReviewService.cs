using Microsoft.Extensions.Logging;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Application.Modules.Owner.Interfaces;

namespace MoveVN.Application.Modules.Owner.Services;

public class NationalIdReviewService : INationalIdReviewService
{
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IUserRepository _userRepository;
    private readonly INotificationService _notificationService;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IEncryptionService _encryption;
    private readonly IImageDownloader _imageDownloader;
    private readonly INationalIdVerificationClient _verificationClient;
    private readonly INationalIdVerificationLogService _nationalIdLogService;
    private readonly ILogger<NationalIdReviewService> _logger;

    public NationalIdReviewService(
        ICurrentUserContext currentUserContext,
        IUserRepository userRepository,
        INotificationService notificationService,
        IUnitOfWork unitOfWork,
        IEncryptionService encryption,
        IImageDownloader imageDownloader,
        INationalIdVerificationClient verificationClient,
        INationalIdVerificationLogService nationalIdLogService,
        ILogger<NationalIdReviewService> logger)
    {
        _currentUserContext = currentUserContext;
        _userRepository = userRepository;
        _notificationService = notificationService;
        _unitOfWork = unitOfWork;
        _encryption = encryption;
        _imageDownloader = imageDownloader;
        _verificationClient = verificationClient;
        _nationalIdLogService = nationalIdLogService;
        _logger = logger;
    }

    public async Task<PagedResult<NationalIdVerificationListItem>> GetListAsync(
        string? status, string? keyword, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var (items, totalCount) = await _userRepository.GetNationalIdVerificationsPagedAsync(status, keyword, page, pageSize, cancellationToken);
        return new PagedResult<NationalIdVerificationListItem>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize
        };
    }

    public async Task<NationalIdVerificationDetailDto> GetDetailAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _userRepository.GetNationalIdVerificationDetailAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.OWNER_NATIONAL_ID_VERIFICATION_NOT_FOUND);
    }

    /// <summary>
    /// Re-runs OCR on the stored front image for diagnosis.
    /// Read-only: never changes the verification request status.
    /// </summary>
    public async Task<NationalIdPreVerifyResult?> TestOcrAsync(long id, CancellationToken cancellationToken = default)
    {
        var request = await _userRepository.GetVerificationRequestByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.OWNER_NATIONAL_ID_VERIFICATION_NOT_FOUND);
        if (request.Type != "NationalId")
        {
            throw new AppException(ErrorCode.OWNER_NATIONAL_ID_REVIEW_INVALID_STATE);
        }
        if (string.IsNullOrWhiteSpace(request.FrontImageUrl))
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Hồ sơ chưa có ảnh mặt trước để chạy OCR."]);
        }

        var imageBytes = await _imageDownloader.DownloadAsync(_encryption.Decrypt(request.FrontImageUrl)!, cancellationToken);
        try
        {
            return await _verificationClient.PreVerifyAsync(imageBytes, $"national-id-{id}.jpg", cancellationToken);
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OCR test failed for national ID verification {Id}.", id);
            throw new AppException(ErrorCode.FPT_AI_VERIFICATION_FAILED, ["Không kết nối được tới dịch vụ OCR."]);
        }
    }

    /// <summary>
    /// Runs OCR on an arbitrary uploaded image for diagnosis (staff tool).
    /// Read-only: never creates a verification request.
    /// </summary>
    public async Task<NationalIdPreVerifyResult?> TestOcrUploadAsync(byte[] imageBytes, string fileName, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _verificationClient.PreVerifyAsync(imageBytes, fileName, cancellationToken);
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OCR upload test failed for file {FileName}.", fileName);
            throw new AppException(ErrorCode.FPT_AI_VERIFICATION_FAILED, ["Không kết nối được tới dịch vụ OCR."]);
        }
    }

    public async Task ApproveAsync(long id, CancellationToken cancellationToken = default)
    {
        var reviewerId = GetCurrentUserId();
        var request = await _userRepository.GetVerificationRequestByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.OWNER_NATIONAL_ID_VERIFICATION_NOT_FOUND);
        if (request.Type != "NationalId" || request.Status != "Pending")
        {
            throw new AppException(ErrorCode.OWNER_NATIONAL_ID_REVIEW_INVALID_STATE);
        }

        var customerProfile = await _userRepository.GetCustomerProfileByUserIdAsync(request.UserId, cancellationToken)
            ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

        // === Check duplicate CCCD before approving ===
        var nationalId = _encryption.Decrypt(customerProfile.NationalId);
        var verifiedFullName = _encryption.Decrypt(customerProfile.VerifiedFullName);
        if ((string.IsNullOrWhiteSpace(nationalId) || string.IsNullOrWhiteSpace(verifiedFullName))
            && !string.IsNullOrWhiteSpace(request.ExternalResultJson))
        {
            try
            {
                var rawJson = _encryption.Decrypt(request.ExternalResultJson);
                if (string.IsNullOrWhiteSpace(rawJson))
                {
                    throw new JsonException("Decrypted external result is empty.");
                }

                using var doc = JsonDocument.Parse(rawJson);
                if (doc.RootElement.TryGetProperty("extracted", out var extracted))
                {
                    if (string.IsNullOrWhiteSpace(nationalId)
                        && extracted.TryGetProperty("nationalIdNumber", out var idProp))
                    {
                        nationalId = idProp.GetString();
                    }

                    if (string.IsNullOrWhiteSpace(verifiedFullName)
                        && extracted.TryGetProperty("fullName", out var nameProp))
                    {
                        verifiedFullName = nameProp.GetString();
                    }
                }
            }
            catch { /* ignore parse errors */ }
        }

        if (!string.IsNullOrWhiteSpace(nationalId))
        {
            var hash = HashNationalId(nationalId);
            var existingProfile = await _userRepository.GetByNationalIdHashAsync(hash, cancellationToken);
            if (existingProfile != null && existingProfile.UserId != request.UserId)
            {
                var existingUser = await _userRepository.GetByIdAsync(existingProfile.UserId, cancellationToken);
                if (existingUser?.Status is not ("Deleted" or "Suspended"))
                {
                    throw new AppException(ErrorCode.OWNER_NATIONAL_ID_DUPLICATED);
                }
            }
            customerProfile.NationalId = _encryption.Encrypt(nationalId);
            customerProfile.NationalIdHash ??= hash;
            customerProfile.NationalIdMasked ??= MaskNationalId(nationalId);
        }

        if (!string.IsNullOrWhiteSpace(verifiedFullName))
        {
            customerProfile.VerifiedFullName = _encryption.ProtectDocument(verifiedFullName.Trim());
        }

        request.Status = "Verified";
        request.ReviewedBy = reviewerId;
        request.ReviewedAt = DateTime.UtcNow;
        request.DecisionReason = "Nhân viên đã duyệt xác thực CCCD.";
        _userRepository.UpdateVerificationRequest(request);

        customerProfile.NationalIdVerified = true;
        _userRepository.UpdateCustomerProfile(customerProfile);

        var application = await _userRepository.GetLatestOwnerApplicationByUserIdAsync(request.UserId, cancellationToken);
        if (application is not null)
        {
            if (application.NationalIdVerificationRequestId is null)
            {
                application.NationalIdVerificationRequestId = request.Id;
            }
            var bankInfoCompleted = !string.IsNullOrWhiteSpace(application.BankName)
                && !string.IsNullOrWhiteSpace(application.BankAccountNumber)
                && !string.IsNullOrWhiteSpace(application.BankAccountHolderName);
            application.Status = !customerProfile.DriverLicenseVerified
                ? "WaitingDriverLicense"
                : bankInfoCompleted ? "ReadyToSubmit" : "WaitingBankInfo";
            application.UpdatedAt = DateTime.UtcNow;
            _userRepository.UpdateOwnerApplication(application);
        }

        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await NotifyUserAsync(request.UserId, request.Id, "Verified", "CCCD của bạn đã được nhân viên xác thực thành công.", cancellationToken);
    }

    public async Task RejectAsync(long id, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new AppException(ErrorCode.STAFF_REASON_REQUIRED);
        }

        var reviewerId = GetCurrentUserId();
        var request = await _userRepository.GetVerificationRequestByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.OWNER_NATIONAL_ID_VERIFICATION_NOT_FOUND);
        if (request.Type != "NationalId" || request.Status != "Pending")
        {
            throw new AppException(ErrorCode.OWNER_NATIONAL_ID_REVIEW_INVALID_STATE);
        }

        request.Status = "Rejected";
        request.ReviewedBy = reviewerId;
        request.ReviewedAt = DateTime.UtcNow;
        request.RejectionReason = reason.Trim();
        request.DecisionReason = reason.Trim();
        _userRepository.UpdateVerificationRequest(request);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await NotifyUserAsync(request.UserId, request.Id, "Rejected", reason.Trim(), cancellationToken);
    }

    public async Task RequestMoreInfoAsync(long id, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new AppException(ErrorCode.STAFF_REASON_REQUIRED);
        }

        var reviewerId = GetCurrentUserId();
        var request = await _userRepository.GetVerificationRequestByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.OWNER_NATIONAL_ID_VERIFICATION_NOT_FOUND);
        if (request.Type != "NationalId" || request.Status != "Pending")
        {
            throw new AppException(ErrorCode.OWNER_NATIONAL_ID_REVIEW_INVALID_STATE);
        }

        request.Status = "NeedMoreInfo";
        request.ReviewedBy = reviewerId;
        request.ReviewedAt = DateTime.UtcNow;
        request.RejectionReason = reason.Trim();
        request.DecisionReason = reason.Trim();
        _userRepository.UpdateVerificationRequest(request);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
        await NotifyUserAsync(request.UserId, request.Id, "NeedMoreInfo", reason.Trim(), cancellationToken);
    }

    /// <summary>
    /// Terminates the validity of a verified CCCD request (Verified -> Revoked).
    /// Keeps the request, Cloudinary images, OCR data, encrypted NationalId data and history intact.
    /// Clears CustomerProfile.NationalIdVerified only when this request is the current verification basis.
    /// </summary>
    public async Task RevokeAsync(long id, string? reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new AppException(ErrorCode.STAFF_REASON_REQUIRED);
        }

        var trimmedReason = reason.Trim();
        var reviewerId = GetCurrentUserId();
        long userId = 0;
        long requestId = 0;
        DateTime revokedAt = default;
        var nationalIdVerifiedAfter = false;
        var wasCurrentBasis = false;

        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var request = await _userRepository.LockVerificationRequestForUpdateAsync(id, ct);
            if (request is null || request.Type != "NationalId")
            {
                throw new AppException(ErrorCode.OWNER_NATIONAL_ID_VERIFICATION_NOT_FOUND);
            }
            if (request.Status != "Verified")
            {
                throw new AppException(ErrorCode.OWNER_NATIONAL_ID_REVOKE_INVALID_STATE);
            }

            var customerProfile = await _userRepository.GetCustomerProfileByUserIdAsync(request.UserId, ct)
                ?? throw new AppException(ErrorCode.USER_NOT_FOUND);

            // Determine whether this request backs the current CCCD verification before changing its status.
            var currentBasis = await _userRepository.GetLatestVerifiedNationalIdVerificationByUserIdAsync(request.UserId, ct);
            wasCurrentBasis = currentBasis?.Id == request.Id;

            revokedAt = DateTime.UtcNow;
            request.Status = "Revoked";
            request.RevokedBy = reviewerId;
            request.RevokedAt = revokedAt;
            request.RevocationReason = trimmedReason;
            _userRepository.UpdateVerificationRequest(request);

            if (wasCurrentBasis && customerProfile.NationalIdVerified)
            {
                customerProfile.NationalIdVerified = false;
                _userRepository.UpdateCustomerProfile(customerProfile);
            }

            await _unitOfWork.SaveChangesAsync(ct);

            userId = request.UserId;
            requestId = request.Id;
            nationalIdVerifiedAfter = customerProfile.NationalIdVerified;
        }, cancellationToken);

        await NotifyUserAsync(userId, requestId, "Revoked", trimmedReason, cancellationToken);
        try
        {
            await _nationalIdLogService.LogAsync(new NationalIdVerificationLogEntry
            {
                UserId = userId,
                VerificationRequestId = requestId,
                Provider = "MANUAL_REVIEW",
                Action = "Revoke",
                ActorUserId = reviewerId,
                Recommendation = "Revoked",
                Message = trimmedReason,
                Request = new
                {
                    previousStatus = "Verified",
                    newStatus = "Revoked",
                    reason = trimmedReason,
                    revokedBy = reviewerId,
                    revokedAt,
                    wasCurrentBasis,
                    nationalIdVerified = nationalIdVerifiedAfter
                }
            }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to write revocation audit log for national ID verification {Id}.", requestId);
        }
    }

    private async Task NotifyUserAsync(long userId, long requestId, string status, string message, CancellationToken cancellationToken)
    {
        var (title, fallbackBody, action) = status switch
        {
            "Verified" => ("CCCD đã được xác thực", "CCCD của bạn đã được nhân viên xác thực thành công.", "NationalIdVerified"),
            "Rejected" => ("CCCD không đạt yêu cầu", "CCCD của bạn chưa đạt yêu cầu xác minh.", "NationalIdRejected"),
            "Revoked" => ("CCCD đã bị thu hồi xác thực", "CCCD của bạn đã bị thu hồi xác thực.", "NationalIdRevoked"),
            "NeedMoreInfo" => ("CCCD cần bổ sung", "Vui lòng chụp lại ảnh CCCD rõ hơn để tiếp tục xác minh.", "NationalIdNeedMoreInfo"),
            _ => ("Cập nhật xác thực CCCD", "Trạng thái xác thực CCCD của bạn đã được cập nhật.", "NationalIdUpdated")
        };

        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = userId,
            Type = "OwnerVerification",
            Title = title,
            Body = string.IsNullOrWhiteSpace(message) ? fallbackBody : message.Trim(),
            DataJson = JsonSerializer.Serialize(new
            {
                verificationRequestId = requestId,
                documentType = "NationalId",
                status,
                targetPath = "/account/verification/cccd",
                action
            }),
            Channel = "InApp"
        }, cancellationToken);
    }

    private static string HashNationalId(string? nationalId)
    {
        if (string.IsNullOrWhiteSpace(nationalId)) return string.Empty;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(nationalId));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static string MaskNationalId(string? nationalId)
    {
        if (string.IsNullOrWhiteSpace(nationalId)) return string.Empty;
        if (nationalId.Length <= 4) return new string('*', nationalId.Length);
        return new string('*', nationalId.Length - 4) + nationalId[^4..];
    }

    private long GetCurrentUserId()
    {
        return _currentUserContext.UserId
            ?? throw new AppException(ErrorCode.UNAUTHORIZED);
    }
}
