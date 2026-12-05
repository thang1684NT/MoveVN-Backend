using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Common.Security;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Vehicles.Services;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Admin.Services;

public class AdminPostManagementService : IAdminPostManagementService
{
    private readonly MoveVN.Application.Modules.Documents.Interfaces.IDocumentUploadTicketService? _documentTickets;
    private readonly IVehicleCatalogRepository _repository;
    private readonly IPricingCalculatorService _pricingCalculator;
    private readonly IVehicleRegistrationVerificationService _vehicleRegistrationVerificationService;
    private readonly IVehicleVerificationLogService _vehicleVerificationLogService;
    private readonly IVehicleEmbeddingScheduler _embeddingScheduler;
    private readonly IEncryptionService? _encryption;
    private readonly IAuditLogService? _auditLog;
    private readonly ICurrentUserContext? _currentUser;
    private readonly IUnitOfWork? _unitOfWork;

    public AdminPostManagementService(
        IVehicleCatalogRepository repository,
        IPricingCalculatorService pricingCalculator,
        IVehicleRegistrationVerificationService vehicleRegistrationVerificationService,
        IVehicleVerificationLogService vehicleVerificationLogService,
        IVehicleEmbeddingScheduler embeddingScheduler,
        IEncryptionService? encryption = null, MoveVN.Application.Modules.Documents.Interfaces.IDocumentUploadTicketService? documentTickets = null,
        IAuditLogService? auditLog = null, ICurrentUserContext? currentUser = null, IUnitOfWork? unitOfWork = null)
    {
        _repository = repository;
        _auditLog = auditLog;
        _currentUser = currentUser;
        _unitOfWork = unitOfWork;
        _documentTickets = documentTickets;
        _encryption = encryption;
        _pricingCalculator = pricingCalculator;
        _vehicleRegistrationVerificationService = vehicleRegistrationVerificationService;
        _vehicleVerificationLogService = vehicleVerificationLogService;
        _embeddingScheduler = embeddingScheduler;
    }

    private string? ProtectDocument(string? value) => _encryption is null ? value : _encryption.ProtectDocument(value);
    private string? ReadDocument(string? value) => _encryption is null ? value : _encryption.Decrypt(value);

    public async Task<AdminPostStatsResponse> GetPostStatsAsync(CancellationToken cancellationToken = default, int days = 30, string? vehicleType = null)
    {
        if (days is not (7 or 30 or 90) || vehicleType?.Length > 32)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Invalid post statistics filter."]);

        var vehicles = _repository.Vehicles.AsNoTracking();
        var today = VietnamTime.Date(DateTime.UtcNow);
        var periodStart = VietnamTime.StartOfDayUtc(today.AddDays(1 - days));
        var periodEnd = VietnamTime.StartOfDayUtc(today.AddDays(1));
        var months = Enumerable.Range(-5, 6).Select(i => new DateOnly(today.Year, today.Month, 1).AddMonths(i)).ToArray();
        var monthStart = VietnamTime.StartOfDayUtc(months[0]);
        var totals = await vehicles.GroupBy(v => new { v.VehicleType, v.Status })
            .Select(g => new { g.Key.VehicleType, g.Key.Status, Count = g.Count(), Added = g.Count(v => v.CreatedAt >= periodStart && v.CreatedAt < periodEnd) })
            .ToListAsync(cancellationToken);
        var typeCounts = totals.GroupBy(x => x.VehicleType).Select(g => new PostVehicleTypeCount(g.Key,
            g.Sum(x => x.Count), g.Sum(x => x.Added), g.Where(x => x.Status == VehicleStatus.Pending).Sum(x => x.Count),
            g.Where(x => x.Status == VehicleStatus.Approved).Sum(x => x.Count))).ToDictionary(x => x.VehicleType);
        typeCounts.TryAdd("Car", new("Car", 0, 0, 0, 0));
        typeCounts.TryAdd("Motorbike", new("Motorbike", 0, 0, 0, 0));

        var monthly = await vehicles.Where(v => v.CreatedAt >= monthStart && v.CreatedAt < periodEnd)
            .GroupBy(v => new { Year = v.CreatedAt.AddHours(7).Year, Month = v.CreatedAt.AddHours(7).Month, v.VehicleType })
            .Select(g => new { g.Key.Year, g.Key.Month, g.Key.VehicleType, Count = g.Count() }).ToListAsync(cancellationToken);
        var monthlyPostStats = months.Select(month => new MonthlyPostCount
        {
            Month = month.ToString("MM/yyyy"),
            Count = monthly.Where(x => x.Year == month.Year && x.Month == month.Month).Sum(x => x.Count)
        }).ToList();

        var recent = string.IsNullOrWhiteSpace(vehicleType) ? vehicles : vehicles.Where(v => v.VehicleType == vehicleType.Trim());
        var recentItems = await recent.OrderByDescending(v => v.CreatedAt).ThenByDescending(v => v.Id).Take(10)
            .Select(v => new AdminPostRecentItem
            {
                Id = v.Id,
                VehicleType = v.VehicleType,
                BrandName = v.Brand.Name,
                ModelName = v.Model.Name,
                LicensePlate = v.LicensePlate,
                PricePerDay = v.PricePerDay,
                Status = v.Status,
                CreatedAt = v.CreatedAt
            }).ToListAsync(cancellationToken);

        return new AdminPostStatsResponse
        {
            TotalVehicles = totals.Sum(x => x.Count),
            PendingListings = totals.Where(x => x.Status == VehicleStatus.Pending).Sum(x => x.Count),
            ApprovedListings = totals.Where(x => x.Status == VehicleStatus.Approved).Sum(x => x.Count),
            RejectedListings = totals.Where(x => x.Status == VehicleStatus.Rejected).Sum(x => x.Count),
            HiddenListings = totals.Where(x => x.Status == VehicleStatus.Hidden).Sum(x => x.Count),
            TotalOwners = await vehicles.Select(v => v.OwnerId).Distinct().CountAsync(cancellationToken),
            AddedInPeriod = totals.Sum(x => x.Added),
            VehicleTypeChart = [new() { Label = "Ô tô", Value = typeCounts["Car"].Total }, new() { Label = "Xe máy", Value = typeCounts["Motorbike"].Total }],
            VehicleTypes = typeCounts.Values.OrderBy(x => x.VehicleType).ToList(),
            MonthlyPostStats = monthlyPostStats,
            MonthlyPostTypes = monthly.Select(x => new MonthlyPostTypeCount($"{x.Month:00}/{x.Year:0000}", x.VehicleType, x.Count)).ToList(),
            RecentPosts = recentItems
        };
    }

    public async Task<AdminVehicleOcrPreviewResponse> PreviewVehicleOcrAsync(AdminVehicleOcrPreviewRequest request, CancellationToken cancellationToken = default)
    {
        if (request.CavetImage is null || request.CavetImage.Content.Length == 0)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Vui lòng tải lên ảnh cavet xe."]);

        var verifyRequest = new VehicleRegistrationVerificationRequest
        {
            ExpectedVehicleType = NormalizeVehicleType(request.VehicleType),
            ExpectedLicensePlate = request.ExpectedLicensePlate,
            ExpectedBrand = request.ExpectedBrand,
            ExpectedModel = request.ExpectedModel
        };

        VehicleRegistrationVerificationResult result;
        try
        {
            using var stream = new MemoryStream(request.CavetImage.Content);
            result = await _vehicleRegistrationVerificationService.VerifyFileAsync(verifyRequest, stream, request.CavetImage.FileName, cancellationToken);
        }
        catch (Exception ex)
        {
            return new AdminVehicleOcrPreviewResponse
            {
                Success = false,
                Message = $"OCR failed: {ex.Message}"
            };
        }

        return new AdminVehicleOcrPreviewResponse
        {
            Success = true,
            LicensePlate = result.Extracted.LicensePlate,
            Brand = result.Extracted.Brand,
            Model = result.Extracted.Model,
            EngineNumber = result.Extracted.EngineNumber,
            ChassisNumber = result.Extracted.ChassisNumber,
            Confidence = result.OcrConfidence,
            Recommendation = result.Recommendation,
            Flags = result.Flags,
            Message = result.Message
        };
    }

    public async Task<VehicleDetailResponse> CreateVehicleAsync(CreateAdminVehicleRequest request, long adminUserId, CancellationToken cancellationToken = default)
    {
        var ownerExists = await _repository.Vehicles
            .AsNoTracking()
            .AnyAsync(v => v.OwnerId == request.OwnerId, cancellationToken);

        if (!ownerExists)
        {
            var ownerProfile = await _repository.OwnerProfiles
                .AsNoTracking()
                .FirstOrDefaultAsync(op => op.UserId == request.OwnerId, cancellationToken);
            if (ownerProfile is null)
                throw new AppException(ErrorCode.VALIDATION_ERROR, ["Chủ xe không tồn tại."]);
        }

        var adminNormalizedPlate = VehicleLicensePlate.Normalize(request.LicensePlate.Trim());
        if (adminNormalizedPlate.Length != 0 && await _repository.Vehicles
                .AnyAsync(VehicleLicensePlate.DuplicateFilter(adminNormalizedPlate), cancellationToken))
        {
            throw new AppException(ErrorCode.VEHICLE_LICENSE_PLATE_DUPLICATED);
        }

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
            OwnerId = request.OwnerId,
            BrandId = request.BrandId,
            ModelId = request.ModelId,
            VariantId = request.VariantId,
            VehicleType = request.VehicleType,
            Year = request.Year,
            LicensePlate = request.LicensePlate.Trim(),
            OdometerKm = request.OdometerKm,
            Description = request.Description,
            DescriptionEn = string.IsNullOrWhiteSpace(request.DescriptionEn) ? null : request.DescriptionEn.Trim(),
            Address = request.Address,
            AreaId = request.AreaId,
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            PricePerDay = currentPrice,
            DepositPercent = request.DepositPercent,
            SecurityRequiresDeposit = request.SecurityRequiresDeposit,
            SecurityDepositAmount = request.SecurityRequiresDeposit ? request.SecurityDepositAmount : 0,
            DeliveryFreeRadiusKm = request.DeliveryFreeRadiusKm,
            DeliveryFeePerKm = request.DeliveryFeePerKm,
            DeliveryMaxRadiusKm = request.DeliveryMaxRadiusKm,

            Status = VehicleStatus.Approved,
            ApprovedBy = adminUserId,
            ApprovedAt = DateTime.UtcNow,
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

        if (!string.IsNullOrWhiteSpace(request.DocumentFileUrl))
        {
            var document = new VehicleDocument
            {
                VehicleId = vehicle.Id,
                DocType = "Registration",
                FileUrl = ProtectDocument(_documentTickets?.Resolve(request.DocumentFileUrl) ?? request.DocumentFileUrl)!,
                IsCurrent = true
            };
            _repository.Add(document);
            await _repository.SaveChangesAsync(cancellationToken);

            if (request.UseOcr)
            {
                await VerifyVehicleDocumentAsync(vehicle, brand.Name, model.Name, document, cancellationToken);
            }
            else
            {
                document.Verified = true;
                document.VerificationStatus = VehicleDocumentVerificationStatus.Verified;
                document.VerificationProvider = "ADMIN_MANUAL";
                document.OcrConfidence = 1.0m;
                document.OcrLicensePlate = ProtectDocument(request.LicensePlate);
                document.OcrBrand = brand.Name;
                document.OcrModel = model.Name;
                document.OcrEngineNumber = ProtectDocument(request.EngineNumber);
                document.OcrChassisNumber = ProtectDocument(request.ChassisNumber);
                document.ProcessedAt = DateTime.UtcNow;
                await _repository.SaveChangesAsync(cancellationToken);
            }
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

        _embeddingScheduler.Enqueue(vehicle.Id);

        return await GetVehicleResponseAsync(vehicle, cancellationToken);
    }

    public async Task<PagedResult<AdminOwnerListItem>> GetOwnersWithVehiclesAsync(string? keyword, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var ownerQuery = _repository.OwnerProfiles.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var lowerKeyword = keyword.ToLower();
            var matchingUserIds = await _repository.Vehicles
                .AsNoTracking()
                .Select(v => v.OwnerId)
                .Distinct()
                .ToListAsync(cancellationToken);

            var users = await _repository.Users
                .AsNoTracking()
                .Where(u => matchingUserIds.Contains(u.Id) &&
                    (u.FullName.ToLower().Contains(lowerKeyword) ||
                     (u.Email != null && u.Email.ToLower().Contains(lowerKeyword))))
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);

            ownerQuery = ownerQuery.Where(op => users.Contains(op.UserId));
        }

        var totalCount = await ownerQuery.CountAsync(cancellationToken);

        var owners = await ownerQuery
            .OrderByDescending(op => op.UserId)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var ownerUserIds = owners.Select(o => o.UserId).ToList();

        var usersMap = await _repository.Users
            .AsNoTracking()
            .Where(u => ownerUserIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, cancellationToken);

        var vehicleCounts = await _repository.Vehicles
            .AsNoTracking()
            .Where(v => ownerUserIds.Contains(v.OwnerId))
            .GroupBy(v => new { v.OwnerId, v.VehicleType })
            .Select(g => new { g.Key.OwnerId, g.Key.VehicleType, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var items = owners.Select(op =>
        {
            var totalVehicles = vehicleCounts.Where(vc => vc.OwnerId == op.UserId).Sum(vc => vc.Count);
            var carCount = vehicleCounts.Where(vc => vc.OwnerId == op.UserId && vc.VehicleType == "Car").Sum(vc => vc.Count);
            var motorbikeCount = vehicleCounts.Where(vc => vc.OwnerId == op.UserId && vc.VehicleType == "Motorbike").Sum(vc => vc.Count);
            usersMap.TryGetValue(op.UserId, out var user);

            return new AdminOwnerListItem
            {
                UserId = op.UserId,
                FullName = user?.FullName ?? "",
                Email = user?.Email,
                Phone = user?.Phone,
                AvatarUrl = user?.AvatarUrl,
                IsVerified = op.IsVerified,
                TotalVehicles = totalVehicles,
                CarCount = carCount,
                MotorbikeCount = motorbikeCount
            };
        }).ToList();

        return new PagedResult<AdminOwnerListItem>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<PagedResult<AdminOwnerVehicleListItem>> GetOwnerVehiclesAsync(long ownerId, string? vehicleType, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = _repository.Vehicles
            .AsNoTracking()
            .Where(v => v.OwnerId == ownerId);

        if (!string.IsNullOrWhiteSpace(vehicleType))
            query = query.Where(v => v.VehicleType == vehicleType);

        var totalCount = await query.CountAsync(cancellationToken);

        var vehicles = await query
            .OrderByDescending(v => v.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var ownerUser = await _repository.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == ownerId, cancellationToken);
        var ownerFullName = ownerUser?.FullName ?? "";

        var items = new List<AdminOwnerVehicleListItem>();
        foreach (var v in vehicles)
        {
            var brand = await _repository.GetVehicleBrandByIdAsync(v.BrandId, cancellationToken);
            var model = await _repository.GetVehicleModelByIdAsync(v.ModelId, cancellationToken);
            var variant = v.VariantId.HasValue
                ? await _repository.GetVehicleModelVariantByIdAsync(v.VariantId.Value, cancellationToken)
                : null;
            var images = await _repository.GetVehicleImageResponsesAsync(v.Id, cancellationToken);

            items.Add(new AdminOwnerVehicleListItem
            {
                Id = v.Id,
                OwnerFullName = ownerFullName,
                VehicleType = v.VehicleType,
                BrandName = brand?.Name ?? "",
                ModelName = model?.Name ?? "",
                VariantName = variant?.Name ?? "",
                Year = v.Year,
                LicensePlate = v.LicensePlate,
                PricePerDay = v.PricePerDay,
                Status = v.Status,
                FeaturedImage = images.FirstOrDefault(i => i.IsPrimary)?.ImageUrl ?? images.FirstOrDefault()?.ImageUrl,
                CreatedAt = v.CreatedAt
            });
        }

        return new PagedResult<AdminOwnerVehicleListItem>
        {
            Items = items,
            TotalCount = totalCount,
            Page = page,
            PageSize = pageSize,
        };
    }

    public async Task<VehicleDetailResponse> GetVehicleByIdAsync(long vehicleId, CancellationToken cancellationToken = default)
    {
        var vehicle = await _repository.GetVehicleWithDetailsByIdAsync(vehicleId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
        return await GetVehicleResponseAsync(vehicle, cancellationToken);
    }

    public async Task<VehicleDetailResponse> UpdateVehicleAsync(long vehicleId, UpdateAdminVehicleRequest request, CancellationToken cancellationToken = default)
    {
        (VehicleDetailResponse Vehicle, bool SearchChanged) result = (null!, false);
        if (_unitOfWork is not null)
            await _unitOfWork.ExecuteInTransactionAsync(async ct =>
                result = await UpdateVehicleCoreAsync(vehicleId, request, ct), cancellationToken);
        else result = await UpdateVehicleCoreAsync(vehicleId, request, cancellationToken);
        if (result.Vehicle.Status == VehicleStatus.Approved && result.SearchChanged)
            _embeddingScheduler.Enqueue(result.Vehicle.Id);
        return result.Vehicle;
    }

    private async Task<(VehicleDetailResponse Vehicle, bool SearchChanged)> UpdateVehicleCoreAsync(
        long vehicleId, UpdateAdminVehicleRequest request, CancellationToken cancellationToken)
    {
        var vehicle = await _repository.GetVehicleByIdAsync(vehicleId, cancellationToken)
            ?? throw new AppException(ErrorCode.VEHICLE_NOT_FOUND);
        using var auditScope = _auditLog?.SuppressAutomaticCapture("Vehicle", vehicle.Id);
        var beforeFeatureIds = (await _repository.GetVehicleFeatureMappingsAsync(vehicle.Id, cancellationToken)).Select(m => m.FeatureId).ToArray();
        var before = await VehicleAuditSnapshot.CaptureAsync(_repository, vehicle, beforeFeatureIds, cancellationToken);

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

        var pricingRequest = BuildUpdatePricingRequest(request);
        var vehicleForValidation = new Vehicle
        {
            ModelId = request.ModelId,
            AreaId = request.AreaId
        };
        await _pricingCalculator.ValidatePricingAsync(vehicleForValidation, pricingRequest, cancellationToken);

        var existingMappings = await _repository.GetVehicleFeatureMappingsAsync(vehicle.Id, cancellationToken);
        var existingFeatureIds = existingMappings.Select(mapping => mapping.FeatureId).Distinct().OrderBy(id => id).ToList();
        var requestedFeatureIds = request.FeatureIds.Distinct().OrderBy(id => id).ToList();
        var searchContentChanged = vehicle.BrandId != request.BrandId
            || vehicle.ModelId != request.ModelId
            || vehicle.VariantId != request.VariantId
            || !SameText(vehicle.VehicleType, request.VehicleType)
            || vehicle.Year != request.Year
            || !SameText(vehicle.Description, request.Description)
            || !SameText(vehicle.Address, request.Address)
            || vehicle.AreaId != request.AreaId
            || vehicle.Latitude != request.Latitude
            || vehicle.Longitude != request.Longitude
            || !existingFeatureIds.SequenceEqual(requestedFeatureIds);

        vehicle.BrandId = request.BrandId;
        vehicle.ModelId = request.ModelId;
        vehicle.VariantId = request.VariantId;
        vehicle.VehicleType = request.VehicleType;
        vehicle.Year = request.Year;
        vehicle.LicensePlate = request.LicensePlate;
        vehicle.OdometerKm = request.OdometerKm;
        vehicle.Description = request.Description;
        if (request.DescriptionEn is not null)
            vehicle.DescriptionEn = string.IsNullOrWhiteSpace(request.DescriptionEn) ? null : request.DescriptionEn.Trim();
        vehicle.Address = request.Address;
        vehicle.AreaId = request.AreaId;
        vehicle.Latitude = request.Latitude;
        vehicle.Longitude = request.Longitude;
        vehicle.DepositPercent = request.DepositPercent;
        vehicle.SecurityRequiresDeposit = request.SecurityRequiresDeposit;
        vehicle.SecurityDepositAmount = request.SecurityRequiresDeposit ? request.SecurityDepositAmount : 0;
        vehicle.DeliveryFreeRadiusKm = request.DeliveryFreeRadiusKm;
        vehicle.DeliveryFeePerKm = request.DeliveryFeePerKm;
        vehicle.DeliveryMaxRadiusKm = request.DeliveryMaxRadiusKm;


        await _repository.SaveChangesAsync(cancellationToken);

        foreach (var mapping in existingMappings)
        {
            _repository.Remove(mapping);
        }
        if (request.FeatureIds.Count != 0)
        {
            foreach (var featureId in requestedFeatureIds)
            {
                _repository.Add(new VehicleFeatureMapping { VehicleId = vehicle.Id, FeatureId = featureId });
            }
        }
        await _repository.SaveChangesAsync(cancellationToken);

        if (request.ImageUrls is not null)
        {
            var requestedImageUrls = request.ImageUrls
                .Where(url => !string.IsNullOrWhiteSpace(url))
                .Select(url => url.Trim())
                .ToList();
            var existingImages = await _repository.VehicleImages
                .Where(image => image.VehicleId == vehicle.Id)
                .OrderBy(image => image.SortOrder)
                .ThenBy(image => image.Id)
                .ToListAsync(cancellationToken);
            var primaryIndex = requestedImageUrls.Count == 0 ? -1
                : request.FeaturedImageIndex is int requestedIndex && requestedIndex >= 0 && requestedIndex < requestedImageUrls.Count
                    ? requestedIndex : 0;

            if (!existingImages.Select(image => image.ImageUrl).SequenceEqual(requestedImageUrls, StringComparer.Ordinal)
                || existingImages.FindIndex(image => image.IsPrimary) != primaryIndex)
            {
                foreach (var image in existingImages)
                    _repository.Remove(image);

                for (var index = 0; index < requestedImageUrls.Count; index++)
                {
                    _repository.Add(new VehicleImage
                    {
                        VehicleId = vehicle.Id,
                        ImageUrl = requestedImageUrls[index],
                        IsPrimary = index == primaryIndex,
                        SortOrder = (byte)index
                    });
                }
                await _repository.SaveChangesAsync(cancellationToken);
            }
        }

        await SyncSurchargePoliciesAsync(vehicle.Id, request.SurchargePolicies, cancellationToken);

        var pricing = await _repository.GetVehiclePricingByVehicleIdAsync(vehicle.Id, cancellationToken);
        if (pricing is not null)
        {
            pricing.PricingMode = pricingRequest.PricingMode;
            pricing.FixedPricePerDay = pricingRequest.PricingMode == PricingModes.Fixed ? pricingRequest.FixedPricePerDay : null;
            pricing.AutoMinPrice = pricingRequest.PricingMode == PricingModes.Auto ? pricingRequest.AutoMinPrice : null;
            pricing.AutoMaxPrice = pricingRequest.PricingMode == PricingModes.Auto ? pricingRequest.AutoMaxPrice : null;
            pricing.CurrentPricePerDay = await _pricingCalculator.CalculateCurrentPriceAsync(vehicleForValidation, pricingRequest, DateOnly.FromDateTime(DateTime.UtcNow), cancellationToken);
            pricing.LastUpdatedAt = DateTime.UtcNow;
            vehicle.PricePerDay = pricing.CurrentPricePerDay;
            await _repository.SaveChangesAsync(cancellationToken);
        }

        var existingDocs = await _repository.GetVehicleDocumentsAsync(vehicle.Id, includeDeleted: false, cancellationToken);
        var currentRegistration = existingDocs.FirstOrDefault(d => d.IsCurrent && d.DocType == "Registration");

        if (!string.IsNullOrWhiteSpace(request.DocumentFileUrl))
        {
            if (currentRegistration is not null)
            {
                currentRegistration.IsCurrent = false;
            }
            var doc = new VehicleDocument
            {
                VehicleId = vehicle.Id,
                DocType = "Registration",
                FileUrl = ProtectDocument(_documentTickets?.Resolve(request.DocumentFileUrl) ?? request.DocumentFileUrl)!,
                IsCurrent = true
            };

            if (request.UseOcr)
            {
                await VerifyVehicleDocumentAsync(vehicle, brand.Name, model.Name, doc, cancellationToken);
            }
            else
            {
                doc.Verified = true;
                doc.VerificationStatus = VehicleDocumentVerificationStatus.Verified;
                doc.VerificationProvider = "ADMIN_MANUAL";
                doc.OcrConfidence = 1.0m;
                doc.OcrLicensePlate = ProtectDocument(request.LicensePlate);
                doc.OcrBrand = brand.Name;
                doc.OcrModel = model.Name;
                doc.OcrEngineNumber = ProtectDocument(request.EngineNumber);
                doc.OcrChassisNumber = ProtectDocument(request.ChassisNumber);
                doc.ProcessedAt = DateTime.UtcNow;
            }

            _repository.Add(doc);
            await _repository.SaveChangesAsync(cancellationToken);
        }

        var after = await VehicleAuditSnapshot.CaptureAsync(_repository, vehicle, requestedFeatureIds, cancellationToken);
        if (_auditLog is not null && !string.Equals(before, after, StringComparison.Ordinal))
            await _auditLog.LogAsync(_currentUser?.UserId, "System", "Vehicle.Update", "Vehicle", vehicle.Id,
                before, after, ct: cancellationToken);

        return (await GetVehicleResponseAsync(vehicle, cancellationToken), searchContentChanged);
    }

    private async Task<VehicleDetailResponse> GetVehicleResponseAsync(Vehicle vehicle, CancellationToken cancellationToken)
    {
        var brand = vehicle.Brand is not null && vehicle.Brand.Id == vehicle.BrandId
            ? vehicle.Brand
            : await _repository.GetVehicleBrandByIdAsync(vehicle.BrandId, cancellationToken);
        var model = vehicle.Model is not null && vehicle.Model.Id == vehicle.ModelId
            ? vehicle.Model
            : await _repository.GetVehicleModelByIdAsync(vehicle.ModelId, cancellationToken);
        var variant = vehicle.Variant is not null && vehicle.Variant.Id == vehicle.VariantId
            ? vehicle.Variant
            : vehicle.VariantId.HasValue
                ? await _repository.GetVehicleModelVariantByIdAsync(vehicle.VariantId.Value, cancellationToken)
                : null;
        var area = vehicle.Area is not null && vehicle.Area.Id == vehicle.AreaId
            ? vehicle.Area
            : vehicle.AreaId.HasValue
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
        var features = await _repository.GetVehicleFeatureResponsesAsync(vehicle.Id, null, cancellationToken);
        var surchargePolicies = await _repository.GetVehicleSurchargePolicyResponsesAsync(vehicle.Id, includeInactive: true, cancellationToken: cancellationToken);
        var documentEntities = await _repository.GetVehicleDocumentsAsync(vehicle.Id, includeDeleted: false, cancellationToken);
        var documents = documentEntities.Select(doc => new VehicleDocumentResponse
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
        }).ToList();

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
            AreaName = area is not null ? $"{area.Province} - {area.District}" : null,
            PricingRegionId = area?.PricingRegionId,
            PricingRegionCode = region?.Code,
            PricePerDay = vehicle.PricePerDay,
            DepositPercent = vehicle.DepositPercent,
            SecurityRequiresDeposit = vehicle.SecurityRequiresDeposit,
            SecurityDepositAmount = vehicle.SecurityDepositAmount,
            DeliveryFreeRadiusKm = vehicle.DeliveryFreeRadiusKm,
            DeliveryFeePerKm = vehicle.DeliveryFeePerKm,
            DeliveryMaxRadiusKm = vehicle.DeliveryMaxRadiusKm,

            PricingMode = pricing?.PricingMode,
            FixedPricePerDay = pricing?.FixedPricePerDay,
            AutoMinPrice = pricing?.AutoMinPrice,
            AutoMaxPrice = pricing?.AutoMaxPrice,
            CurrentPricePerDay = pricing?.CurrentPricePerDay,
            SuggestedBasePrice = suggestion?.BasePrice,
            SuggestedMinPrice = suggestion?.SuggestedMinPrice,
            SuggestedMaxPrice = suggestion?.SuggestedMaxPrice,
            Status = vehicle.Status,
            RejectionReason = vehicle.RejectionReason,
            FeaturedImage = images.FirstOrDefault(i => i.IsPrimary)?.ImageUrl,
            Images = images,
            Features = features,
            SurchargePolicies = surchargePolicies,
            Documents = documents,
            CreatedAt = vehicle.CreatedAt,
        };
    }

    private async Task VerifyVehicleDocumentAsync(
        Vehicle vehicle,
        string brandName,
        string modelName,
        VehicleDocument document,
        CancellationToken cancellationToken)
    {
        var request = new VehicleRegistrationVerificationRequest
        {
            ExpectedVehicleType = NormalizeVehicleType(vehicle.VehicleType),
            ExpectedLicensePlate = vehicle.LicensePlate,
            ExpectedBrand = brandName,
            ExpectedModel = modelName,
            FileUrl = ReadDocument(document.FileUrl)!
        };

        VehicleRegistrationVerificationResult result;
        try
        {
            result = await _vehicleRegistrationVerificationService.VerifyAsync(request, cancellationToken);
        }
        catch (Exception ex)
        {
            document.Verified = false;
            document.VerificationStatus = VehicleDocumentVerificationStatus.Failed;
            document.VerificationProvider = "AI_VERIFICATION";
            document.ProcessedAt = DateTime.UtcNow;
            document.DecisionReason = ex.Message;
            await _repository.SaveChangesAsync(cancellationToken);
            return;
        }

        document.VerificationProvider = "AI_VERIFICATION";
        document.ProcessedAt = DateTime.UtcNow;
        document.OcrLicensePlate = ProtectDocument(result.Extracted.LicensePlate);
        document.OcrBrand = result.Extracted.Brand;
        document.OcrModel = result.Extracted.Model;
        document.OcrEngineNumber = ProtectDocument(result.Extracted.EngineNumber);
        document.OcrChassisNumber = ProtectDocument(result.Extracted.ChassisNumber);
        document.OcrConfidence = result.OcrConfidence;
        document.DecisionReason = result.Message;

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
                break;
            default:
                document.Verified = false;
                document.VerificationStatus = VehicleDocumentVerificationStatus.Failed;
                break;
        }

        await _repository.SaveChangesAsync(cancellationToken);
    }

    private async Task ValidateFeaturesAsync(IEnumerable<int> featureIds, string vehicleType, CancellationToken cancellationToken)
    {
        var ids = featureIds.Distinct().ToList();
        if (ids.Count == 0) return;

        var normalizedVehicleType = NormalizeVehicleType(vehicleType);
        var count = await _repository.CountActiveVehicleFeaturesAsync(ids, normalizedVehicleType, cancellationToken);
        if (count != ids.Count)
            throw new AppException(ErrorCode.VEHICLE_FEATURE_NOT_FOUND);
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

    private static void ValidateDeposit(int depositPercent, bool securityRequiresDeposit, decimal securityDepositAmount)
    {
        if (depositPercent < 20 || depositPercent > 50)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Phần trăm tiền cọc phải từ 20 đến 50%."]);
        if (securityRequiresDeposit && securityDepositAmount <= 0)
            throw new AppException(ErrorCode.VALIDATION_ERROR, ["Số tiền thế chấp phải lớn hơn 0."]);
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

    private static bool SameText(string? left, string? right)
        => string.Equals(left?.Trim() ?? string.Empty, right?.Trim() ?? string.Empty, StringComparison.Ordinal);

    private static string NormalizeVehicleType(string value)
        => value.Equals("Motorcycle", StringComparison.OrdinalIgnoreCase) ? "Motorbike" : value;

    private static UpdateVehiclePricingRequest BuildPricingRequest(CreateAdminVehicleRequest request)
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

    private static UpdateVehiclePricingRequest BuildUpdatePricingRequest(UpdateAdminVehicleRequest request)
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
}
