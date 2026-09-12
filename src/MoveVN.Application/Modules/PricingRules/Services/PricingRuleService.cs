using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.PricingRules.DTOs;
using MoveVN.Application.Modules.PricingRules.Interfaces;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.VehiclePricings.Interfaces;
using MoveVN.Application.Modules.DynamicPricing.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.PricingRules.Services;

public class PricingRuleService : IPricingRuleService
{
    private readonly IVehicleCatalogRepository _repository;
    private readonly IDynamicPricingCache _pricingCache;

    public PricingRuleService(IVehicleCatalogRepository repository, IDynamicPricingCache pricingCache)
    {
        _repository = repository;
        _pricingCache = pricingCache;
    }

    public async Task<PagedResult<PricingRuleResponse>> GetAllAsync(string? keyword, int? brandId, int? modelId, int? pricingRegionId, string? ruleType, bool? isActive, int page, int pageSize, CancellationToken cancellationToken = default)
        => await _repository.GetPricingRulesAsync(keyword, brandId, modelId, pricingRegionId, ruleType, isActive, page, pageSize, cancellationToken);

    public async Task<PricingRuleResponse> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        var response = await _repository.GetPricingRuleResponseByIdAsync(id, cancellationToken);
        return response ?? throw new AppException(ErrorCode.PRICING_RULE_NOT_FOUND);
    }

    public async Task<PricingRuleResponse> CreateAsync(CreatePricingRuleRequest request, CancellationToken cancellationToken = default)
    {
        if (request.BrandId.HasValue)
        {
            var brandExists = await _repository.VehicleBrandExistsAsync(request.BrandId.Value, cancellationToken);
            if (!brandExists)
                throw new AppException(ErrorCode.VEHICLE_BRAND_NOT_FOUND);
        }

        if (request.ModelId.HasValue)
        {
            var modelExists = await _repository.VehicleModelExistsAsync(request.ModelId.Value, cancellationToken);
            if (!modelExists)
                throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);
        }

        if (request.PricingRegionId.HasValue)
        {
            var regionExists = await _repository.PricingRegionExistsAsync(request.PricingRegionId.Value, cancellationToken);
            if (!regionExists)
                throw new AppException(ErrorCode.PRICING_REGION_NOT_FOUND);
        }

        var entity = new PricingRule
        {
            Name = request.Name,
            Category = request.Category,
            AdjustmentPercent = request.AdjustmentPercent,
            RuleType = PricingRuleTypes.Multiplier,
            Multiplier = 1m + request.AdjustmentPercent / 100m,
            FixedPrice = null,
            BrandId = null,
            ModelId = null,
            PricingRegionId = request.PricingRegionId,
            Priority = request.Priority,
            StartDate = request.StartDate,
            EndDate = request.EndDate,
            IsActive = true
        };

        _repository.Add(entity);
        await _repository.SaveChangesAsync(cancellationToken);
        await InvalidatePricingCacheAsync(cancellationToken);
        return await GetByIdAsync(entity.Id, cancellationToken);
    }

    public async Task<PricingRuleResponse> UpdateAsync(long id, UpdatePricingRuleRequest request, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetPricingRuleByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.PRICING_RULE_NOT_FOUND);
        if (request.BrandId.HasValue)
        {
            var brandExists = await _repository.VehicleBrandExistsAsync(request.BrandId.Value, cancellationToken);
            if (!brandExists)
                throw new AppException(ErrorCode.VEHICLE_BRAND_NOT_FOUND);
        }

        if (request.ModelId.HasValue)
        {
            var modelExists = await _repository.VehicleModelExistsAsync(request.ModelId.Value, cancellationToken);
            if (!modelExists)
                throw new AppException(ErrorCode.VEHICLE_MODEL_NOT_FOUND);
        }

        if (request.PricingRegionId.HasValue)
        {
            var regionExists = await _repository.PricingRegionExistsAsync(request.PricingRegionId.Value, cancellationToken);
            if (!regionExists)
                throw new AppException(ErrorCode.PRICING_REGION_NOT_FOUND);
        }

        entity.Name = request.Name;
        entity.Category = request.Category;
        entity.AdjustmentPercent = request.AdjustmentPercent;
        entity.RuleType = PricingRuleTypes.Multiplier;
        entity.Multiplier = 1m + request.AdjustmentPercent / 100m;
        entity.FixedPrice = null;
        entity.BrandId = null;
        entity.ModelId = null;
        entity.PricingRegionId = request.PricingRegionId;
        entity.Priority = request.Priority;
        entity.StartDate = request.StartDate;
        entity.EndDate = request.EndDate;
        entity.IsActive = request.IsActive;

        await _repository.SaveChangesAsync(cancellationToken);
        await InvalidatePricingCacheAsync(cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        var entity = await _repository.GetPricingRuleByIdAsync(id, cancellationToken)
            ?? throw new AppException(ErrorCode.PRICING_RULE_NOT_FOUND);
        entity.IsActive = false;
        await _repository.SaveChangesAsync(cancellationToken);
        await InvalidatePricingCacheAsync(cancellationToken);
    }

    private async Task InvalidatePricingCacheAsync(CancellationToken cancellationToken)
    {
        await _pricingCache.RemoveByPrefixAsync("pricing:v1:daily:", cancellationToken);
        await _pricingCache.RemoveByPrefixAsync("pricing:v1:quote:", cancellationToken);
    }

}
