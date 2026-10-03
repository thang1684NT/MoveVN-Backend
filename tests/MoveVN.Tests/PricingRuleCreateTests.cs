using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.DynamicPricing.DTOs;
using MoveVN.Application.Modules.PricingRules.DTOs;
using MoveVN.Application.Modules.PricingRules.Validators;
using MoveVN.Application.Modules.VehiclePricings.DTOs;

namespace MoveVN.Tests;

public class PricingRuleCreateTests
{
    private static readonly DateOnly May10 = new(2030, 5, 10);
    private static readonly DateOnly May12 = new(2030, 5, 12);
    private readonly CreatePricingRuleRequestValidator _validator = new();

    [Fact]
    public async Task Create_global_holiday_rule_persists_multiplier_and_invalidates_cache()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();

        Assert.True(_validator.Validate(request).IsValid);
        var response = await fixture.PricingRules.CreateAsync(request);

        Assert.Equal("Holiday boost", response.Name);
        Assert.Equal(PricingRuleTypes.Multiplier, response.RuleType);
        Assert.Equal(1.1m, response.Multiplier);
        Assert.Null(response.PricingRegionId);
        Assert.True(response.IsActive);
        Assert.Equal(10m, (await fixture.Context.PricingRules.SingleAsync()).AdjustmentPercent);
        Assert.Contains("pricing:v1:daily:", fixture.Cache.RemovedPrefixes);
        Assert.Contains("pricing:v1:quote:", fixture.Cache.RemovedPrefixes);
    }

    [Fact]
    public async Task Create_region_tet_rule_persists_region_and_negative_adjustment()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.Name = "Tet discount";
        request.Category = PricingRuleCategories.Tet;
        request.AdjustmentPercent = -20m;
        request.PricingRegionId = 2;

        var response = await fixture.PricingRules.CreateAsync(request);

        Assert.Equal(PricingRuleCategories.Tet, response.Category);
        Assert.Equal(0.8m, response.Multiplier);
        Assert.Equal(2, response.PricingRegionId);
        Assert.Equal("HCM", response.PricingRegionCode);
    }

    [Fact]
    public async Task Create_rule_with_minus_100_percent_is_allowed()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.AdjustmentPercent = -100m;

        Assert.True(_validator.Validate(request).IsValid);
        var response = await fixture.PricingRules.CreateAsync(request);

        Assert.Equal(0m, response.Multiplier);
    }

    [Fact]
    public async Task Create_rule_with_plus_100_percent_is_allowed()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.AdjustmentPercent = 100m;

        Assert.True(_validator.Validate(request).IsValid);
        var response = await fixture.PricingRules.CreateAsync(request);

        Assert.Equal(2m, response.Multiplier);
    }

    [Fact]
    public async Task Create_single_day_rule_is_allowed()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.EndDate = May10;

        Assert.True(_validator.Validate(request).IsValid);
        var response = await fixture.PricingRules.CreateAsync(request);

        Assert.Equal(May10, response.StartDate);
        Assert.Equal(May10, response.EndDate);
    }

    [Fact]
    public async Task Create_special_event_rule_persists_custom_priority()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.Name = "Festival";
        request.Category = PricingRuleCategories.SpecialEvent;
        request.Priority = 10;

        var response = await fixture.PricingRules.CreateAsync(request);

        Assert.Equal(PricingRuleCategories.SpecialEvent, response.Category);
        Assert.Equal(10, response.Priority);
    }

    [Fact]
    public async Task Create_rule_with_missing_brand_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.BrandId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.PricingRules.CreateAsync(request));

        Assert.Equal("BRAND_8001", exception.ErrorCode.Code);
        Assert.Empty(await fixture.Context.PricingRules.ToListAsync());
    }

    [Fact]
    public async Task Create_rule_with_missing_model_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.ModelId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.PricingRules.CreateAsync(request));

        Assert.Equal("MODEL_8101", exception.ErrorCode.Code);
    }

    [Fact]
    public async Task Create_rule_with_missing_pricing_region_is_rejected()
    {
        await using var fixture = new RentalPricingTestFixture();
        var request = ValidRequest();
        request.PricingRegionId = 999;

        var exception = await Assert.ThrowsAsync<AppException>(() => fixture.PricingRules.CreateAsync(request));

        Assert.Equal("PRICE_8501", exception.ErrorCode.Code);
    }

    [Fact]
    public void Create_rule_with_empty_name_fails_request_validation()
    {
        var request = ValidRequest();
        request.Name = "";

        AssertValidationError(request, nameof(request.Name));
    }

    [Fact]
    public void Create_rule_with_unknown_category_fails_request_validation()
    {
        var request = ValidRequest();
        request.Category = "Weekend";

        AssertValidationError(request, nameof(request.Category));
    }

    [Fact]
    public void Create_rule_with_adjustment_above_plus_100_fails_request_validation()
    {
        var request = ValidRequest();
        request.AdjustmentPercent = 101m;

        AssertValidationError(request, nameof(request.AdjustmentPercent));
    }

    [Fact]
    public void Create_rule_with_end_before_start_fails_request_validation()
    {
        var request = ValidRequest();
        request.StartDate = May12;
        request.EndDate = May10;

        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.ErrorMessage.Contains("StartDate must be less than or equal to EndDate."));
    }

    private void AssertValidationError(CreatePricingRuleRequest request, string propertyName)
    {
        var result = _validator.Validate(request);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.PropertyName == propertyName);
    }

    private static CreatePricingRuleRequest ValidRequest() => new()
    {
        Name = "Holiday boost",
        Category = PricingRuleCategories.Holiday,
        AdjustmentPercent = 10m,
        Priority = 100,
        StartDate = May10,
        EndDate = May12
    };
}
