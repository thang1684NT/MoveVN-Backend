using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Languages;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.PricingRules.DTOs;
using MoveVN.Application.Modules.Vehicles.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class VehicleCatalogRepository : IVehicleCatalogRepository
{
    private readonly AppDbContext _context;

    public VehicleCatalogRepository(AppDbContext context)
    {
        _context = context;
    }

    public IQueryable<VehicleBrand> VehicleBrands => _context.VehicleBrand.AsQueryable();
    public IQueryable<VehicleModel> VehicleModels => _context.VehicleModel.AsQueryable();
    public IQueryable<VehicleModelVariant> VehicleModelVariants => _context.VehicleModelVariant.AsQueryable();
    public IQueryable<DriverLicenseClass> DriverLicenseClasses => _context.DriverLicenseClasses.AsQueryable();
    public IQueryable<DriverLicenseClassCompatibility> DriverLicenseClassCompatibility => _context.DriverLicenseClassCompatibility.AsQueryable();
    public IQueryable<VehicleFeature> VehicleFeatures => _context.VehicleFeature.AsQueryable();
    public IQueryable<Vehicle> Vehicles => _context.Vehicles.AsQueryable();
    public IQueryable<VehicleImage> VehicleImages => _context.VehicleImages.AsQueryable();
    public IQueryable<VehicleFeatureMapping> VehicleFeatureMappings => _context.VehicleFeatureMapping.AsQueryable();
    public IQueryable<VehicleDocument> VehicleDocuments => _context.VehicleDocuments.AsQueryable();
    public IQueryable<Area> Areas => _context.Area.AsQueryable();
    public IQueryable<PricingRegion> PricingRegions => _context.PricingRegion.AsQueryable();
    public IQueryable<VehiclePricing> VehiclePricings => _context.VehiclePricing.AsQueryable();
    public IQueryable<VehicleSurchargePolicy> VehicleSurchargePolicies => _context.VehicleSurchargePolicies.AsQueryable();
    public IQueryable<VehicleModelPricing> VehicleModelPricings => _context.VehicleModelPricing.AsQueryable();
    public IQueryable<PricingRule> PricingRules => _context.PricingRules.AsQueryable();
    public IQueryable<PlatformFeeRule> PlatformFeeRules => _context.PlatformFeeRules.AsQueryable();
    public IQueryable<BlockedDate> BlockedDates => _context.BlockedDates.AsQueryable();
    public IQueryable<Booking> Bookings => _context.Bookings.AsQueryable();
    public IQueryable<CmsPage> CmsPages => _context.CmsPages.AsQueryable();
    public IQueryable<CmsAsset> CmsAssets => _context.CmsAssets.AsQueryable();
    public IQueryable<CmsPageTranslation> CmsPageTranslations => _context.CmsPageTranslations.AsQueryable();

    public IQueryable<OwnerProfile> OwnerProfiles => _context.OwnerProfiles.AsQueryable();

    public IQueryable<User> Users => _context.Users.AsQueryable();

    public Task<bool> OwnerExistsAsync(long ownerId, CancellationToken cancellationToken = default)
        => _context.OwnerProfiles.AnyAsync(op => op.UserId == ownerId, cancellationToken);

    public Task<VehicleBrand?> GetVehicleBrandByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleBrand.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<VehicleModel?> GetVehicleModelByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleModel.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<VehicleModelVariant?> GetVehicleModelVariantByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleModelVariant.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<DriverLicenseClass?> GetDriverLicenseClassByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.DriverLicenseClasses.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task<IReadOnlyCollection<string>> GetAllowedVehicleTypesForDriverLicenseClassesAsync(
        IReadOnlyCollection<string> licenseClassCodes,
        CancellationToken cancellationToken = default)
    {
        if (licenseClassCodes.Count == 0)
        {
            return [];
        }

        var candidateCodes = ExpandLicenseClassCodes(licenseClassCodes);
        var licenseClassIds = await _context.DriverLicenseClasses
            .Where(x => x.IsActive && candidateCodes.Contains(x.Code))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var vehicleTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var code in candidateCodes)
        {
            foreach (var vehicleType in InferVehicleTypesFromLicenseCode(code))
            {
                vehicleTypes.Add(vehicleType);
            }
        }

        if (licenseClassIds.Count == 0)
        {
            return vehicleTypes.Select(NormalizeVehicleType).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        var allowedRequiredLicenseIds = await _context.DriverLicenseClassCompatibility
            .Where(x => licenseClassIds.Contains(x.LicenseClassId))
            .Select(x => x.AllowedRequiredLicenseClassId)
            .Concat(licenseClassIds)
            .Distinct()
            .ToListAsync(cancellationToken);

        var dbVehicleTypes = await _context.VehicleModelVariant
            .Where(x => x.IsActive
                && x.RequiredLicenseClassId.HasValue
                && allowedRequiredLicenseIds.Contains(x.RequiredLicenseClassId.Value))
            .Select(x => x.VehicleType)
            .Distinct()
            .ToListAsync(cancellationToken);

        foreach (var vehicleType in dbVehicleTypes)
        {
            vehicleTypes.Add(NormalizeVehicleType(vehicleType));
        }

        return vehicleTypes.Select(NormalizeVehicleType).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public Task<VehicleFeature?> GetVehicleFeatureByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleFeature.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Area?> GetAreaByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.Area.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<PricingRegion?> GetPricingRegionByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.PricingRegion.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<VehiclePricing?> GetVehiclePricingByVehicleIdAsync(long vehicleId, CancellationToken cancellationToken = default)
        => _context.VehiclePricing.FirstOrDefaultAsync(x => x.VehicleId == vehicleId, cancellationToken);

    public Task<VehicleModelPricing?> GetVehicleModelPricingByIdAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleModelPricing.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<PricingRule?> GetPricingRuleByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.PricingRules.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<PlatformFeeRule?> GetPlatformFeeRuleByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.PlatformFeeRules.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<PlatformFeeRule?> GetActivePlatformFeeRuleAsync(long ownerId, DateTime effectiveAt, CancellationToken cancellationToken = default)
        => _context.PlatformFeeRules
            .Where(rule => rule.IsActive
                && (!rule.StartAt.HasValue || rule.StartAt <= effectiveAt)
                && (!rule.EndAt.HasValue || rule.EndAt >= effectiveAt)
                && ((rule.TargetType == "Owner" && rule.TargetId == ownerId)
                    || rule.TargetType == "All"
                    || rule.TargetType == "Global"))
            .OrderBy(rule => rule.TargetType == "Owner" && rule.TargetId == ownerId ? 0 : 1)
            .ThenBy(rule => rule.Priority)
            .ThenBy(rule => rule.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.Vehicles.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public Task<Vehicle?> GetVehicleWithDetailsByIdAsync(long id, CancellationToken cancellationToken = default)
        => _context.Vehicles
            .Include(v => v.Brand)
            .Include(v => v.Model)
            .Include(v => v.Variant)
            .Include(v => v.Area)
                .ThenInclude(a => a.PricingRegion)
            .Include(v => v.Pricing)
            .Include(v => v.Owner)
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == id, cancellationToken);

    public Task<List<Vehicle>> GetVehiclesWithDetailsByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken = default)
        => _context.Vehicles
            .Where(v => ids.Contains(v.Id))
            .Include(v => v.Brand)
            .Include(v => v.Model)
            .Include(v => v.Variant)
            .Include(v => v.Area)
                .ThenInclude(a => a.PricingRegion)
            .Include(v => v.Pricing)
            .Include(v => v.Owner)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    public async Task<Dictionary<long, List<DateTime>>> GetBookingEndDatesByVehicleIdsAsync(IEnumerable<long> ids, DateTime lastDayEnd, CancellationToken cancellationToken = default)
    {
        var rows = await _context.Bookings.AsNoTracking()
            .Where(b => ids.Contains(b.VehicleId)
                && b.Status != "Cancelled" && b.Status != "Rejected"
                && b.EndDate <= lastDayEnd)
            .Select(b => new { b.VehicleId, b.EndDate })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.VehicleId)
            .ToDictionary(g => g.Key, g => g.Select(r => r.EndDate).ToList());
    }

    public Task<Vehicle?> GetVehicleByIdAndOwnerIdAsync(long id, long ownerId, CancellationToken cancellationToken = default)
        => _context.Vehicles.FirstOrDefaultAsync(x => x.Id == id && x.OwnerId == ownerId, cancellationToken);

    public Task<bool> VehicleBrandExistsAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleBrand.AnyAsync(x => x.Id == id, cancellationToken);

    public Task<bool> VehicleModelExistsAsync(int id, CancellationToken cancellationToken = default)
        => _context.VehicleModel.AnyAsync(x => x.Id == id, cancellationToken);

    public Task<bool> PricingRegionExistsAsync(int id, CancellationToken cancellationToken = default)
        => _context.PricingRegion.AnyAsync(x => x.Id == id, cancellationToken);

    public Task<VehicleModelPricing?> GetActiveVehicleModelPricingByModelIdAsync(int modelId, CancellationToken cancellationToken = default)
        => _context.VehicleModelPricing.FirstOrDefaultAsync(x => x.ModelId == modelId && x.IsActive, cancellationToken);

    public async Task<List<PricingRule>> GetActivePricingRulesForVehicleAsync(Vehicle vehicle, int? pricingRegionId, DateOnly date, CancellationToken cancellationToken = default)
        => await _context.PricingRules
            .Where(x => x.IsActive
                && (!x.StartDate.HasValue || x.StartDate <= date)
                && (!x.EndDate.HasValue || x.EndDate >= date)
                && (x.BrandId == null || x.BrandId == vehicle.BrandId)
                && (x.ModelId == null || x.ModelId == vehicle.ModelId)
                && (x.PricingRegionId == null || x.PricingRegionId == pricingRegionId))
            .OrderBy(x => x.Priority)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

    public async Task<List<AffectedAutoVehiclePricing>> GetAffectedAutoVehiclePricingsAsync(IReadOnlyCollection<PricingRuleScope> scopes, CancellationToken cancellationToken = default)
    {
        var affected = await (
            from pricing in _context.VehiclePricing
            join vehicle in _context.Vehicles on pricing.VehicleId equals vehicle.Id
            join area in _context.Area on vehicle.AreaId equals area.Id into areaJoin
            from area in areaJoin.DefaultIfEmpty()
            where pricing.PricingMode == "Auto"
                && pricing.AutoMinPrice.HasValue
                && pricing.AutoMaxPrice.HasValue
            select new AffectedAutoVehiclePricing(pricing, vehicle, area != null ? (int?)area.PricingRegionId : null))
            .ToListAsync(cancellationToken);

        return affected
            .Where(x => scopes.Any(scope =>
                (!scope.BrandId.HasValue || x.Vehicle.BrandId == scope.BrandId.Value)
                && (!scope.ModelId.HasValue || x.Vehicle.ModelId == scope.ModelId.Value)
                && (!scope.PricingRegionId.HasValue || x.PricingRegionId == scope.PricingRegionId.Value)))
            .GroupBy(x => x.Pricing.VehicleId)
            .Select(x => x.First())
            .ToList();
    }

    public async Task<PagedResult<PricingRuleResponse>> GetPricingRulesAsync(string? keyword, int? brandId, int? modelId, int? pricingRegionId, string? ruleType, bool? isActive, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = _context.PricingRules.AsQueryable();
        if (brandId.HasValue) query = query.Where(x => x.BrandId == brandId.Value);
        if (modelId.HasValue) query = query.Where(x => x.ModelId == modelId.Value);
        if (pricingRegionId.HasValue) query = query.Where(x => x.PricingRegionId == pricingRegionId.Value);
        if (!string.IsNullOrWhiteSpace(ruleType)) query = query.Where(x => x.RuleType == ruleType);
        if (isActive.HasValue) query = query.Where(x => x.IsActive == isActive.Value);
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToLower();
            query = query.Where(x => x.Name.ToLower().Contains(kw));
        }

        query = query.OrderBy(x => x.Priority).ThenBy(x => x.Id);
        var totalCount = await query.CountAsync(cancellationToken);
        var items = await ProjectPricingRules(query).Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(cancellationToken);
        return new PagedResult<PricingRuleResponse> { Items = items, TotalCount = totalCount, Page = page, PageSize = pageSize };
    }

    public Task<PricingRuleResponse?> GetPricingRuleResponseByIdAsync(long id, CancellationToken cancellationToken = default)
        => ProjectPricingRules(_context.PricingRules.Where(x => x.Id == id)).FirstOrDefaultAsync(cancellationToken);

    public async Task<PagedResult<VehicleListItemResponse>> GetOwnerVehiclesAsync(long ownerId, string? type, string? keyword, string? sortBy, int page, int pageSize, int? brandId, int? modelId, string? status, string? fuelType, string? seatCount, string? transmission, string? bodyType, string? bikeType, string? engineCapacity, CancellationToken cancellationToken = default)
    {
        var query = _context.Vehicles.Where(v => v.OwnerId == ownerId);
        if (!string.IsNullOrWhiteSpace(type)) query = query.Where(v => v.VehicleType == type);
        if (brandId.HasValue) query = query.Where(v => v.BrandId == brandId.Value);
        if (modelId.HasValue) query = query.Where(v => v.ModelId == modelId.Value);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(v => v.Status == status);
        if (!string.IsNullOrWhiteSpace(fuelType)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.FuelType == fuelType));
        if (!string.IsNullOrWhiteSpace(seatCount) && byte.TryParse(seatCount, out var seatVal)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.SeatCount == seatVal));
        if (!string.IsNullOrWhiteSpace(transmission)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.Transmission == transmission));
        if (!string.IsNullOrWhiteSpace(bodyType)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.BodyType == bodyType));
        if (!string.IsNullOrWhiteSpace(bikeType)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.BikeType == bikeType));
        if (!string.IsNullOrWhiteSpace(engineCapacity)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.EngineCapacity == engineCapacity));
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToLower();
            query = query.Where(v => v.LicensePlate.ToLower().Contains(kw)
                || v.Description != null && v.Description.ToLower().Contains(kw));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        query = sortBy switch
        {
            "price_asc" => query.OrderBy(v => v.PricePerDay),
            "price_desc" => query.OrderByDescending(v => v.PricePerDay),
            _ => query.OrderByDescending(v => v.CreatedAt)
        };

        var items = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(v => new VehicleListItemResponse
            {
                Id = v.Id,
                BrandName = _context.VehicleBrand.Where(b => b.Id == v.BrandId).Select(b => b.Name).FirstOrDefault() ?? "",
                ModelName = _context.VehicleModel.Where(m => m.Id == v.ModelId).Select(m => m.Name).FirstOrDefault() ?? "",
                VariantName = v.VariantId != null ? _context.VehicleModelVariant.Where(var => var.Id == v.VariantId).Select(var => var.Name).FirstOrDefault() : null,
                Transmission = v.Variant != null ? v.Variant.Transmission : null,
                FuelType = v.Variant != null ? v.Variant.FuelType : null,
                SeatCount = v.Variant != null ? v.Variant.SeatCount : null,
                BikeType = v.Variant != null ? v.Variant.BikeType : null,
                VehicleType = v.VehicleType,
                Year = v.Year,
                LicensePlate = v.LicensePlate,
                PricePerDay = v.PricePerDay,
                DepositPercent = v.DepositPercent,
                SecurityRequiresDeposit = v.SecurityRequiresDeposit,
                SecurityDepositAmount = v.SecurityDepositAmount,
                AreaName = v.AreaId.HasValue ? _context.Area.Where(a => a.Id == v.AreaId.Value).Select(a => a.Province + " - " + a.District).FirstOrDefault() : null,
                PricingMode = _context.VehiclePricing.Where(p => p.VehicleId == v.Id).Select(p => p.PricingMode).FirstOrDefault(),
                FixedPricePerDay = _context.VehiclePricing.Where(p => p.VehicleId == v.Id).Select(p => p.FixedPricePerDay).FirstOrDefault(),
                AutoMinPrice = _context.VehiclePricing.Where(p => p.VehicleId == v.Id).Select(p => p.AutoMinPrice).FirstOrDefault(),
                AutoMaxPrice = _context.VehiclePricing.Where(p => p.VehicleId == v.Id).Select(p => p.AutoMaxPrice).FirstOrDefault(),
                CurrentPricePerDay = _context.VehiclePricing.Where(p => p.VehicleId == v.Id).Select(p => (decimal?)p.CurrentPricePerDay).FirstOrDefault(),
                Status = v.Status,
                IsModerationHeld = v.ModerationHoldReportId.HasValue,
                FeaturedImage = _context.VehicleImages.Where(img => img.VehicleId == v.Id && img.IsPrimary).Select(img => img.ImageUrl).FirstOrDefault(),
                CreatedAt = v.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<VehicleListItemResponse> { Items = items, TotalCount = totalCount, Page = page, PageSize = pageSize };
    }

    public Task<List<VehicleImageResponse>> GetVehicleImageResponsesAsync(long vehicleId, CancellationToken cancellationToken = default)
        => _context.VehicleImages.AsNoTracking().Where(img => img.VehicleId == vehicleId).OrderBy(img => img.SortOrder)
            .Select(img => new VehicleImageResponse { Id = img.Id, ImageUrl = img.ImageUrl, IsPrimary = img.IsPrimary, SortOrder = img.SortOrder })
            .ToListAsync(cancellationToken);

    public Task<List<VehicleFeatureResponse>> GetVehicleFeatureResponsesAsync(long vehicleId, string? lang = null, CancellationToken cancellationToken = default)
    {
        var isEnglish = LanguageResolver.Normalize(lang) == "en";
        return _context.VehicleFeatureMapping.AsNoTracking()
            .Where(fm => fm.VehicleId == vehicleId)
            .Select(fm => new VehicleFeatureResponse
            {
                Id = fm.Feature!.Id,
                Name = isEnglish && fm.Feature.NameEn != null ? fm.Feature.NameEn : fm.Feature.Name
            })
            .ToListAsync(cancellationToken);
    }

    public Task<List<VehicleSurchargePolicy>> GetVehicleSurchargePoliciesAsync(long vehicleId, bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        var query = _context.VehicleSurchargePolicies.Where(policy => policy.VehicleId == vehicleId);
        if (!includeInactive)
        {
            query = query.Where(policy => policy.IsActive);
        }

        return query.OrderBy(policy => policy.Id).ToListAsync(cancellationToken);
    }

    public async Task<List<VehicleSurchargePolicyResponse>> GetVehicleSurchargePolicyResponsesAsync(long vehicleId, bool includeInactive = true, CancellationToken cancellationToken = default)
    {
        var query = _context.VehicleSurchargePolicies.AsNoTracking().Where(policy => policy.VehicleId == vehicleId);
        if (!includeInactive)
        {
            query = query.Where(policy => policy.IsActive);
        }

        // Map in-memory: tránh lỗi dịch Math.Round/decimal sang SQL (Npgsql),
        // vốn làm API chi tiết xe 500 sau khi đổi phút -> giờ.
        var policies = await query
            .OrderBy(policy => policy.Id)
            .ToListAsync(cancellationToken);

        return policies.Select(policy => new VehicleSurchargePolicyResponse
        {
            Id = policy.Id,
            VehicleId = policy.VehicleId,
            FeeType = policy.FeeType,
            Name = policy.Name,
            Description = policy.Description,
            CalculationMethod = policy.CalculationMethod,
            UnitPrice = policy.UnitPrice,
            IncludedKm = policy.IncludedKm,
            AllowanceScope = policy.AllowanceScope,
            LateGraceHours = policy.LateGraceHours,
            LateDayThresholdHours = policy.LateDayThresholdHours,
            LateGraceMinutes = policy.LateGraceHours.HasValue ? (int?)Math.Round(policy.LateGraceHours.Value * 60) : null,
            LateDayThresholdMinutes = policy.LateDayThresholdHours.HasValue ? (int?)Math.Round(policy.LateDayThresholdHours.Value * 60) : null,
            LateDailyRate = policy.LateDailyRate,
            MaxAmount = policy.MaxAmount,
            IsActive = policy.IsActive,
            CreatedAt = policy.CreatedAt,
            UpdatedAt = policy.UpdatedAt,
        }).ToList();
    }

    public Task<List<VehicleDocument>> GetVehicleDocumentsAsync(long vehicleId, bool includeDeleted = false, CancellationToken cancellationToken = default)
        => _context.VehicleDocuments
            .Where(doc => doc.VehicleId == vehicleId && (includeDeleted || doc.DeletedAt == null))
            .OrderByDescending(doc => doc.IsCurrent)
            .ThenByDescending(doc => doc.CreatedAt)
            .ToListAsync(cancellationToken);

    public Task<List<VehicleDocument>> GetCurrentVehicleDocumentsAsync(long vehicleId, CancellationToken cancellationToken = default)
        => _context.VehicleDocuments.Where(doc => doc.VehicleId == vehicleId && doc.IsCurrent).ToListAsync(cancellationToken);

    public Task<List<VehicleFeatureMapping>> GetVehicleFeatureMappingsAsync(long vehicleId, CancellationToken cancellationToken = default)
        => _context.VehicleFeatureMapping.Where(fm => fm.VehicleId == vehicleId).ToListAsync(cancellationToken);

    public Task<List<VehicleDocument>> GetReplacedVehicleDocumentsForCleanupAsync(long vehicleId, long currentDocumentId, CancellationToken cancellationToken = default)
        => _context.VehicleDocuments
            .Where(doc => doc.VehicleId == vehicleId
                && doc.Id != currentDocumentId
                && doc.DeletedAt == null
                && doc.FilePublicId != null
                && (doc.VerificationStatus == VehicleDocumentVerificationStatus.Rejected
                    || doc.VerificationStatus == VehicleDocumentVerificationStatus.NeedMoreInfo
                    || doc.VerificationStatus == VehicleDocumentVerificationStatus.Failed))
            .ToListAsync(cancellationToken);

    public Task<int> CountActiveVehicleFeaturesAsync(IReadOnlyCollection<int> ids, string normalizedVehicleType, CancellationToken cancellationToken = default)
    {
        var query = _context.VehicleFeature.Where(f => ids.Contains(f.Id) && f.IsActive);
        query = normalizedVehicleType == "Motorbike"
            ? query.Where(f => f.VehicleType == "Motorbike" || f.VehicleType == "Motorcycle")
            : query.Where(f => f.VehicleType == normalizedVehicleType);
        return query.CountAsync(cancellationToken);
    }

    public async Task<PagedResult<VehicleModerationListItem>> GetModerationVehiclesAsync(IReadOnlyCollection<string>? statuses, IReadOnlyCollection<VehicleDocumentVerificationStatus>? documentStatuses, string? keyword, string? vehicleType, int? brandId, int? modelId, string? fuelType, string? seatCount, string? transmission, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var query = _context.Vehicles.AsQueryable();
        if (statuses is { Count: > 0 }) query = query.Where(vehicle => statuses.Contains(vehicle.Status));
        if (!string.IsNullOrWhiteSpace(vehicleType)) query = query.Where(vehicle => vehicle.VehicleType == vehicleType);
        if (brandId.HasValue) query = query.Where(vehicle => vehicle.BrandId == brandId.Value);
        if (modelId.HasValue) query = query.Where(vehicle => vehicle.ModelId == modelId.Value);
        if (!string.IsNullOrWhiteSpace(fuelType)) query = query.Where(vehicle => vehicle.VariantId != null && _context.VehicleModelVariant.Any(variant => variant.Id == vehicle.VariantId && variant.FuelType == fuelType));
        if (!string.IsNullOrWhiteSpace(seatCount) && byte.TryParse(seatCount, out var seatValue)) query = query.Where(vehicle => vehicle.VariantId != null && _context.VehicleModelVariant.Any(variant => variant.Id == vehicle.VariantId && variant.SeatCount == seatValue));
        if (!string.IsNullOrWhiteSpace(transmission)) query = query.Where(vehicle => vehicle.VariantId != null && _context.VehicleModelVariant.Any(variant => variant.Id == vehicle.VariantId && variant.Transmission == transmission));
        if (documentStatuses is { Count: > 0 })
        {
            query = query.Where(vehicle => _context.VehicleDocuments.Any(doc =>
                doc.VehicleId == vehicle.Id && doc.IsCurrent && documentStatuses.Contains(doc.VerificationStatus)));
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToLower();
            query = query.Where(vehicle => vehicle.LicensePlate.ToLower().Contains(kw)
                || vehicle.Description != null && vehicle.Description.ToLower().Contains(kw));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query.OrderByDescending(vehicle => vehicle.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(vehicle => new VehicleModerationListItem
            {
                Id = vehicle.Id,
                OwnerId = vehicle.OwnerId,
                BrandName = _context.VehicleBrand.Where(brand => brand.Id == vehicle.BrandId).Select(brand => brand.Name).FirstOrDefault() ?? "",
                ModelName = _context.VehicleModel.Where(model => model.Id == vehicle.ModelId).Select(model => model.Name).FirstOrDefault() ?? "",
                VehicleType = vehicle.VehicleType,
                Year = vehicle.Year,
                LicensePlate = vehicle.LicensePlate,
                PricePerDay = vehicle.PricePerDay,
                Status = vehicle.Status,
                DocumentStatus = _context.VehicleDocuments.Where(doc => doc.VehicleId == vehicle.Id && doc.IsCurrent).Select(doc => doc.VerificationStatus.ToString()).FirstOrDefault(),
                DocumentVerified = _context.VehicleDocuments.Where(doc => doc.VehicleId == vehicle.Id && doc.IsCurrent).Select(doc => doc.Verified).FirstOrDefault(),
                PrimaryImageUrl = _context.VehicleImages.Where(img => img.VehicleId == vehicle.Id).OrderByDescending(img => img.IsPrimary).ThenBy(img => img.SortOrder).Select(img => img.ImageUrl).FirstOrDefault(),
                CreatedAt = vehicle.CreatedAt
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<VehicleModerationListItem> { Items = items, TotalCount = totalCount, Page = page, PageSize = pageSize };
    }

    public Task<bool> HasVerifiedCurrentDocumentAsync(long vehicleId, CancellationToken cancellationToken = default)
        => _context.VehicleDocuments.AnyAsync(doc => doc.VehicleId == vehicleId && doc.IsCurrent && doc.Verified && doc.VerificationStatus == VehicleDocumentVerificationStatus.Verified, cancellationToken);

    public Task<VehicleDocument?> GetVehicleDocumentAsync(long vehicleId, long documentId, CancellationToken cancellationToken = default)
        => _context.VehicleDocuments.FirstOrDefaultAsync(doc => doc.Id == documentId && doc.VehicleId == vehicleId, cancellationToken);

    public async Task<PagedResult<VehicleListItemResponse>> GetAvailableVehiclesAsync(
        string? type,
        string? keyword,
        string? sortBy,
        int page,
        int pageSize,
        int? brandId,
        int? modelId,
        string? fuelType,
        string? seatCount,
        string? transmission,
        string? bodyType,
        string? bikeType,
        string? engineCapacity,
        decimal? priceFrom,
        decimal? priceTo,
        string? featureIds,
        DateTime? searchStartDate = null,
        DateTime? searchEndDate = null,
        string? brandIds = null,
        string? transmissions = null,
        string? fuelTypes = null,
        string? bodyTypes = null,
        string? bikeTypes = null,
        int? areaId = null,
        string? province = null,
        string? district = null,
        double? customerLatitude = null,
        double? customerLongitude = null,
        double? radiusKm = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Vehicles.Where(v => v.Status == VehicleStatus.Approved && v.ModerationHoldReportId == null);
        if (!string.IsNullOrWhiteSpace(type)) query = query.Where(v => v.VehicleType == type);
        if (!string.IsNullOrWhiteSpace(brandIds))
        {
            var ids = brandIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(id => int.TryParse(id, out var parsed) ? parsed : (int?)null)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToList();
            if (ids.Count > 0) query = query.Where(v => ids.Contains(v.BrandId));
        }
        else if (brandId.HasValue) query = query.Where(v => v.BrandId == brandId.Value);
        if (modelId.HasValue) query = query.Where(v => v.ModelId == modelId.Value);
        if (areaId.HasValue) query = query.Where(v => v.AreaId == areaId.Value);
        if (!string.IsNullOrWhiteSpace(province) || !string.IsNullOrWhiteSpace(district))
        {
            var provinceKey = LocationText.Normalize(province);
            var districtKey = LocationText.Normalize(district);
            // Resolve against the real catalog so Da Nang / Đà Nẵng / Thành phố
            // Đà Nẵng select the same IDs. No model-generated administrative names.
            var areas = await _context.Area.AsNoTracking()
                .Select(a => new { a.Id, a.Province, a.District }).ToListAsync(cancellationToken);
            var areaIds = areas.Where(a => LocationText.Matches(a.Province, provinceKey)
                && LocationText.Matches(a.District, districtKey)).Select(a => a.Id).ToArray();
            query = query.Where(v => v.AreaId.HasValue && areaIds.Contains(v.AreaId.Value));
        }
        if (!string.IsNullOrWhiteSpace(fuelType))
        {
            var fuelList = fuelType.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && fuelList.Contains(var.FuelType)));
        }
        if (!string.IsNullOrWhiteSpace(seatCount) && byte.TryParse(seatCount, out var seatVal)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.SeatCount == seatVal));
        if (seatCount?.StartsWith(">=", StringComparison.Ordinal) == true && byte.TryParse(seatCount[2..], out var minimumSeats))
            query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(variant => variant.Id == v.VariantId && variant.SeatCount >= minimumSeats));
        if (!string.IsNullOrWhiteSpace(transmission))
        {
            var transList = transmission.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && transList.Contains(var.Transmission)));
        }
        if (!string.IsNullOrWhiteSpace(bodyType))
        {
            var bodyList = bodyType.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && bodyList.Contains(var.BodyType)));
        }
        if (!string.IsNullOrWhiteSpace(bikeType))
        {
            var bikeList = bikeType.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && bikeList.Contains(var.BikeType)));
        }
        if (!string.IsNullOrWhiteSpace(engineCapacity)) query = query.Where(v => v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.EngineCapacity == engineCapacity));
        if (priceFrom.HasValue) query = query.Where(v => v.PricePerDay >= priceFrom.Value);
        if (priceTo.HasValue) query = query.Where(v => v.PricePerDay <= priceTo.Value);
        if (!string.IsNullOrWhiteSpace(featureIds))
        {
            var ids = featureIds.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(id => int.TryParse(id, out var parsed) ? parsed : (int?)null)
                .Where(id => id.HasValue)
                .Select(id => id!.Value)
                .ToList();
            if (ids.Count > 0)
            {
                query = query.Where(v => _context.VehicleFeatureMapping
                    .Where(fm => fm.VehicleId == v.Id && ids.Contains(fm.FeatureId))
                    .Select(fm => fm.FeatureId)
                    .Distinct()
                    .Count() == ids.Count);
            }
        }
        if (searchStartDate.HasValue && searchEndDate.HasValue)
        {
            var unavailable = VehicleAvailabilityQuery.UnavailableVehicleIds(_context, searchStartDate.Value, searchEndDate.Value);
            query = query.Where(v => !unavailable.Contains(v.Id));
        }
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.Trim().ToLower();
            // Model identifiers are commonly typed without spaces: VF9, VF 9,
            // VF-9. Normalize catalog names only; keep all publication, location,
            // availability and price restrictions in the surrounding query.
            var modelKey = string.Concat(kw.Where(char.IsLetterOrDigit));
            query = query.Where(v => v.LicensePlate.ToLower().Contains(kw)
                || (v.Description != null && v.Description.ToLower().Contains(kw))
                || v.Address.ToLower().Contains(kw)
                || _context.VehicleBrand.Any(b => b.Id == v.BrandId && b.Name.ToLower().Contains(kw))
                || _context.VehicleModel.Any(m => m.Id == v.ModelId && m.Name.ToLower().Contains(kw))
                || _context.VehicleBrand.Any(b => b.Id == v.BrandId && _context.VehicleModel.Any(m =>
                    m.Id == v.ModelId && (b.Name + " " + m.Name).ToLower().Contains(kw)))
                || (v.VariantId != null && _context.VehicleModelVariant.Any(var => var.Id == v.VariantId && var.Name.ToLower().Contains(kw)))
                || (v.AreaId.HasValue && _context.Area.Any(a => a.Id == v.AreaId.Value && (a.Province.ToLower().Contains(kw) || a.District.ToLower().Contains(kw))))
                || (modelKey.Length >= 2 && _context.VehicleModel.Any(m => m.Id == v.ModelId
                    && m.Name.ToLower().Replace(" ", "").Replace("-", "").Contains(modelKey)))
                || (modelKey.Length >= 2 && _context.VehicleBrand.Any(b => b.Id == v.BrandId
                    && _context.VehicleModel.Any(m => m.Id == v.ModelId
                        && (b.Name + m.Name).ToLower().Replace(" ", "").Replace("-", "").Contains(modelKey)))));
        }

        if (customerLatitude.HasValue && customerLongitude.HasValue)
        {
            const double earthRadiusKm = 6371.0088d;
            var latitude = customerLatitude.Value;
            var longitude = customerLongitude.Value;
            var latitudeRadians = latitude * Math.PI / 180d;
            var longitudeRadians = longitude * Math.PI / 180d;
            var maxDistanceKm = radiusKm;

            if (maxDistanceKm.HasValue)
            {
                var latitudeDelta = maxDistanceKm.Value / 111.32d;
                var latitudeCosine = Math.Cos(latitudeRadians);
                var longitudeDelta = Math.Abs(latitudeCosine) < 0.000001d
                    ? 180d
                    : maxDistanceKm.Value / (111.32d * latitudeCosine);

                query = query.Where(v => v.Latitude.HasValue
                    && v.Longitude.HasValue
                    && (double)v.Latitude.Value >= latitude - latitudeDelta
                    && (double)v.Latitude.Value <= latitude + latitudeDelta
                    && (double)v.Longitude.Value >= longitude - longitudeDelta
                    && (double)v.Longitude.Value <= longitude + longitudeDelta);
            }
            else
            {
                query = query.Where(v => v.Latitude.HasValue && v.Longitude.HasValue);
            }

            var vehiclesWithDistance = query.Select(v => new
            {
                Vehicle = v,
                DistanceKm = 2d * earthRadiusKm * Math.Asin(Math.Sqrt(
                    Math.Pow(Math.Sin((((double)v.Latitude!.Value * Math.PI / 180d) - latitudeRadians) / 2d), 2d)
                    + Math.Cos(latitudeRadians)
                    * Math.Cos((double)v.Latitude.Value * Math.PI / 180d)
                    * Math.Pow(Math.Sin((((double)v.Longitude!.Value * Math.PI / 180d) - longitudeRadians) / 2d), 2d)))
            });

            if (maxDistanceKm.HasValue)
            {
                vehiclesWithDistance = vehiclesWithDistance.Where(v => v.DistanceKm <= maxDistanceKm.Value);
            }

            var locatedTotalCount = await vehiclesWithDistance.CountAsync(cancellationToken);
            var orderedLocatedQuery = sortBy switch
            {
                "price_asc" => vehiclesWithDistance.OrderBy(v => v.Vehicle.PricePerDay),
                "price_desc" => vehiclesWithDistance.OrderByDescending(v => v.Vehicle.PricePerDay),
                "rating_desc" => vehiclesWithDistance.OrderByDescending(v => _context.Reviews
                    .Where(r => r.VehicleId == v.Vehicle.Id && r.IsPublic)
                    .Average(r => (decimal?)r.Rating) ?? 0m),
                "distance_asc" => vehiclesWithDistance.OrderBy(v => v.DistanceKm),
                _ => vehiclesWithDistance.OrderByDescending(v => v.Vehicle.CreatedAt)
            };

            var locatedItems = await orderedLocatedQuery.Skip((page - 1) * pageSize).Take(pageSize)
                .Select(v => new VehicleListItemResponse
                {
                    Id = v.Vehicle.Id,
                    BrandName = _context.VehicleBrand.Where(b => b.Id == v.Vehicle.BrandId).Select(b => b.Name).FirstOrDefault() ?? "",
                    ModelName = _context.VehicleModel.Where(m => m.Id == v.Vehicle.ModelId).Select(m => m.Name).FirstOrDefault() ?? "",
                    VariantName = v.Vehicle.VariantId != null ? _context.VehicleModelVariant.Where(var => var.Id == v.Vehicle.VariantId).Select(var => var.Name).FirstOrDefault() : null,
                    Transmission = v.Vehicle.Variant != null ? v.Vehicle.Variant.Transmission : null,
                    FuelType = v.Vehicle.Variant != null ? v.Vehicle.Variant.FuelType : null,
                    SeatCount = v.Vehicle.Variant != null ? v.Vehicle.Variant.SeatCount : null,
                    BikeType = v.Vehicle.Variant != null ? v.Vehicle.Variant.BikeType : null,
                    VehicleType = v.Vehicle.VehicleType,
                    Year = v.Vehicle.Year,
                    LicensePlate = v.Vehicle.LicensePlate,
                    PricePerDay = v.Vehicle.PricePerDay,
                    DepositPercent = v.Vehicle.DepositPercent,
                    SecurityRequiresDeposit = v.Vehicle.SecurityRequiresDeposit,
                    SecurityDepositAmount = v.Vehicle.SecurityDepositAmount,
                    AreaName = v.Vehicle.AreaId.HasValue ? _context.Area.Where(a => a.Id == v.Vehicle.AreaId.Value).Select(a => a.Province + " - " + a.District).FirstOrDefault() : null,
                    PricingMode = _context.VehiclePricing.Where(p => p.VehicleId == v.Vehicle.Id).Select(p => p.PricingMode).FirstOrDefault(),
                    Status = v.Vehicle.Status,
                    FeaturedImage = _context.VehicleImages.Where(img => img.VehicleId == v.Vehicle.Id && img.IsPrimary).Select(img => img.ImageUrl).FirstOrDefault(),
                    AverageRating = _context.Reviews.Where(r => r.VehicleId == v.Vehicle.Id && r.IsPublic).Select(r => (double?)r.Rating).Average() ?? 0,
                    ReviewCount = _context.Reviews.Count(r => r.VehicleId == v.Vehicle.Id && r.IsPublic),
                    DistanceKm = v.DistanceKm,
                    Latitude = v.Vehicle.Latitude,
                    Longitude = v.Vehicle.Longitude,
                    CreatedAt = v.Vehicle.CreatedAt,
                    NextAvailableDate = _context.BlockedDates
                        .Where(bd => bd.VehicleId == v.Vehicle.Id && bd.EndDate >= DateOnly.FromDateTime(DateTime.UtcNow))
                        .OrderBy(bd => bd.EndDate)
                        .Select(bd => (DateOnly?)bd.EndDate.AddDays(1))
                        .FirstOrDefault()
                        ?? _context.Bookings
                            .Where(b => b.VehicleId == v.Vehicle.Id && b.EndDate > DateTime.UtcNow
                                && b.Status != "Cancelled" && b.Status != "Rejected")
                            .OrderBy(b => b.EndDate)
                            .Select(b => (DateOnly?)DateOnly.FromDateTime(b.EndDate).AddDays(1))
                            .FirstOrDefault()
                })
                .ToListAsync(cancellationToken);

            return new PagedResult<VehicleListItemResponse>
            {
                Items = locatedItems,
                TotalCount = locatedTotalCount,
                Page = page,
                PageSize = pageSize,
            };
        }

        var totalCount = await query.CountAsync(cancellationToken);
        query = sortBy switch
        {
            "price_asc" => query.OrderBy(v => v.PricePerDay),
            "price_desc" => query.OrderByDescending(v => v.PricePerDay),
            "rating_desc" => query.OrderByDescending(v => _context.Reviews
                .Where(r => r.VehicleId == v.Id && r.IsPublic)
                .Average(r => (decimal?)r.Rating) ?? 0m),
            _ => query.OrderByDescending(v => v.CreatedAt)
        };

        var items = await query.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(v => new VehicleListItemResponse
            {
                Id = v.Id,
                BrandName = _context.VehicleBrand.Where(b => b.Id == v.BrandId).Select(b => b.Name).FirstOrDefault() ?? "",
                ModelName = _context.VehicleModel.Where(m => m.Id == v.ModelId).Select(m => m.Name).FirstOrDefault() ?? "",
                VariantName = v.VariantId != null ? _context.VehicleModelVariant.Where(var => var.Id == v.VariantId).Select(var => var.Name).FirstOrDefault() : null,
                Transmission = v.Variant != null ? v.Variant.Transmission : null,
                FuelType = v.Variant != null ? v.Variant.FuelType : null,
                SeatCount = v.Variant != null ? v.Variant.SeatCount : null,
                BikeType = v.Variant != null ? v.Variant.BikeType : null,
                VehicleType = v.VehicleType,
                Year = v.Year,
                LicensePlate = v.LicensePlate,
                PricePerDay = v.PricePerDay,
                Latitude = v.Latitude,
                Longitude = v.Longitude,
                DepositPercent = v.DepositPercent,
                SecurityRequiresDeposit = v.SecurityRequiresDeposit,
                SecurityDepositAmount = v.SecurityDepositAmount,
                AreaName = v.AreaId.HasValue ? _context.Area.Where(a => a.Id == v.AreaId.Value).Select(a => a.Province + " - " + a.District).FirstOrDefault() : null,
                PricingMode = _context.VehiclePricing.Where(p => p.VehicleId == v.Id).Select(p => p.PricingMode).FirstOrDefault(),
                Status = v.Status,
                IsModerationHeld = v.ModerationHoldReportId.HasValue,
                FeaturedImage = _context.VehicleImages.Where(img => img.VehicleId == v.Id && img.IsPrimary).Select(img => img.ImageUrl).FirstOrDefault(),
                AverageRating = _context.Reviews.Where(r => r.VehicleId == v.Id && r.IsPublic).Select(r => (double?)r.Rating).Average() ?? 0,
                ReviewCount = _context.Reviews.Count(r => r.VehicleId == v.Id && r.IsPublic),
                CreatedAt = v.CreatedAt,
                NextAvailableDate = _context.BlockedDates
                    .Where(bd => bd.VehicleId == v.Id && bd.EndDate >= DateOnly.FromDateTime(DateTime.UtcNow))
                    .OrderBy(bd => bd.EndDate)
                    .Select(bd => (DateOnly?)bd.EndDate.AddDays(1))
                    .FirstOrDefault()
                    ?? _context.Bookings
                        .Where(b => b.VehicleId == v.Id && b.EndDate > DateTime.UtcNow
                            && b.Status != "Cancelled" && b.Status != "Rejected")
                        .OrderBy(b => b.EndDate)
                        .Select(b => (DateOnly?)DateOnly.FromDateTime(b.EndDate).AddDays(1))
                        .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        return new PagedResult<VehicleListItemResponse> { Items = items, TotalCount = totalCount, Page = page, PageSize = pageSize };
    }

    public async Task<List<CatalogBrandResponse>> GetCatalogBrandsAsync(string? vehicleType, CancellationToken cancellationToken = default)
    {
        var query = _context.VehicleBrand.Where(b => b.IsActive);
        if (!string.IsNullOrWhiteSpace(vehicleType)) query = query.Where(b => b.VehicleType == vehicleType);
        return await query.OrderBy(b => b.Name)
            .Select(b => new CatalogBrandResponse { Id = b.Id, Name = b.Name, VehicleType = b.VehicleType })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CatalogModelResponse>> GetCatalogModelsAsync(int? brandId, CancellationToken cancellationToken = default)
    {
        var query = _context.VehicleModel.Where(m => m.IsActive);
        if (brandId.HasValue) query = query.Where(m => m.BrandId == brandId.Value);
        return await query.OrderBy(m => m.Name)
            .Select(m => new CatalogModelResponse { Id = m.Id, BrandId = m.BrandId, Name = m.Name })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CatalogVariantResponse>> GetCatalogVariantsAsync(int? modelId, string? vehicleType, CancellationToken cancellationToken = default)
    {
        var query = _context.VehicleModelVariant.Where(v => v.IsActive);
        if (modelId.HasValue) query = query.Where(v => v.ModelId == modelId.Value);
        if (!string.IsNullOrWhiteSpace(vehicleType)) query = query.Where(v => v.VehicleType == vehicleType);
        return await query.OrderBy(v => v.Name)
            .Select(v => new CatalogVariantResponse
            {
                Id = v.Id,
                ModelId = v.ModelId,
                Name = v.Name,
                VehicleType = v.VehicleType,
                SeatCount = v.SeatCount,
                Transmission = v.Transmission,
                FuelType = v.FuelType,
                BodyType = v.BodyType,
                BikeType = v.BikeType,
                EngineCapacity = v.EngineCapacity
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CatalogFeatureResponse>> GetCatalogFeaturesAsync(string? vehicleType, string? lang = null, CancellationToken cancellationToken = default)
    {
        var isEnglish = LanguageResolver.Normalize(lang) == "en";
        var query = _context.VehicleFeature.Where(f => f.IsActive);
        if (!string.IsNullOrWhiteSpace(vehicleType)) query = query.Where(f => f.VehicleType == vehicleType);
        return await query.OrderBy(f => f.Name)
            .Select(f => new CatalogFeatureResponse { Id = f.Id, Name = isEnglish && f.NameEn != null ? f.NameEn : f.Name, VehicleType = f.VehicleType })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<CatalogAreaResponse>> GetCatalogAreasAsync(string? province, int? pricingRegionId, CancellationToken cancellationToken = default)
    {
        var query = _context.Area.Where(a => a.IsActive);
        if (!string.IsNullOrWhiteSpace(province))
        {
            var normalizedProvince = province.Trim().ToLower();
            query = query.Where(a => a.Province.ToLower().Contains(normalizedProvince));
        }
        if (pricingRegionId.HasValue) query = query.Where(a => a.PricingRegionId == pricingRegionId.Value);

        return await query.OrderBy(a => a.Province).ThenBy(a => a.District)
            .Select(a => new CatalogAreaResponse
            {
                Id = a.Id,
                Province = a.Province,
                District = a.District,
                PricingRegionId = a.PricingRegionId,
                PricingRegionCode = _context.PricingRegion.Where(r => r.Id == a.PricingRegionId).Select(r => r.Code).FirstOrDefault() ?? ""
            })
            .ToListAsync(cancellationToken);
    }

    public Task<List<CatalogPricingRegionResponse>> GetCatalogPricingRegionsAsync(CancellationToken cancellationToken = default)
        => _context.PricingRegion.Where(r => r.IsActive).OrderBy(r => r.Code)
            .Select(r => new CatalogPricingRegionResponse { Id = r.Id, Code = r.Code, Description = r.Description })
            .ToListAsync(cancellationToken);

    private IQueryable<PricingRuleResponse> ProjectPricingRules(IQueryable<PricingRule> query)
        => query.Select(x => new PricingRuleResponse
        {
            Id = x.Id,
            Name = x.Name,
            Category = x.Category,
            AdjustmentPercent = x.AdjustmentPercent,
            RuleType = x.RuleType,
            Multiplier = x.Multiplier,
            FixedPrice = x.FixedPrice,
            BrandId = x.BrandId,
            BrandName = x.BrandId.HasValue ? _context.VehicleBrand.Where(b => b.Id == x.BrandId.Value).Select(b => b.Name).FirstOrDefault() : null,
            ModelId = x.ModelId,
            ModelName = x.ModelId.HasValue ? _context.VehicleModel.Where(m => m.Id == x.ModelId.Value).Select(m => m.Name).FirstOrDefault() : null,
            PricingRegionId = x.PricingRegionId,
            PricingRegionCode = x.PricingRegionId.HasValue ? _context.PricingRegion.Where(r => r.Id == x.PricingRegionId.Value).Select(r => r.Code).FirstOrDefault() : null,
            Priority = x.Priority,
            StartDate = x.StartDate,
            EndDate = x.EndDate,
            IsActive = x.IsActive
        });

    public void Add<T>(T entity) where T : class
        => _context.Set<T>().Add(entity);

    public void Remove<T>(T entity) where T : class
        => _context.Set<T>().Remove(entity);

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        => _context.SaveChangesAsync(cancellationToken);

    private static HashSet<string> ExpandLicenseClassCodes(IEnumerable<string> licenseClassCodes)
        => DriverLicenseClassCodes.Expand(licenseClassCodes);

    private static IEnumerable<string> InferVehicleTypesFromLicenseCode(string code)
    {
        var normalized = NormalizeLicenseClassCode(code);
        if (normalized is "A" or "A1" or "A1_LEGACY" or "A2" or "A2_LEGACY" or "A3" or "A3_LEGACY")
        {
            yield return "Motorbike";
        }

        if (normalized is "B1")
        {
            yield return "Motorbike";
            yield return "Car";
        }

        if (normalized.StartsWith("B", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("C", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("D", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("E", StringComparison.OrdinalIgnoreCase)
            || normalized.StartsWith("F", StringComparison.OrdinalIgnoreCase))
        {
            yield return "Car";
        }
    }

    private static string NormalizeLicenseClassCode(string value)
        => DriverLicenseClassCodes.Normalize(value);

    private static string NormalizeVehicleType(string value)
        => value.Trim().Equals("Motorcycle", StringComparison.OrdinalIgnoreCase) ? "Motorbike" : value.Trim();

    public async Task<List<BusyPeriod>> GetVehicleBusyPeriodsAsync(long vehicleId, CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var today = RentalAvailabilityRules.VietnamDate(now);

        var busyPeriods = await _context.BlockedDates
            .Where(bd => bd.VehicleId == vehicleId && bd.EndDate >= today)
            .Select(bd => new BusyPeriod { StartDate = bd.StartDate, EndDate = bd.EndDate, Type = "blocked" })
            .ToListAsync(cancellationToken);
        var preparationCutoff = now.AddMinutes(-RentalAvailabilityRules.TurnaroundMinutes);
        var bookings = await _context.Bookings.AsNoTracking()
            .Where(b => b.VehicleId == vehicleId
                && (RentalAvailabilityRules.BlockingStatuses.Contains(b.Status)
                    || RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status)))
            .Select(b => new
            {
                b.StartDate, b.EndDate, b.Status,
                ActualStartAt = _context.BookingStatusHistory
                    .Where(h => h.BookingId == b.Id && h.ToStatus == "InProgress")
                    .OrderBy(h => h.CreatedAt)
                    .Select(h => (DateTime?)h.CreatedAt).FirstOrDefault(),
                ReturnAt = _context.InspectionReports.Where(r => r.BookingId == b.Id && r.Type == "CheckOut")
                    .Select(r => r.ActualReturnAt).FirstOrDefault() ?? b.EndDate
            })
            .Where(b => RentalAvailabilityRules.ReturnedStatuses.Contains(b.Status)
                ? b.ReturnAt > preparationCutoff : b.EndDate > preparationCutoff)
            .ToListAsync(cancellationToken);
        foreach (var booking in bookings)
        {
            var returned = RentalAvailabilityRules.ReturnedStatuses.Contains(booking.Status);
            // Bàn giao sớm: khoảng chiếm dụng thực tế bắt đầu từ thời điểm check-in, sớm hơn
            // StartDate kế hoạch, nên phải hiện đúng ngày thực tế trên lịch.
            var occupiedStart = booking.ActualStartAt.HasValue && booking.ActualStartAt.Value < booking.StartDate
                ? booking.ActualStartAt.Value
                : booking.StartDate;
            var from = returned ? booking.ReturnAt : RentalAvailabilityRules.PreparationStart(occupiedStart);
            var until = RentalAvailabilityRules.ReadyAt(returned ? booking.ReturnAt : booking.EndDate);
            var (start, end) = RentalAvailabilityRules.OccupiedDates(
                returned ? booking.ReturnAt : occupiedStart, returned ? until : booking.EndDate);
            busyPeriods.Add(new BusyPeriod
            {
                StartDate = start, EndDate = end, Type = returned ? "preparation" : "booking",
                StartAt = returned ? booking.ReturnAt : occupiedStart, EndAt = returned ? booking.ReturnAt : booking.EndDate,
                UnavailableFrom = from, UnavailableUntil = until
            });
        }
        return busyPeriods;
    }
}
