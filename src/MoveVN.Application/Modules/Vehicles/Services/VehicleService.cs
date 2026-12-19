using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using System.Text.Json;
using System.Security.Cryptography;
using MoveVN.Application.Common;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Common.Security;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Ai.DTOs;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Application.Modules.Vehicles.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;

namespace MoveVN.Application.Modules.Vehicles.Services;

public class VehicleService : IVehicleService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly IPricingCalculatorService _pricingCalculator;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly IVehicleRegistrationVerificationService _vehicleRegistrationVerificationService;
    private readonly IVehicleVerificationLogService _vehicleVerificationLogService;
    private readonly IVehicleDocumentUploadAttemptLimiter _uploadAttemptLimiter;
    private readonly IVehicleDocumentVerificationReceiptStore _receiptStore;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IRegionalPriceSyncService _regionalPriceSync;
    private readonly IAiVehicleSearchClient _aiVehicleSearchClient;
    private readonly IAzureTranslatorClient _translatorClient;
    private readonly INotificationService? _notifications;
    private readonly ILogger<VehicleService>? _logger;
    private readonly IEncryptionService? _encryption;
    private readonly IUserRepository? _users;
    private readonly IAuditLogService? _auditLog;

    public VehicleService(
        IVehicleCatalogRepository repository,
        IPricingCalculatorService pricingCalculator,
        ICloudinaryService cloudinaryService,
        IVehicleRegistrationVerificationService vehicleRegistrationVerificationService,
        IVehicleVerificationLogService vehicleVerificationLogService,
        IVehicleDocumentUploadAttemptLimiter uploadAttemptLimiter,
        IRegionalPriceSyncService regionalPriceSync,
        IVehicleDocumentVerificationReceiptStore receiptStore,
        IUnitOfWork unitOfWork,
        IAiVehicleSearchClient aiVehicleSearchClient,
        IAzureTranslatorClient translatorClient,
        INotificationService? notifications = null,
        ILogger<VehicleService>? logger = null,
        IEncryptionService? encryption = null,
        IUserRepository? users = null,
        IAuditLogService? auditLog = null)
    {
        _repository = repository;
        _users = users;
        _auditLog = auditLog;
        _encryption = encryption;
        _pricingCalculator = pricingCalculator;
        _translatorClient = translatorClient;
        _notifications = notifications;
        _logger = logger;
        _cloudinaryService = cloudinaryService;
        _vehicleRegistrationVerificationService = vehicleRegistrationVerificationService;
        _vehicleVerificationLogService = vehicleVerificationLogService;
        _uploadAttemptLimiter = uploadAttemptLimiter;
        _regionalPriceSync = regionalPriceSync;
        _receiptStore = receiptStore;
        _unitOfWork = unitOfWork;
        _aiVehicleSearchClient = aiVehicleSearchClient;
    }

    public async Task<PagedResult<VehicleListItemResponse>> GetMyVehiclesAsync(
        long ownerId, string? type, string? keyword, string? sortBy, int page, int pageSize,
        int? brandId, int? modelId, string? status,
        string? fuelType, string? seatCount, string? transmission, string? bodyType, string? bikeType, string? engineCapacity,
        CancellationToken cancellationToken = default)
        => await _repository.GetOwnerVehiclesAsync(ownerId, type, keyword, sortBy, page, pageSize, brandId, modelId, status, fuelType, seatCount, transmission, bodyType, bikeType, engineCapacity, cancellationToken);

    public async Task<VehicleDetailResponse> GetByIdAsync(long id, long ownerId, string? lang = null, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleByIdAndOwnerIdAsync(id, ownerId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        var brand = await _repository.GetVehicleBrandByIdAsync(vehicle.BrandId, cancellationToken);
        var model = await _repository.GetVehicleModelByIdAsync(vehicle.ModelId, cancellationToken);
        var variant = vehicle.VariantId.HasValue
            ? await _repository.GetVehicleModelVariantByIdAsync(vehicle.VariantId.Value, cancellationToken)
            : null;
        var area = vehicle.AreaId.HasValue
            ? await _repository.GetAreaByIdAsync(vehicle.AreaId.Value, cancellationToken)
            : null;
        var region = area is not null
            ? await _repository.GetPricingRegionByIdAsync(area.PricingRegionId, cancellationToken)
            : null;
        var pricing = await _repository.GetVehiclePricingByVehicleIdAsync(vehicle.Id, cancellationToken);
        PricingSuggestionResponse? suggestion = null;
        if (vehicle.AreaId.HasValue)
        {
            suggestion = await _pricingCalculator.GetSuggestionAsync(vehicle.ModelId, vehicle.AreaId.Value, cancellationToken: cancellationToken);
        }

        var images = await _repository.GetVehicleImageResponsesAsync(vehicle.Id, cancellationToken);
        var features = await _repository.GetVehicleFeatureResponsesAsync(vehicle.Id, lang, cancellationToken);
        var surchargePolicies = await _repository.GetVehicleSurchargePolicyResponsesAsync(vehicle.Id, includeInactive: true, cancellationToken: cancellationToken);
        var documentEntities = await _repository.GetVehicleDocumentsAsync(vehicle.Id, includeDeleted: false, cancellationToken);
        var documents = documentEntities.Select(ToVehicleDocumentResponse).ToList();

        return new VehicleDetailResponse
        {
            Id = vehicle.Id,
            OwnerId = vehicle.OwnerId,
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
            Latitude = vehicle.Latitude,
            Longitude = vehicle.Longitude,
            DeliveryFreeRadiusKm = vehicle.DeliveryFreeRadiusKm,
            DeliveryFeePerKm = vehicle.DeliveryFeePerKm,
            DeliveryMaxRadiusKm = vehicle.DeliveryMaxRadiusKm,
            AreaName = area is not null ? $"{area.Province} - {area.District}" : null,
            PricingRegionId = area?.PricingRegionId,
            PricingRegionCode = region?.Code,
            PricePerDay = vehicle.PricePerDay,
            DepositPercent = vehicle.DepositPercent,
            SecurityRequiresDeposit = vehicle.SecurityRequiresDeposit,
            SecurityDepositAmount = vehicle.SecurityDepositAmount,
            PricingMode = pricing?.PricingMode,
            FixedPricePerDay = pricing?.FixedPricePerDay,
            AutoMinPrice = pricing?.AutoMinPrice,
            AutoMaxPrice = pricing?.AutoMaxPrice,
            CurrentPricePerDay = pricing?.CurrentPricePerDay,
            SuggestedBasePrice = suggestion?.BasePrice,
            SuggestedMinPrice = suggestion?.SuggestedMinPrice,
            SuggestedMaxPrice = suggestion?.SuggestedMaxPrice,
            Status = vehicle.Status,
            IsModerationHeld = vehicle.ModerationHoldReportId.HasValue,
            RejectionReason = vehicle.RejectionReason,
            FeaturedImage = images.FirstOrDefault(i => i.IsPrimary)?.ImageUrl,
            Images = images,
            Features = features,
            SurchargePolicies = surchargePolicies,
            Documents = documents,
            CreatedAt = vehicle.CreatedAt,
        };
    }

    public async Task<VehicleDetailResponse> CreateAsync(long ownerId, CreateVehicleRequest request, CancellationToken cancellationToken = default)
    {
        VehicleDetailResponse result = null!;
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            result = await CreateCoreAsync(ownerId, request, ct), cancellationToken);
        await NotifyModeratorsAsync(result, resubmitted: false, cancellationToken);
        return result;
    }

    private async Task<VehicleDetailResponse> CreateCoreAsync(long ownerId, CreateVehicleRequest request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(request.DocumentFileUrl))
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_FILE_REQUIRED);

        var brand = await _repository.GetVehicleBrandByIdAsync(request.BrandId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_BRAND_NOT_FOUND);
        var model = await _repository.GetVehicleModelByIdAsync(request.ModelId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);
        if (!model.IsActive || !brand.IsActive)
            throw new AppException(ErrorCode.VEHICLE_MODEL_INACTIVE);

        if (NormalizeVehicleType(brand.VehicleType) != NormalizeVehicleType(request.VehicleType))
            throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);

        if (request.AreaId.HasValue)
        {
            var area = await _repository.GetAreaByIdAsync(request.AreaId.Value, cancellationToken)
                ?? throw new AppException(ErrorCode.AREA_NOT_FOUND);
            if (!area.IsActive)
                throw new AppException(ErrorCode.AREA_NOT_FOUND);
        }

        if (request.VariantId.HasValue)
        {
            var variant = await _repository.GetVehicleModelVariantByIdAsync(request.VariantId.Value, cancellationToken)
                ?? throw new AppException(ErrorCode.VEHICLE_MODEL_VARIANT_NOT_FOUND);
            if (variant.ModelId != request.ModelId || NormalizeVehicleType(variant.VehicleType) != NormalizeVehicleType(request.VehicleType))
                throw new AppException(ErrorCode.VEHICLE_MODEL_VARIANT_NOT_FOUND);
        }

        await ValidateFeaturesAsync(request.FeatureIds, request.VehicleType, cancellationToken);
        ValidateDeposit(request.DepositPercent, request.SecurityRequiresDeposit, request.SecurityDepositAmount);
        ValidateDelivery(request.DeliveryFreeRadiusKm, request.DeliveryFeePerKm, request.DeliveryMaxRadiusKm);

        var licensePlate = request.LicensePlate.Trim();
        var normalizedPlate = VehicleLicensePlate.Normalize(licensePlate);
        if (normalizedPlate.Length != 0 && await _repository.Vehicles
                .AnyAsync(VehicleLicensePlate.DuplicateFilter(normalizedPlate), cancellationToken))
        {
            throw new AppException(ErrorCode.VEHICLE_LICENSE_PLATE_DUPLICATED);
        }

        var pricingRequest = BuildPricingRequest(request);
        var vehicleForValidation = new Vehicle
        {
            ModelId = request.ModelId,
            AreaId = request.AreaId
        };
        await _pricingCalculator.ValidatePricingAsync(vehicleForValidation, pricingRequest, cancellationToken);
        var currentPrice = await _pricingCalculator.CalculateCurrentPriceAsync(vehicleForValidation, pricingRequest, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);

        var vehicle = new Vehicle
        {
            OwnerId = ownerId,
            BrandId = request.BrandId,
            ModelId = request.ModelId,
            VariantId = request.VariantId,
            VehicleType = request.VehicleType,
            Year = request.Year,
            LicensePlate = licensePlate,
            OdometerKm = request.OdometerKm,
            Description = request.Description,
            DescriptionEn = string.IsNullOrWhiteSpace(request.DescriptionEn) ? null : request.DescriptionEn.Trim(),
            Address = request.Address,
            AreaId = request.AreaId,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            DeliveryFreeRadiusKm = request.DeliveryFreeRadiusKm,
            DeliveryFeePerKm = request.DeliveryFeePerKm,
            DeliveryMaxRadiusKm = request.DeliveryMaxRadiusKm,
            PricePerDay = currentPrice,
            DepositPercent = request.DepositPercent,
            SecurityRequiresDeposit = request.SecurityRequiresDeposit,
            SecurityDepositAmount = request.SecurityRequiresDeposit ? request.SecurityDepositAmount : 0,
            Status = VehicleStatus.Pending,
            CreatedAt = DateTime.UtcNow,
        };

        _repository.Add(vehicle);
        await _repository.SaveChangesAsync(cancellationToken);

        await SyncSurchargePoliciesAsync(vehicle.Id, request.SurchargePolicies, cancellationToken);

        if (request.FeatureIds.Count != 0)
        {
            foreach (var featureId in request.FeatureIds)
            {
                _repository.Add(new VehicleFeatureMapping { VehicleId = vehicle.Id, FeatureId = featureId });
            }
            await _repository.SaveChangesAsync(cancellationToken);
        }

        if (request.ImageUrls.Count != 0)
        {
            for (var i = 0; i < request.ImageUrls.Count; i++)
            {
                _repository.Add(new VehicleImage
                {
                    VehicleId = vehicle.Id,
                    ImageUrl = request.ImageUrls[i],
                    IsPrimary = request.FeaturedImageIndex == i,
                    SortOrder = (byte)i,
                });
            }
            await _repository.SaveChangesAsync(cancellationToken);
        }

        _repository.Add(new VehiclePricing
        {
            VehicleId = vehicle.Id,
            PricingMode = pricingRequest.PricingMode,
            FixedPricePerDay = pricingRequest.PricingMode == PricingModes.Fixed ? pricingRequest.FixedPricePerDay : null,
            AutoMinPrice = pricingRequest.PricingMode == PricingModes.Auto ? pricingRequest.AutoMinPrice : null,
            AutoMaxPrice = pricingRequest.PricingMode == PricingModes.Auto ? pricingRequest.AutoMaxPrice : null,
            CurrentPricePerDay = currentPrice,
            LastCalculatedAt = pricingRequest.PricingMode == PricingModes.Auto ? DateTime.UtcNow : null,
            LastUpdatedAt = DateTime.UtcNow
        });
        await _repository.SaveChangesAsync(cancellationToken);

        return await GetByIdAsync(vehicle.Id, ownerId, null, cancellationToken);
    }

    public async Task<VehicleDescriptionSuggestionResponse> GenerateDescriptionSuggestionAsync(
        VehicleDescriptionSuggestionRequest request,
        CancellationToken cancellationToken = default)
    {
        var brand = await _repository.GetVehicleBrandByIdAsync(request.BrandId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_BRAND_NOT_FOUND);
        var model = await _repository.GetVehicleModelByIdAsync(request.ModelId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);

        if (!brand.IsActive || !model.IsActive || model.BrandId != brand.Id
            || NormalizeVehicleType(brand.VehicleType) != NormalizeVehicleType(request.VehicleType))
            throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);

        VehicleModelVariant? variant = null;
        if (request.VariantId.HasValue)
        {
            variant = await _repository.GetVehicleModelVariantByIdAsync(request.VariantId.Value, cancellationToken)
                ?? throw new AppException(ErrorCode.VEHICLE_MODEL_VARIANT_NOT_FOUND);
            if (!variant.IsActive || variant.ModelId != model.Id
                || NormalizeVehicleType(variant.VehicleType) != NormalizeVehicleType(request.VehicleType))
                throw new AppException(ErrorCode.VEHICLE_MODEL_VARIANT_NOT_FOUND);
        }

        Area? area = null;
        if (request.AreaId.HasValue)
        {
            area = await _repository.GetAreaByIdAsync(request.AreaId.Value, cancellationToken)
                ?? throw new AppException(ErrorCode.AREA_NOT_FOUND);
            if (!area.IsActive)
                throw new AppException(ErrorCode.AREA_NOT_FOUND);
        }

        var featureIds = (request.FeatureIds ?? []).Distinct().ToList();
        await ValidateFeaturesAsync(featureIds, request.VehicleType, cancellationToken);
        var featureNames = await _repository.VehicleFeatures
            .AsNoTracking()
            .Where(feature => featureIds.Contains(feature.Id))
            .OrderBy(feature => feature.Name)
            .Select(feature => feature.Name)
            .ToListAsync(cancellationToken);

        try
        {
            var result = await _aiVehicleSearchClient.GenerateVehicleDescriptionAsync(
                new AiVehicleDescriptionSuggestionRequest
                {
                    BrandName = brand.Name,
                    ModelName = model.Name,
                    VariantName = variant?.Name,
                    VehicleType = NormalizeVehicleType(request.VehicleType),
                    Year = request.Year,
                    OdometerKm = request.OdometerKm,
                    SeatCount = variant?.SeatCount,
                    Transmission = variant?.Transmission,
                    FuelType = variant?.FuelType,
                    BodyType = variant?.BodyType,
                    BikeType = variant?.BikeType,
                    EngineCapacity = variant?.EngineCapacity,
                    Features = featureNames,
                    Address = request.Address?.Trim(),
                    AreaName = area is null ? null : $"{area.Province} - {area.District}",
                    ExistingDescription = request.ExistingDescription?.Trim()
                },
                cancellationToken);

            if (string.IsNullOrWhiteSpace(result.Description))
                throw new InvalidOperationException("AI service returned an empty vehicle description.");

            return new VehicleDescriptionSuggestionResponse
            {
                Description = result.Description.Trim()
            };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppException(ErrorCode.VEHICLE_DESCRIPTION_GENERATION_FAILED);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            throw new AppException(ErrorCode.VEHICLE_DESCRIPTION_GENERATION_FAILED);
        }
    }

    public async Task<VehicleDescriptionTranslationResponse> TranslateVehicleDescriptionAsync(
        VehicleDescriptionTranslationRequest request,
        CancellationToken cancellationToken = default)
    {
        var text = request.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Nội dung cần dịch không được để trống."]);
        }

        if (text.Length > 1500)
        {
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Nội dung mô tả tối đa 1500 ký tự."]);
        }

        if (!_translatorClient.IsConfigured)
        {
            throw new AppException(ErrorCode.TRANSLATOR_NOT_CONFIGURED);
        }

        try
        {
            var translated = await _translatorClient.TranslateAsync(text, "en", "vi", cancellationToken);
            return new VehicleDescriptionTranslationResponse { Text = translated };
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AppException(ErrorCode.VEHICLE_DESCRIPTION_TRANSLATION_FAILED);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidOperationException or System.Text.Json.JsonException)
        {
            throw new AppException(ErrorCode.VEHICLE_DESCRIPTION_TRANSLATION_FAILED);
        }
    }

    public async Task<VehicleDetailResponse> CreateVerifiedAsync(
        long ownerId, CreateVehicleRequest request, Stream documentStream, string documentFileName, string verificationId,
        CancellationToken cancellationToken = default)
    {
        await EnsureDocumentUploadAllowedAsync(ownerId, cancellationToken);
        using var buffer = new MemoryStream();
        await documentStream.CopyToAsync(buffer, cancellationToken);
        var fileBytes = buffer.ToArray();
        var fileHash = Convert.ToHexString(SHA256.HashData(fileBytes));

        VehicleDocumentVerificationReceipt? receipt;
        try
        {
            receipt = await _receiptStore.GetAsync(verificationId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_RECEIPT_UNAVAILABLE);
        }

        if (!ReceiptMatches(receipt, ownerId, request, fileHash))
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_VERIFICATION_EXPIRED);

        try
        {
            receipt = await _receiptStore.ConsumeAsync(verificationId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_RECEIPT_UNAVAILABLE);
        }

        if (!ReceiptMatches(receipt, ownerId, request, fileHash))
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_VERIFICATION_EXPIRED);

        using var cloudStream = new MemoryStream(fileBytes);
        var upload = await _cloudinaryService.UploadAsync(
            cloudStream, documentFileName,
            $"movevn/private/vehicles/{ownerId}/registration",
            cancellationToken);

        long vehicleId = 0;
        VehicleDocument? document = null;
        try
        {
            await _unitOfWork.ExecuteInTransactionAsync(async transactionToken =>
            {
                var created = await CreateCoreAsync(ownerId, request, transactionToken);
                vehicleId = created.Id;
                var vehicle = await _repository.GetVehicleByIdAndOwnerIdAsync(vehicleId, ownerId, transactionToken)
                    ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
                document = new VehicleDocument
                {
                    VehicleId = vehicleId,
                    DocType = "Registration",
                    FileUrl = ProtectDocument(upload.Url)!,
                    FilePublicId = ProtectDocument(upload.PublicId),
                    IsCurrent = true,
                    CreatedAt = DateTime.UtcNow
                };
                ApplyVerificationResult(vehicle, document, receipt!.Result);
                _repository.Add(document);
                await _repository.SaveChangesAsync(transactionToken);
            }, cancellationToken);
        }
        catch
        {
            try
            {
                await _cloudinaryService.TryDeleteDocumentAsync(upload.PublicId, upload.Url, CancellationToken.None);
            }
            catch
            {
                // Preserve the original transaction failure if Cloudinary cleanup also fails.
            }
            throw;
        }

        await _vehicleVerificationLogService.LogAsync(new VehicleVerificationLogEntry
        {
            VehicleId = vehicleId,
            VehicleDocumentId = document!.Id,
            OwnerId = ownerId,
            Recommendation = receipt!.Result.Recommendation,
            Response = receipt.Result,
            Flags = receipt.Result.Flags,
            OcrConfidence = receipt.Result.OcrConfidence,
            Message = receipt.Result.Message,
            FilePublicId = upload.PublicId
        }, cancellationToken);

        var result = await GetByIdAsync(vehicleId, ownerId, null, cancellationToken);
        await NotifyModeratorsAsync(result, resubmitted: false, cancellationToken);
        return result;
    }

    public async Task<string> UploadImageAsync(long ownerId, Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        var upload = await _cloudinaryService.UploadAsync(
            fileStream,
            fileName,
            $"movevn/vehicles/{ownerId}/images",
            cancellationToken);

        return upload.Url;
    }

    public async Task<VehicleDocumentPreviewResponse> PreviewDocumentAsync(
        long ownerId, Stream fileStream, string fileName, string vehicleType, int brandId, int modelId, string licensePlate,
        CancellationToken cancellationToken = default)
    {
        await EnsureDocumentUploadAllowedAsync(ownerId, cancellationToken);
        var brand = await _repository.GetVehicleBrandByIdAsync(brandId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_BRAND_NOT_FOUND);
        var model = await _repository.GetVehicleModelByIdAsync(modelId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);
        if (!brand.IsActive || !model.IsActive)
            throw new AppException(ErrorCode.VEHICLE_MODEL_INACTIVE);
        if (NormalizeVehicleType(brand.VehicleType) != NormalizeVehicleType(vehicleType))
            throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);

        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);
        var fileBytes = buffer.ToArray();
        using var verificationStream = new MemoryStream(fileBytes);
        var result = await _vehicleRegistrationVerificationService.VerifyFileAsync(new VehicleRegistrationVerificationRequest
        {
            ExpectedVehicleType = NormalizeVehicleType(vehicleType),
            ExpectedLicensePlate = licensePlate,
            ExpectedBrand = brand.Name,
            ExpectedModel = model.Name
        }, verificationStream, fileName, cancellationToken);

        string? verificationId = null;
        DateTime? expiresAt = null;
        if (result.Recommendation is "Pass" or "ManualReview")
        {
            var receipt = new VehicleDocumentVerificationReceipt
            {
                OwnerId = ownerId,
                FileHash = Convert.ToHexString(SHA256.HashData(fileBytes)),
                VehicleType = NormalizeVehicleType(vehicleType),
                BrandId = brandId,
                ModelId = modelId,
                LicensePlate = NormalizeLicensePlate(licensePlate),
                Result = result
            };
            try
            {
                verificationId = await _receiptStore.CreateAsync(receipt, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new AppException(ErrorCode.VEHICLE_DOCUMENT_RECEIPT_UNAVAILABLE);
            }
            expiresAt = receipt.ExpiresAt;
        }

        if (result.Recommendation is ("Reject" or "NeedMoreInfo") && !IsTechnicalVerificationFailure(result))
            await _uploadAttemptLimiter.RegisterFailureAsync(ownerId, cancellationToken);
        else if (result.Recommendation is "Pass" or "ManualReview")
            await _uploadAttemptLimiter.RegisterAcceptedAsync(ownerId, cancellationToken);

        return new VehicleDocumentPreviewResponse
        {
            Recommendation = result.Recommendation,
            Message = result.Message,
            Flags = result.Flags,
            VerificationId = verificationId,
            ExpiresAt = expiresAt
        };
    }

    public async Task<VehicleDetailResponse> UploadDocumentAsync(long id, long ownerId, Stream fileStream, string fileName, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleByIdAndOwnerIdAsync(id, ownerId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        var existingCurrentDocuments = await _repository.GetCurrentVehicleDocumentsAsync(vehicle.Id, cancellationToken);
        if (vehicle.Status is VehicleStatus.Approved or VehicleStatus.Hidden
            || existingCurrentDocuments.Any(document =>
                document.VerificationStatus == VehicleDocumentVerificationStatus.Verified))
        {
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_IMMUTABLE);
        }

        await EnsureDocumentUploadAllowedAsync(ownerId, cancellationToken);

        if (existingCurrentDocuments.Any(document =>
                document.VerificationStatus is VehicleDocumentVerificationStatus.Pending
                    or VehicleDocumentVerificationStatus.ManualReview))
        {
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_VERIFICATION_PENDING);
        }

        var brand = await _repository.GetVehicleBrandByIdAsync(vehicle.BrandId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_BRAND_NOT_FOUND);
        var model = await _repository.GetVehicleModelByIdAsync(vehicle.ModelId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);

        using var buffer = new MemoryStream();
        await fileStream.CopyToAsync(buffer, cancellationToken);
        var fileBytes = buffer.ToArray();
        var verificationRequest = new VehicleRegistrationVerificationRequest
        {
            ExpectedVehicleType = NormalizeVehicleType(vehicle.VehicleType),
            ExpectedLicensePlate = vehicle.LicensePlate,
            ExpectedBrand = brand.Name,
            ExpectedModel = model.Name
        };

        VehicleRegistrationVerificationResult verificationResult;
        try
        {
            using var verificationStream = new MemoryStream(fileBytes);
            verificationResult = await _vehicleRegistrationVerificationService.VerifyFileAsync(
                verificationRequest, verificationStream, fileName, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            await _vehicleVerificationLogService.LogAsync(new VehicleVerificationLogEntry
            {
                VehicleId = vehicle.Id,
                OwnerId = ownerId,
                Request = verificationRequest,
                ErrorMessage = ex.Message
            }, cancellationToken);
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_VERIFICATION_FAILED);
        }

        if (verificationResult.Recommendation is not ("Pass" or "ManualReview"))
        {
            if (verificationResult.Recommendation is ("Reject" or "NeedMoreInfo") && !IsTechnicalVerificationFailure(verificationResult))
                await _uploadAttemptLimiter.RegisterFailureAsync(ownerId, cancellationToken);

            await _vehicleVerificationLogService.LogAsync(new VehicleVerificationLogEntry
            {
                VehicleId = vehicle.Id,
                OwnerId = ownerId,
                Request = verificationRequest,
                Response = verificationResult,
                Recommendation = verificationResult.Recommendation,
                Flags = verificationResult.Flags,
                OcrConfidence = verificationResult.OcrConfidence,
                Message = verificationResult.Message
            }, cancellationToken);
            throw new AppException(ErrorCode.VEHICLE_DOCUMENT_NOT_ACCEPTED,
                string.IsNullOrWhiteSpace(verificationResult.Message) ? null : [verificationResult.Message],
                new { verificationResult.Recommendation, verificationResult.Flags });
        }

        using var cloudStream = new MemoryStream(fileBytes);
        var upload = await _cloudinaryService.UploadAsync(
            cloudStream,
            fileName,
            $"movevn/private/vehicles/{ownerId}/{vehicle.Id}/registration",
            cancellationToken);

        foreach (var existing in existingCurrentDocuments)
            existing.IsCurrent = false;

        var document = new VehicleDocument
        {
            VehicleId = vehicle.Id,
            DocType = "Registration",
            FileUrl = ProtectDocument(upload.Url)!,
            FilePublicId = ProtectDocument(upload.PublicId),
            IsCurrent = true,
            CreatedAt = DateTime.UtcNow
        };

        ApplyVerificationResult(vehicle, document, verificationResult);
        var resubmittedFromRejected = vehicle.Status == VehicleStatus.Rejected
            && document.VerificationStatus is VehicleDocumentVerificationStatus.Verified or VehicleDocumentVerificationStatus.ManualReview;
        if (resubmittedFromRejected)
        {
            vehicle.Status = VehicleStatus.Pending;
        }
        _repository.Add(document);
        await _repository.SaveChangesAsync(cancellationToken);

        await _uploadAttemptLimiter.RegisterAcceptedAsync(ownerId, cancellationToken);

        await _vehicleVerificationLogService.LogAsync(new VehicleVerificationLogEntry
        {
            VehicleId = vehicle.Id,
            VehicleDocumentId = document.Id,
            OwnerId = ownerId,
            Request = verificationRequest,
            Response = verificationResult,
            Recommendation = verificationResult.Recommendation,
            Flags = verificationResult.Flags,
            OcrConfidence = verificationResult.OcrConfidence,
            Message = verificationResult.Message,
            FilePublicId = ReadDocument(document.FilePublicId)
        }, cancellationToken);

        if (document.VerificationStatus == VehicleDocumentVerificationStatus.Verified)
        {
            await DeleteReplacedDocumentsAsync(vehicle.Id, document.Id, cancellationToken);
            await _repository.SaveChangesAsync(cancellationToken);
        }

        var updatedDetail = await GetByIdAsync(vehicle.Id, ownerId, null, cancellationToken);
        if (resubmittedFromRejected)
        {
            await NotifyModeratorsAsync(updatedDetail, resubmitted: true, cancellationToken);
        }

        return updatedDetail;
    }

    public async Task<VehicleDetailResponse> UpdateAsync(long id, long ownerId, UpdateVehicleRequest request, CancellationToken cancellationToken = default)
    {
        (VehicleDetailResponse Vehicle, bool RequiresReview) result = (null!, false);
        await _unitOfWork.ExecuteInTransactionAsync(async ct =>
            result = await UpdateCoreAsync(id, ownerId, request, ct), cancellationToken);
        if (result.RequiresReview)
            await NotifyModeratorsAsync(result.Vehicle, resubmitted: true, cancellationToken);
        return result.Vehicle;
    }

    private async Task<(VehicleDetailResponse Vehicle, bool RequiresReview)> UpdateCoreAsync(
        long id, long ownerId, UpdateVehicleRequest request, CancellationToken cancellationToken)
    {
        var vehicle = await _repository.GetVehicleByIdAndOwnerIdAsync(id, ownerId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
        using var auditScope = _auditLog?.SuppressAutomaticCapture("Vehicle", vehicle.Id);

        if (!string.Equals(vehicle.LicensePlate.Trim(), request.LicensePlate?.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new AppException(ErrorCode.VEHICLE_IDENTITY_IMMUTABLE);

        var existingMappings = await _repository.GetVehicleFeatureMappingsAsync(vehicle.Id, cancellationToken);
        var requestedFeatureIds = request.FeatureIds.Distinct().OrderBy(id => id).ToList();
        var existingFeatureIds = existingMappings.Select(mapping => mapping.FeatureId).Distinct().OrderBy(id => id).ToList();
        var before = await CaptureAuditSnapshotAsync(vehicle, existingFeatureIds, cancellationToken);
        var requestedImageUrls = request.ImageUrls?
            .Where(url => !string.IsNullOrWhiteSpace(url))
            .Select(url => url.Trim())
            .ToList();
        List<VehicleImage> existingImages = request.ImageUrls is null
            ? []
            : await _repository.VehicleImages
                .Where(image => image.VehicleId == vehicle.Id)
                .OrderBy(image => image.SortOrder)
                .ThenBy(image => image.Id)
                .ToListAsync(cancellationToken);
        var requestedPrimaryImageIndex = requestedImageUrls is { Count: > 0 }
            ? request.FeaturedImageIndex is int featuredIndex && featuredIndex >= 0 && featuredIndex < requestedImageUrls.Count
                ? featuredIndex
                : 0
            : -1;
        var existingPrimaryImageIndex = existingImages.FindIndex(image => image.IsPrimary);
        var imagesChanged = requestedImageUrls is not null
            && (!existingImages.Select(image => image.ImageUrl).SequenceEqual(requestedImageUrls, StringComparer.Ordinal)
                || existingPrimaryImageIndex != requestedPrimaryImageIndex);
        var requiresReview = vehicle.Year != request.Year
            || !SameText(vehicle.Description, request.Description)
            || (request.DescriptionEn is not null && !SameText(vehicle.DescriptionEn, request.DescriptionEn))
            || !SameText(vehicle.Address, request.Address)
            || vehicle.AreaId != request.AreaId
            || vehicle.Latitude != request.Latitude
            || vehicle.Longitude != request.Longitude
            || !existingFeatureIds.SequenceEqual(requestedFeatureIds)
            || imagesChanged;

        vehicle.Year = request.Year;
        vehicle.OdometerKm = request.OdometerKm;
        vehicle.Description = request.Description;
        // Omitted = keep existing EN (older mobile builds don't send it); empty string = clear.
        if (request.DescriptionEn is not null)
            vehicle.DescriptionEn = string.IsNullOrWhiteSpace(request.DescriptionEn) ? null : request.DescriptionEn.Trim();
        vehicle.Address = request.Address;
        vehicle.AreaId = request.AreaId;
        vehicle.Latitude = request.Latitude;
        vehicle.Longitude = request.Longitude;
        vehicle.DeliveryFreeRadiusKm = request.DeliveryFreeRadiusKm;
        vehicle.DeliveryFeePerKm = request.DeliveryFeePerKm;
        vehicle.DeliveryMaxRadiusKm = request.DeliveryMaxRadiusKm;
        ValidateDeposit(request.DepositPercent, request.SecurityRequiresDeposit, request.SecurityDepositAmount);
        ValidateDelivery(request.DeliveryFreeRadiusKm, request.DeliveryFeePerKm, request.DeliveryMaxRadiusKm);
        vehicle.DepositPercent = request.DepositPercent;
        vehicle.SecurityRequiresDeposit = request.SecurityRequiresDeposit;
        vehicle.SecurityDepositAmount = request.SecurityRequiresDeposit ? request.SecurityDepositAmount : 0;

        if (requiresReview && vehicle.Status != VehicleStatus.Pending)
        {
            // Preserve the previous decision until the new listing is approved.
            vehicle.Status = VehicleStatus.Pending;
        }

        if (request.AreaId.HasValue)
        {
            var area = await _repository.GetAreaByIdAsync(request.AreaId.Value, cancellationToken)
                ?? throw new AppException(ErrorCode.AREA_NOT_FOUND);
            if (!area.IsActive)
                throw new AppException(ErrorCode.AREA_NOT_FOUND);
        }

        await _repository.SaveChangesAsync(cancellationToken);
        if (vehicle.AreaId.HasValue)
            await _regionalPriceSync.SyncAreaAsync(vehicle.AreaId.Value, cancellationToken);

        await SyncSurchargePoliciesAsync(vehicle.Id, request.SurchargePolicies, cancellationToken);

        await ValidateFeaturesAsync(request.FeatureIds, vehicle.VehicleType, cancellationToken);
        foreach (var mapping in existingMappings)
        {
            _repository.Remove(mapping);
        }

        foreach (var featureId in requestedFeatureIds)
        {
            _repository.Add(new VehicleFeatureMapping { VehicleId = vehicle.Id, FeatureId = featureId });
        }

        if (imagesChanged && requestedImageUrls is not null)
        {
            foreach (var image in existingImages)
            {
                _repository.Remove(image);
            }

            for (var index = 0; index < requestedImageUrls.Count; index++)
            {
                _repository.Add(new VehicleImage
                {
                    VehicleId = vehicle.Id,
                    ImageUrl = requestedImageUrls[index],
                    IsPrimary = index == requestedPrimaryImageIndex,
                    SortOrder = (byte)index
                });
            }
        }
        await _repository.SaveChangesAsync(cancellationToken);

        var pricing = await _repository.GetVehiclePricingByVehicleIdAsync(vehicle.Id, cancellationToken);
        if (pricing is not null)
        {
            var pricingRequest = new UpdateVehiclePricingRequest
            {
                PricingMode = string.IsNullOrWhiteSpace(pricing.PricingMode) ? PricingModes.Fixed : pricing.PricingMode,
                FixedPricePerDay = pricing.FixedPricePerDay,
                AutoMinPrice = pricing.AutoMinPrice,
                AutoMaxPrice = pricing.AutoMaxPrice
            };
            await _pricingCalculator.ValidatePricingAsync(vehicle, pricingRequest, cancellationToken);
            pricing.CurrentPricePerDay = await _pricingCalculator.CalculateCurrentPriceAsync(vehicle, pricingRequest, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
            pricing.LastUpdatedAt = DateTime.UtcNow;
            vehicle.PricePerDay = pricing.CurrentPricePerDay;
            await _repository.SaveChangesAsync(cancellationToken);
        }

        var after = await CaptureAuditSnapshotAsync(vehicle, requestedFeatureIds, cancellationToken);
        if (_auditLog is not null && !string.Equals(before, after, StringComparison.Ordinal))
            await _auditLog.LogAsync(ownerId, "System", "Vehicle.Update", "Vehicle", vehicle.Id,
                before, after, ct: cancellationToken);

        return (await GetByIdAsync(vehicle.Id, ownerId, null, cancellationToken), requiresReview);
    }

    private Task<string> CaptureAuditSnapshotAsync(Vehicle vehicle, IReadOnlyCollection<int> featureIds, CancellationToken ct)
        => VehicleAuditSnapshot.CaptureAsync(_repository, vehicle, featureIds, ct);

    private async Task NotifyModeratorsAsync(VehicleDetailResponse vehicle, bool resubmitted, CancellationToken ct)
    {
        if (_notifications is null || _users is null || vehicle.Status != VehicleStatus.Pending) return;
        // One event per successful submission, one notification per account even with both roles.
        var submission = resubmitted ? Guid.NewGuid().ToString("N") : "created";
        var notified = new HashSet<long>();
        foreach (var role in new[] { "Admin", "Staff" })
        {
            List<User> recipients;
            try { recipients = await _users.GetUsersByRoleAsync([role], ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger?.LogWarning(ex, "Could not resolve {Role} recipients for vehicle {VehicleId}", role, vehicle.Id);
                continue;
            }
            foreach (var user in recipients.Where(u => u.Status == "Active"))
            {
                if (!notified.Add(user.Id)) continue;
                try
                {
                    await _notifications.CreateAsync(new CreateNotificationRequest
                    {
                        UserId = user.Id,
                        Type = "VehicleListingModeration",
                        Title = resubmitted ? "Xe đã cập nhật, cần duyệt lại" : "Có xe mới chờ duyệt",
                        Body = resubmitted
                            ? $"Xe {vehicle.LicensePlate} đã được chủ xe cập nhật. Vui lòng kiểm tra và duyệt lại."
                            : $"Chủ xe vừa đăng xe {vehicle.LicensePlate}. Vui lòng kiểm tra và duyệt đăng.",
                        DataJson = JsonSerializer.Serialize(new
                        {
                            vehicleId = vehicle.Id, status = vehicle.Status,
                            action = resubmitted ? "ListingResubmitted" : "ListingSubmitted",
                            targetPath = $"/{role.ToLowerInvariant()}/vehicle-listings/{vehicle.Id}"
                        }),
                        Channel = "InApp",
                        DeduplicationKey = $"vehicle:{vehicle.Id}:submission:{submission}:{user.Id}"
                    }, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger?.LogWarning(ex, "Vehicle {VehicleId} submission notification failed for user {UserId}", vehicle.Id, user.Id);
                }
            }
        }
    }

    private static bool SameText(string? left, string? right)
        => string.Equals(left?.Trim() ?? string.Empty, right?.Trim() ?? string.Empty, StringComparison.Ordinal);

    public async Task ToggleStatusAsync(long id, long ownerId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleByIdAndOwnerIdAsync(id, ownerId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        MoveVN.Application.Modules.ViolationReports.ViolationVehicleGuard.EnsureCanPublishOrBook(vehicle);

        vehicle.Status = vehicle.Status switch
        {
            VehicleStatus.Approved => VehicleStatus.Hidden,
            VehicleStatus.Hidden => VehicleStatus.Approved,
            _ => throw new AppException(ErrorCode.VEHICLE_TOGGLE_INVALID)
        };

        await _repository.SaveChangesAsync(cancellationToken);
        if (vehicle.Status == VehicleStatus.Hidden && _notifications != null)
            await BookingModerationNotifications.NotifyVehicleCustomersAsync(_repository.Bookings,
                vehicle.Id, restricted: false, _notifications, _logger, cancellationToken);
        if (vehicle.AreaId.HasValue)
            await _regionalPriceSync.SyncAreaAsync(vehicle.AreaId.Value, cancellationToken);
    }

    public async Task DeleteVehicleAsync(long id, long ownerId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.Vehicles
            .FirstOrDefaultAsync(v => v.Id == id && v.OwnerId == ownerId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);

        if (vehicle.Status == VehicleStatus.Approved)
            throw new AppException(ErrorCode.VEHICLE_DELETE_APPROVED);

        var now = DateTime.UtcNow;
        var hasActiveBookings = await _repository.Bookings
            .AnyAsync(b =>
                b.VehicleId == id &&
                b.EndDate > now &&
                b.Status != "Cancelled" &&
                b.Status != "Rejected", cancellationToken);

        if (hasActiveBookings)
            throw new AppException(ErrorCode.VEHICLE_DELETE_ACTIVE_BOOKINGS);

        _repository.Remove(vehicle);
        await _repository.SaveChangesAsync(cancellationToken);
    }

    private void ApplyVerificationResult(
        Vehicle vehicle,
        VehicleDocument document,
        VehicleRegistrationVerificationResult result)
    {
        document.VerificationProvider = "AI_VERIFICATION";
        document.ProcessedAt = DateTime.UtcNow;
        document.OcrLicensePlate = ProtectDocument(result.Extracted.LicensePlate);
        document.OcrBrand = result.Extracted.Brand;
        document.OcrModel = result.Extracted.Model;
        document.OcrEngineNumber = ProtectDocument(result.Extracted.EngineNumber);
        document.OcrChassisNumber = ProtectDocument(result.Extracted.ChassisNumber);
        document.OcrConfidence = result.OcrConfidence;
        document.DecisionReason = result.Message ?? BuildDecisionReason(result);

        switch (result.Recommendation)
        {
            case "Pass":
                document.Verified = true;
                document.VerificationStatus = VehicleDocumentVerificationStatus.Verified;
                document.DecisionReason = null;
                break;
            case "NeedMoreInfo":
                document.Verified = false;
                document.VerificationStatus = VehicleDocumentVerificationStatus.NeedMoreInfo;
                break;
            case "ManualReview":
                document.Verified = false;
                document.VerificationStatus = VehicleDocumentVerificationStatus.ManualReview;
                break;
            case "Reject":
                document.Verified = false;
                document.VerificationStatus = VehicleDocumentVerificationStatus.Rejected;
                vehicle.Status = VehicleStatus.Rejected;
                vehicle.RejectionReason = document.DecisionReason;
                break;
            default:
                document.Verified = false;
                document.VerificationStatus = VehicleDocumentVerificationStatus.Failed;
                break;
        }
    }

    private static string? BuildDecisionReason(VehicleRegistrationVerificationResult result)
    {
        return result.Flags.Count == 0
            ? null
            : string.Join(", ", result.Flags);
    }

    private static bool IsTechnicalVerificationFailure(VehicleRegistrationVerificationResult result)
        => result.Flags.Any(flag => flag is "OCR_ENGINE_UNAVAILABLE" or "OCR_PROCESSING_FAILED");

    private static bool ReceiptMatches(VehicleDocumentVerificationReceipt? receipt, long ownerId, CreateVehicleRequest request, string fileHash)
        => receipt is not null
            && receipt.ExpiresAt > DateTime.UtcNow
            && receipt.OwnerId == ownerId
            && receipt.FileHash == fileHash
            && receipt.VehicleType == NormalizeVehicleType(request.VehicleType)
            && receipt.BrandId == request.BrandId
            && receipt.ModelId == request.ModelId
            && receipt.LicensePlate == NormalizeLicensePlate(request.LicensePlate)
            && receipt.Result.Recommendation is "Pass" or "ManualReview";

    private static string NormalizeLicensePlate(string value)
        => VehicleLicensePlate.Normalize(value);

    private async Task EnsureDocumentUploadAllowedAsync(long ownerId, CancellationToken cancellationToken)
    {
        var state = await _uploadAttemptLimiter.GetStateAsync(ownerId, cancellationToken);
        if (state.IsLocked)
        {
            throw new AppException(
                ErrorCode.VEHICLE_DOCUMENT_UPLOAD_LOCKED,
                state.LockedUntil.HasValue ? [state.LockedUntil.Value.ToString("O")] : null);
        }
    }

    private string? ProtectDocument(string? value) => _encryption is null ? value : _encryption.ProtectDocument(value);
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

    private async Task DeleteReplacedDocumentsAsync(long vehicleId, long currentDocumentId, CancellationToken cancellationToken)
    {
        var oldDocuments = await _repository.GetReplacedVehicleDocumentsForCleanupAsync(vehicleId, currentDocumentId, cancellationToken);

        foreach (var document in oldDocuments)
        {
            try
            {
                document.DeletedAt = DateTime.UtcNow;
                document.DeleteReason = "Replaced by verified document";
                await _repository.SaveChangesAsync(cancellationToken);
                var physicallyDeleted = await _cloudinaryService.TryDeleteDocumentAsync(document.FilePublicId, document.FileUrl, cancellationToken);

                await _vehicleVerificationLogService.LogAsync(new VehicleVerificationLogEntry
                {
                    VehicleId = document.VehicleId,
                    VehicleDocumentId = document.Id,
                    FilePublicId = ReadDocument(document.FilePublicId),
                    FileDeletedAt = physicallyDeleted ? document.DeletedAt : null,
                    DeletionReason = document.DeleteReason
                }, cancellationToken);
            }
            catch
            {
                // Cleanup must not block a verified replacement document.
            }
        }
    }

    private static UpdateVehiclePricingRequest BuildPricingRequest(CreateVehicleRequest request)
    {
        var pricingMode = string.IsNullOrWhiteSpace(request.PricingMode) ? PricingModes.Fixed : request.PricingMode.Trim();
        return new UpdateVehiclePricingRequest
        {
            PricingMode = pricingMode,
            FixedPricePerDay = pricingMode == PricingModes.Fixed ? request.FixedPricePerDay ?? request.PricePerDay : null,
            AutoMinPrice = pricingMode == PricingModes.Auto ? request.AutoMinPrice : null,
            AutoMaxPrice = pricingMode == PricingModes.Auto ? request.AutoMaxPrice : null
        };
    }

    private async Task ValidateFeaturesAsync(IEnumerable<int> featureIds, string vehicleType, CancellationToken cancellationToken)
    {
        var requestedIds = featureIds.ToList();
        var ids = requestedIds.Distinct().ToList();
        if (ids.Count == 0)
            return;

        if (ids.Count != requestedIds.Count)
            throw new AppException(ErrorCode.VEHICLE_FEATURE_NOT_FOUND);

        var normalizedVehicleType = NormalizeVehicleType(vehicleType);
        var count = await _repository.CountActiveVehicleFeaturesAsync(ids, normalizedVehicleType, cancellationToken);

        if (count != ids.Count)
            throw new AppException(ErrorCode.VEHICLE_FEATURE_NOT_FOUND);
    }

    private static void ValidateDeposit(int depositPercent, bool securityRequiresDeposit, decimal securityDepositAmount)
    {
        if (depositPercent < 20 || depositPercent > 50)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Phần trăm tiền cọc phải từ 20 đến 50%."]);
        if (securityRequiresDeposit && securityDepositAmount <= 0)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Số tiền thế chấp phải lớn hơn 0."]);
    }

    private static void ValidateDelivery(decimal? freeRadiusKm, decimal? feePerKm, decimal? maxRadiusKm)
    {
        if (freeRadiusKm.HasValue && (freeRadiusKm.Value < 0 || freeRadiusKm.Value > 1000))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Bán kính giao xe miễn phí phải từ 0 đến 1000 km."]);
        if (feePerKm.HasValue && (feePerKm.Value < 0 || feePerKm.Value > 1000000))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Phí giao xe mỗi km phải từ 0 đến 1.000.000đ."]);
        if (maxRadiusKm.HasValue && (maxRadiusKm.Value < 1 || maxRadiusKm.Value > 10000))
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Bán kính giao xe tối đa phải từ 1 đến 10000 km."]);
        if (freeRadiusKm.HasValue && maxRadiusKm.HasValue && maxRadiusKm.Value < freeRadiusKm.Value)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Bán kính giao xe tối đa phải lớn hơn hoặc bằng bán kính miễn phí."]);
    }

    private async Task SyncSurchargePoliciesAsync(long vehicleId, List<VehicleSurchargePolicyRequest> requests, CancellationToken cancellationToken)
    {
        ValidateSurchargePolicies(requests);

        var existing = await _repository.GetVehicleSurchargePoliciesAsync(vehicleId, includeInactive: true, cancellationToken: cancellationToken);
        var existingById = existing.ToDictionary(policy => policy.Id);
        var requestedIds = requests.Where(request => request.Id.HasValue).Select(request => request.Id!.Value).ToHashSet();

        foreach (var policy in existing)
        {
            if (!requestedIds.Contains(policy.Id))
            {
                policy.IsActive = false;
                policy.UpdatedAt = DateTime.UtcNow;
            }
        }

        foreach (var request in requests)
        {
            if (request.Id.HasValue && existingById.TryGetValue(request.Id.Value, out var policy))
            {
                ApplySurchargePolicy(policy, request);
                continue;
            }

            var newPolicy = new VehicleSurchargePolicy { VehicleId = vehicleId };
            ApplySurchargePolicy(newPolicy, request);
            _repository.Add(newPolicy);
        }

        await _repository.SaveChangesAsync(cancellationToken);
    }

    private static void ApplySurchargePolicy(VehicleSurchargePolicy policy, VehicleSurchargePolicyRequest request)
    {
        policy.FeeType = request.FeeType.Trim();
        policy.Name = request.Name.Trim();
        policy.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        policy.CalculationMethod = request.CalculationMethod.Trim();
        policy.UnitPrice = request.UnitPrice;
        policy.IncludedKm = request.IncludedKm;
        policy.AllowanceScope = string.IsNullOrWhiteSpace(request.AllowanceScope) ? null : request.AllowanceScope.Trim();
        policy.LateGraceHours = ResolveHours(request.LateGraceHours, request.LateGraceMinutes);
        policy.LateDayThresholdHours = ResolveHours(request.LateDayThresholdHours, request.LateDayThresholdMinutes);
        policy.LateDailyRate = request.LateDailyRate;
        policy.MaxAmount = request.MaxAmount;
        policy.IsActive = request.IsActive;
        policy.UpdatedAt = DateTime.UtcNow;
    }

    private static decimal? ResolveHours(decimal? hours, int? minutes)
    {
        if (hours.HasValue) return hours.Value;
        if (minutes.HasValue) return Math.Round(minutes.Value / 60m, 2);
        return null;
    }

    private static void ValidateSurchargePolicies(IEnumerable<VehicleSurchargePolicyRequest> requests)
    {
        var allowedFeeTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "ExcessMileage", "LateReturn", "Cleaning", "Deodorization", "Custom"
        };
        var allowedCalculationMethods = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PerKm", "PerHour", "PerDay", "Fixed"
        };
        var allowedAllowanceScopes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "PerBooking", "PerDay"
        };

        foreach (var request in requests)
        {
            if (!allowedFeeTypes.Contains(request.FeeType.Trim()))
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Loại phụ phí không hợp lệ."]);
            if (string.IsNullOrWhiteSpace(request.Name))
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Tên phụ phí là bắt buộc."]);
            if (!allowedCalculationMethods.Contains(request.CalculationMethod.Trim()))
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Cách tính phụ phí không hợp lệ."]);
            if (request.UnitPrice <= 0)
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Giá phụ phí phải lớn hơn 0."]);
            if (request.IncludedKm is < 0)
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Số km bao gồm không hợp lệ."]);
            if (!string.IsNullOrWhiteSpace(request.AllowanceScope) && !allowedAllowanceScopes.Contains(request.AllowanceScope.Trim()))
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Phạm vi km bao gồm không hợp lệ."]);
            if (ResolveHours(request.LateGraceHours, request.LateGraceMinutes) is < 0
                || ResolveHours(request.LateDayThresholdHours, request.LateDayThresholdMinutes) is < 0)
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Mốc thời gian phí trễ (giờ) không hợp lệ."]);
            if (request.LateDailyRate is <= 0 || request.MaxAmount is <= 0)
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Giới hạn số tiền phụ phí không hợp lệ."]);
        }
    }

    private static string NormalizeVehicleType(string value)
        => value.Equals("Motorcycle", StringComparison.OrdinalIgnoreCase) ? "Motorbike" : value;
}
