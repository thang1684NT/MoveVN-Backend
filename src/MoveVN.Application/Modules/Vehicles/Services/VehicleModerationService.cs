using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Common.Security;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Vehicles.Services;

public class VehicleModerationService : IVehicleModerationService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly IUserRepository _userRepository;
    private readonly IVehicleVerificationLogQueryService _logQueryService;
    private readonly IVehicleVerificationLogService _logService;
    private readonly IVehicleDocumentUploadAttemptLimiter _uploadAttemptLimiter;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly IVehicleEmbeddingScheduler _embeddingScheduler;
    private readonly INotificationService _notificationService;
    private readonly IImageDownloader _imageDownloader;
    private readonly IVehicleRegistrationVerificationService _registrationVerificationService;
    private readonly ILogger<VehicleModerationService> _logger;
    private readonly IEncryptionService? _encryption;

    public VehicleModerationService(
        IVehicleCatalogRepository repository,
        IUserRepository userRepository,
        IVehicleVerificationLogQueryService logQueryService,
        IVehicleVerificationLogService logService,
        IVehicleDocumentUploadAttemptLimiter uploadAttemptLimiter,
        ICurrentUserContext currentUserContext,
        IVehicleEmbeddingScheduler embeddingScheduler,
        INotificationService notificationService,
        IImageDownloader imageDownloader,
        IVehicleRegistrationVerificationService registrationVerificationService,
        ILogger<VehicleModerationService> logger,
        IEncryptionService? encryption = null)
    {
        _repository = repository;
        _encryption = encryption;
        _userRepository = userRepository;
        _logQueryService = logQueryService;
        _logService = logService;
        _uploadAttemptLimiter = uploadAttemptLimiter;
        _currentUserContext = currentUserContext;
        _embeddingScheduler = embeddingScheduler;
        _notificationService = notificationService;
        _imageDownloader = imageDownloader;
        _registrationVerificationService = registrationVerificationService;
        _logger = logger;
    }

    public async Task<PagedResult<VehicleModerationListItem>> GetVehiclesAsync(
        string? status,
        string? documentStatus,
        string? keyword,
        string? vehicleType,
        int? brandId,
        int? modelId,
        string? fuelType,
        string? seatCount,
        string? transmission,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var statuses = status?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var documentStatuses = documentStatus?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(value => Enum.TryParse<VehicleDocumentVerificationStatus>(value, true, out var parsedStatus)
                ? parsedStatus
                : (VehicleDocumentVerificationStatus?)null)
            .Where(value => value.HasValue)
            .Select(value => value!.Value)
            .ToList();

        var result = await _repository.GetModerationVehiclesAsync(statuses, documentStatuses, keyword, vehicleType, brandId, modelId, fuelType, seatCount, transmission, page, pageSize, cancellationToken);
        var ownerIds = result.Items.Select(vehicle => vehicle.OwnerId).Distinct().ToList();
        var owners = new Dictionary<long, string>();
        foreach (var ownerId in ownerIds)
        {
            var owner = await _userRepository.GetByIdAsync(ownerId, cancellationToken);
            owners[ownerId] = owner?.FullName ?? "";
        }

        foreach (var item in result.Items)
        {
            item.OwnerName = owners.GetValueOrDefault(item.OwnerId) ?? "";
        }

        return result;
    }

    public async Task<VehicleModerationOverviewResponse> GetOverviewAsync(CancellationToken cancellationToken = default)
    {
        var listingStatusCounts = await _repository.Vehicles
            .GroupBy(vehicle => vehicle.Status)
            .Select(group => new VehicleModerationChartPoint
            {
                Label = group.Key,
                Value = group.Count()
            })
            .ToListAsync(cancellationToken);

        var currentDocuments = _repository.VehicleDocuments
            .Where(document => document.IsCurrent && document.DeletedAt == null);

        var documentStatusCounts = await currentDocuments
            .GroupBy(document => document.VerificationStatus)
            .Select(group => new VehicleModerationChartPoint
            {
                Label = group.Key.ToString(),
                Value = group.Count()
            })
            .ToListAsync(cancellationToken);

        var vehicleTypeCounts = await _repository.Vehicles
            .GroupBy(vehicle => vehicle.VehicleType)
            .Select(group => new VehicleModerationChartPoint
            {
                Label = group.Key,
                Value = group.Count()
            })
            .ToListAsync(cancellationToken);

        int ListingCount(string status)
            => listingStatusCounts.FirstOrDefault(item => item.Label == status)?.Value ?? 0;

        int DocumentCount(VehicleDocumentVerificationStatus status)
            => documentStatusCounts.FirstOrDefault(item => item.Label == status.ToString())?.Value ?? 0;

        var overrideCandidates = await _repository.Vehicles
            .Where(vehicle => vehicle.Status == VehicleStatus.Pending)
            .CountAsync(vehicle => !_repository.VehicleDocuments.Any(document =>
                document.VehicleId == vehicle.Id
                && document.IsCurrent
                && document.Verified
                && document.VerificationStatus == VehicleDocumentVerificationStatus.Verified), cancellationToken);

        var listingStatusChart = new[]
        {
            VehicleStatus.Pending,
            VehicleStatus.Approved,
            VehicleStatus.Rejected,
            VehicleStatus.Hidden
        }
            .Select(status => new VehicleModerationChartPoint
            {
                Label = status,
                Value = ListingCount(status)
            })
            .ToList();

        var documentStatusChart = Enum.GetValues<VehicleDocumentVerificationStatus>()
            .Select(status => new VehicleModerationChartPoint
            {
                Label = status.ToString(),
                Value = DocumentCount(status)
            })
            .ToList();

        return new VehicleModerationOverviewResponse
        {
            TotalVehicles = await _repository.Vehicles.CountAsync(cancellationToken),
            PendingListings = ListingCount(VehicleStatus.Pending),
            ApprovedListings = ListingCount(VehicleStatus.Approved),
            RejectedListings = ListingCount(VehicleStatus.Rejected),
            PendingDocuments = DocumentCount(VehicleDocumentVerificationStatus.Pending),
            VerifiedDocuments = DocumentCount(VehicleDocumentVerificationStatus.Verified),
            ManualReviewDocuments = DocumentCount(VehicleDocumentVerificationStatus.ManualReview),
            NeedMoreInfoDocuments = DocumentCount(VehicleDocumentVerificationStatus.NeedMoreInfo),
            RejectedDocuments = DocumentCount(VehicleDocumentVerificationStatus.Rejected),
            FailedDocuments = DocumentCount(VehicleDocumentVerificationStatus.Failed),
            OverrideCandidates = overrideCandidates,
            ListingStatusChart = listingStatusChart,
            DocumentStatusChart = documentStatusChart,
            VehicleTypeChart = vehicleTypeCounts.OrderByDescending(item => item.Value).ToList()
        };
    }

    public async Task<VehicleModerationDetailResponse> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        var brand = await _repository.GetVehicleBrandByIdAsync(vehicle.BrandId, cancellationToken);
        var model = await _repository.GetVehicleModelByIdAsync(vehicle.ModelId, cancellationToken);
        var variant = vehicle.VariantId.HasValue
            ? await _repository.GetVehicleModelVariantByIdAsync(vehicle.VariantId.Value, cancellationToken)
            : null;
        var owner = await _userRepository.GetByIdAsync(vehicle.OwnerId, cancellationToken);
        var area = vehicle.AreaId.HasValue
            ? await _repository.GetAreaByIdAsync(vehicle.AreaId.Value, cancellationToken)
            : null;
        var region = area is not null
            ? await _repository.GetPricingRegionByIdAsync(area.PricingRegionId, cancellationToken)
            : null;

        var images = await _repository.GetVehicleImageResponsesAsync(vehicle.Id, cancellationToken);
        var features = await _repository.GetVehicleFeatureResponsesAsync(vehicle.Id, null, cancellationToken);
        var documentEntities = await _repository.GetVehicleDocumentsAsync(vehicle.Id, includeDeleted: false, cancellationToken);
        var documents = documentEntities.Select(ToVehicleDocumentResponse).ToList();

        var logs = await _logQueryService.GetByVehicleIdAsync(vehicle.Id, cancellationToken);

        return new VehicleModerationDetailResponse
        {
            Id = vehicle.Id,
            OwnerId = vehicle.OwnerId,
            OwnerName = owner?.FullName ?? "",
            BrandId = vehicle.BrandId,
            BrandName = brand?.Name ?? "",
            ModelId = vehicle.ModelId,
            ModelName = model?.Name ?? "",
            VariantId = vehicle.VariantId,
            VariantName = variant?.Name,
            Transmission = variant?.Transmission,
            FuelType = variant?.FuelType,
            SeatCount = variant?.SeatCount,
            BodyType = variant?.BodyType,
            BikeType = variant?.BikeType,
            EngineCapacity = variant?.EngineCapacity,
            VehicleType = vehicle.VehicleType,
            Year = vehicle.Year,
            LicensePlate = vehicle.LicensePlate,
            OdometerKm = vehicle.OdometerKm,
            Description = vehicle.Description,
            DescriptionEn = vehicle.DescriptionEn,
            Address = vehicle.Address,
            AreaId = vehicle.AreaId,
            AreaName = area is not null ? $"{area.Province} - {area.District}" : null,
            PricingRegionId = area?.PricingRegionId,
            PricingRegionCode = region?.Code,
            PricePerDay = vehicle.PricePerDay,
            DepositPercent = vehicle.DepositPercent,
            SecurityRequiresDeposit = vehicle.SecurityRequiresDeposit,
            SecurityDepositAmount = vehicle.SecurityDepositAmount,
            Status = vehicle.Status,
            RejectionReason = vehicle.RejectionReason,
            FeaturedImage = images.FirstOrDefault(image => image.IsPrimary)?.ImageUrl,
            Images = images,
            Features = features,
            Documents = documents,
            VerificationLogs = logs.Select(log => new VehicleVerificationLogResponse
            {
                Id = log.Id,
                VehicleId = log.VehicleId,
                VehicleDocumentId = log.VehicleDocumentId,
                Recommendation = log.Recommendation,
                Flags = log.Flags,
                OcrConfidence = log.OcrConfidence,
                Message = log.Message,
                ErrorMessage = log.ErrorMessage,
                Provider = log.Provider,
                Action = log.Action,
                ActorUserId = log.ActorUserId,
                CreatedAt = log.CreatedAt
            }).ToList(),
            CreatedAt = vehicle.CreatedAt
        };
    }

    public async Task ApproveDocumentAsync(long vehicleId, long documentId, CancellationToken cancellationToken = default)
    {
        var vehicle = await GetVehicleAsync(vehicleId, cancellationToken);
        var document = await GetDocumentAsync(vehicleId, documentId, cancellationToken);
        document.Verified = true;
        document.VerificationStatus = VehicleDocumentVerificationStatus.Verified;
        document.VerificationProvider = "MANUAL_REVIEW";
        document.ProcessedAt = DateTime.UtcNow;
        document.DecisionReason = null;
        await _repository.SaveChangesAsync(cancellationToken);
        await _uploadAttemptLimiter.RegisterAcceptedAsync(vehicle.OwnerId, cancellationToken);
        await LogManualDecisionAsync(vehicle, document, "Approve", "Pass", "Nhân viên đã duyệt cà vẹt xe.", cancellationToken);
        await NotifyOwnerAsync(
            vehicle,
            document.Id,
            "DocumentVerified",
            "Cà vẹt xe đã được xác thực",
            $"Cà vẹt xe {vehicle.LicensePlate} đã được xác thực. Xe vẫn cần được duyệt đăng trước khi hiển thị.",
            "InApp",
            cancellationToken);
    }

    /// <summary>
    /// Re-runs registration OCR on the stored document file for diagnosis.
    /// Read-only: never changes the document verification status.
    /// Only vehicle registration documents (cavet) are supported.
    /// </summary>
    public async Task<VehicleRegistrationVerificationResult> TestDocumentOcrAsync(long vehicleId, long documentId, CancellationToken cancellationToken = default)
    {
        var vehicle = await GetVehicleAsync(vehicleId, cancellationToken);
        var document = await GetDocumentAsync(vehicleId, documentId, cancellationToken);
        if (!string.Equals(document.DocType, "Registration", StringComparison.OrdinalIgnoreCase))
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Chỉ hỗ trợ chạy thử OCR cho giấy đăng ký xe (cavet)."]);
        }
        if (string.IsNullOrWhiteSpace(document.FileUrl))
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Tài liệu chưa có file ảnh để chạy OCR."]);
        }

        var brand = await _repository.GetVehicleBrandByIdAsync(vehicle.BrandId, cancellationToken);
        var model = await _repository.GetVehicleModelByIdAsync(vehicle.ModelId, cancellationToken);

        try
        {
            return await _registrationVerificationService.VerifyAsync(new VehicleRegistrationVerificationRequest
            {
                ExpectedVehicleType = vehicle.VehicleType,
                ExpectedLicensePlate = vehicle.LicensePlate,
                ExpectedBrand = brand?.Name,
                ExpectedModel = model?.Name,
                FileUrl = ReadDocument(document.FileUrl)!,
            }, cancellationToken);
        }
        catch (AppException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OCR test failed for vehicle {VehicleId} document {DocumentId}.", vehicleId, documentId);
            throw new AppException(ErrorCode.FPT_AI_VERIFICATION_FAILED, ["Không kết nối được tới dịch vụ OCR."]);
        }
    }

    /// <summary>
    /// Runs registration OCR on an uploaded image for diagnosis.
    /// Read-only: never creates verification requests, stores images or changes document status.
    /// </summary>
    public async Task<VehicleRegistrationVerificationResult> TestOcrUploadAsync(byte[] imageBytes, string fileName, CancellationToken cancellationToken = default)
    {
        using var stream = new MemoryStream(imageBytes);
        return await _registrationVerificationService.VerifyFileAsync(new VehicleRegistrationVerificationRequest
        {
            ExpectedVehicleType = "Unknown",
            FileUrl = "uploaded-file"
        }, stream, string.IsNullOrWhiteSpace(fileName) ? "vehicle-registration.jpg" : fileName, cancellationToken);
    }

    public async Task RejectDocumentAsync(long vehicleId, long documentId, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException(ErrorCode.STAFF_REASON_REQUIRED);

        var vehicle = await GetVehicleAsync(vehicleId, cancellationToken);
        var document = await GetDocumentAsync(vehicleId, documentId, cancellationToken);

        document.Verified = false;
        document.VerificationStatus = VehicleDocumentVerificationStatus.Rejected;
        document.VerificationProvider = "MANUAL_REVIEW";
        document.ProcessedAt = DateTime.UtcNow;
        document.DecisionReason = reason;
        vehicle.Status = VehicleStatus.Rejected;
        vehicle.RejectionReason = reason;
        await _repository.SaveChangesAsync(cancellationToken);
        await BookingModerationNotifications.NotifyVehicleCustomersAsync(_repository.Bookings,
            vehicle.Id, restricted: true, _notificationService, _logger, cancellationToken);
        await _uploadAttemptLimiter.RegisterFailureAsync(vehicle.OwnerId, cancellationToken);
        await LogManualDecisionAsync(vehicle, document, "Reject", "Reject", reason.Trim(), cancellationToken);
        await NotifyOwnerAsync(
            vehicle,
            document.Id,
            "DocumentRejected",
            "Cà vẹt xe bị từ chối",
            $"Cà vẹt xe {vehicle.LicensePlate} bị từ chối. Lý do: {reason.Trim()}",
            "Both",
            cancellationToken,
            reason.Trim());
    }

    public async Task RequestMoreInfoAsync(long vehicleId, long documentId, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException(ErrorCode.STAFF_REASON_REQUIRED);

        var vehicle = await GetVehicleAsync(vehicleId, cancellationToken);
        var document = await GetDocumentAsync(vehicleId, documentId, cancellationToken);
        document.Verified = false;
        document.VerificationStatus = VehicleDocumentVerificationStatus.NeedMoreInfo;
        document.VerificationProvider = "MANUAL_REVIEW";
        document.ProcessedAt = DateTime.UtcNow;
        document.DecisionReason = reason;
        await _repository.SaveChangesAsync(cancellationToken);
        await _uploadAttemptLimiter.RegisterFailureAsync(vehicle.OwnerId, cancellationToken);
        await LogManualDecisionAsync(vehicle, document, "RequestMoreInfo", "NeedMoreInfo", reason.Trim(), cancellationToken);
        await NotifyOwnerAsync(
            vehicle,
            document.Id,
            "DocumentNeedMoreInfo",
            "Cà vẹt xe cần bổ sung",
            $"Cà vẹt xe {vehicle.LicensePlate} cần được bổ sung hoặc chụp lại. Lý do: {reason.Trim()}",
            "Both",
            cancellationToken,
            reason.Trim());
    }

    public async Task ApproveListingAsync(long vehicleId, bool allowOverride, CancellationToken cancellationToken = default)
    {
        var vehicle = await GetVehicleAsync(vehicleId, cancellationToken);
        MoveVN.Application.Modules.ViolationReports.ViolationVehicleGuard.EnsureCanPublishOrBook(vehicle);
        var hasVerifiedDocument = await _repository.HasVerifiedCurrentDocumentAsync(vehicle.Id, cancellationToken);

        if (!hasVerifiedDocument && !allowOverride)
        {
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_NOT_VERIFIED);
        }

        // Code-first guard: xe Approved bắt buộc có Area + Region active + ModelPricing,
        // nếu không DynamicPricingService.ResolvePriceBandAsync sẽ throw và làm sập search/chatbot.
        if (!vehicle.AreaId.HasValue)
            throw new AppException(ErrorCode.AREA_NOT_FOUND);
        var area = await _repository.GetAreaByIdAsync(vehicle.AreaId.Value, cancellationToken)
            ?? throw new AppException(ErrorCode.AREA_NOT_FOUND);
        var region = await _repository.GetPricingRegionByIdAsync(area.PricingRegionId, cancellationToken);
        if (region is null || !region.IsActive)
            throw new AppException(ErrorCode.PRICING_REGION_NOT_FOUND);
        var modelPricing = await _repository.GetActiveVehicleModelPricingByModelIdAsync(vehicle.ModelId, cancellationToken);
        if (modelPricing is null)
            throw new AppException(ErrorCode.VEHICLE_MODEL_PRICING_NOT_FOUND);

        var isNewApprovalCycle = vehicle.Status != VehicleStatus.Approved || !vehicle.ApprovedAt.HasValue;
        if (isNewApprovalCycle)
        {
            vehicle.Status = VehicleStatus.Approved;
            vehicle.ApprovedAt = DateTime.UtcNow;
            vehicle.ApprovedBy = _currentUserContext.UserId;
            vehicle.RejectionReason = null;
            await _repository.SaveChangesAsync(cancellationToken);
            _embeddingScheduler.Enqueue(vehicle.Id);
        }

        var approvalTimestamp = vehicle.ApprovedAt
            ?? throw new InvalidOperationException("Approved vehicle is missing its approval timestamp.");
        var approvalDeduplicationKey = $"vehicle:{vehicle.Id}:listing:{VehicleStatus.Approved}:{approvalTimestamp.Ticks}";
        await NotifyOwnerAsync(
            vehicle,
            null,
            "ListingApproved",
            "Xe đã được duyệt đăng",
            $"Xe {vehicle.LicensePlate} đã được duyệt đăng và có thể hiển thị trên hệ thống.",
            "Both",
            cancellationToken,
            deduplicationKey: approvalDeduplicationKey);
    }

    public async Task RejectListingAsync(long vehicleId, string reason, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new AppException(ErrorCode.STAFF_REASON_REQUIRED);

        var vehicle = await GetVehicleAsync(vehicleId, cancellationToken);
        vehicle.Status = VehicleStatus.Rejected;
        vehicle.RejectionReason = reason;
        await _repository.SaveChangesAsync(cancellationToken);
        await BookingModerationNotifications.NotifyVehicleCustomersAsync(_repository.Bookings,
            vehicle.Id, restricted: true, _notificationService, _logger, cancellationToken);
        await NotifyOwnerAsync(
            vehicle,
            null,
            "ListingRejected",
            "Xe bị từ chối đăng",
            $"Xe {vehicle.LicensePlate} bị từ chối đăng. Lý do: {reason.Trim()}",
            "Both",
            cancellationToken,
            reason.Trim());
    }

    private Task NotifyOwnerAsync(
        Vehicle vehicle,
        long? documentId,
        string action,
        string title,
        string body,
        string channel,
        CancellationToken cancellationToken,
        string? reason = null,
        string? deduplicationKey = null)
    {
        var status = action switch
        {
            "DocumentVerified" => VehicleDocumentVerificationStatus.Verified.ToString(),
            "DocumentRejected" => VehicleDocumentVerificationStatus.Rejected.ToString(),
            "DocumentNeedMoreInfo" => VehicleDocumentVerificationStatus.NeedMoreInfo.ToString(),
            "ListingApproved" => VehicleStatus.Approved,
            "ListingRejected" => VehicleStatus.Rejected,
            _ => vehicle.Status
        };

        return _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = vehicle.OwnerId,
            Type = documentId.HasValue ? "VehicleDocumentVerification" : "VehicleListingModeration",
            Title = title,
            Body = body,
            DataJson = JsonSerializer.Serialize(new
            {
                vehicleId = vehicle.Id,
                vehicleDocumentId = documentId,
                status,
                reason,
                targetPath = $"/owner/vehicles/{vehicle.Id}",
                action
            }),
            Channel = channel,
            DeduplicationKey = deduplicationKey ?? (documentId.HasValue
                ? $"vehicle:{vehicle.Id}:document:{documentId.Value}:{status}"
                : $"vehicle:{vehicle.Id}:listing:{status}")
        }, cancellationToken);
    }

    private async Task<Vehicle> GetVehicleAsync(long vehicleId, CancellationToken cancellationToken)
    {
        return await _repository.GetVehicleByIdAsync(vehicleId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
    }

    private async Task<VehicleDocument> GetDocumentAsync(long vehicleId, long documentId, CancellationToken cancellationToken)
    {
        return await _repository.GetVehicleDocumentAsync(vehicleId, documentId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_DOCUMENT_NOT_FOUND);
    }

    private Task LogManualDecisionAsync(
        Vehicle vehicle,
        VehicleDocument document,
        string action,
        string recommendation,
        string message,
        CancellationToken cancellationToken)
    {
        return _logService.LogAsync(new VehicleVerificationLogEntry
        {
            VehicleId = vehicle.Id,
            VehicleDocumentId = document.Id,
            OwnerId = vehicle.OwnerId,
            Provider = "MANUAL_REVIEW",
            Action = action,
            ActorUserId = _currentUserContext.UserId,
            Recommendation = recommendation,
            Message = message,
            FilePublicId = ReadDocument(document.FilePublicId),
            Response = new
            {
                Status = document.VerificationStatus.ToString(),
                document.Verified,
                Reason = document.DecisionReason
            }
        }, cancellationToken);
    }

    private string? ReadDocument(string? value) => _encryption is null ? value : _encryption.Decrypt(value);

    private VehicleDocumentResponse ToVehicleDocumentResponse(VehicleDocument doc)
    {
        return new VehicleDocumentResponse
        {
            Id = doc.Id,
            DocType = doc.DocType,
            FileUrl = DocumentImageLink.Vehicle(doc.Id),
            ExpiryDate = doc.ExpiryDate,
            Verified = doc.Verified,
            IsCurrent = doc.IsCurrent,
            VerificationStatus = doc.VerificationStatus.ToString(),
            VerificationProvider = doc.VerificationProvider,
            ProcessedAt = doc.ProcessedAt,
            DecisionReason = doc.DecisionReason,
            OcrLicensePlate = ReadDocument(doc.OcrLicensePlate),
            OcrBrand = doc.OcrBrand,
            OcrModel = doc.OcrModel,
            OcrEngineNumber = ReadDocument(doc.OcrEngineNumber),
            OcrChassisNumber = ReadDocument(doc.OcrChassisNumber),
            OcrConfidence = doc.OcrConfidence,
            CreatedAt = doc.CreatedAt
        };
    }
}
