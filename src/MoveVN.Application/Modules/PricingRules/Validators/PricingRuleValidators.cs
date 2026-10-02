using FluentValidation;
using MoveVN.Application.Modules.PricingRules.DTOs;
using MoveVN.Application.Modules.VehiclePricings.DTOs;
using MoveVN.Application.Modules.DynamicPricing.DTOs;

namespace MoveVN.Application.Modules.PricingRules.Validators;

public class CreatePricingRuleRequestValidator : AbstractValidator<CreatePricingRuleRequest>
{
    public CreatePricingRuleRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category)
            .NotEmpty()
            .Must(x => PricingRuleCategories.All.Contains(x));
        RuleFor(x => x.AdjustmentPercent).InclusiveBetween(-100m, 100m);
        RuleFor(x => x.StartDate).NotNull();
        RuleFor(x => x.EndDate).NotNull();
        RuleFor(x => x).Must(x => x.StartDate.HasValue && x.EndDate.HasValue && x.StartDate <= x.EndDate)
            .WithMessage("StartDate must be less than or equal to EndDate.");
    }
}

public class UpdatePricingRuleRequestValidator : AbstractValidator<UpdatePricingRuleRequest>
{
    public UpdatePricingRuleRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Category)
            .NotEmpty()
            .Must(x => PricingRuleCategories.All.Contains(x));
        RuleFor(x => x.AdjustmentPercent).InclusiveBetween(-100m, 100m);
        RuleFor(x => x.StartDate).NotNull();
        RuleFor(x => x.EndDate).NotNull();
        RuleFor(x => x).Must(x => x.StartDate.HasValue && x.EndDate.HasValue && x.StartDate <= x.EndDate)
            .WithMessage("StartDate must be less than or equal to EndDate.");
    }
}
