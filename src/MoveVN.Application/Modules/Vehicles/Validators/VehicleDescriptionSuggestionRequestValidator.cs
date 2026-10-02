using FluentValidation;
using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Application.Modules.Vehicles.Validators;

public sealed class VehicleDescriptionSuggestionRequestValidator : AbstractValidator<VehicleDescriptionSuggestionRequest>
{
    public VehicleDescriptionSuggestionRequestValidator()
    {
        RuleFor(request => request.BrandId).GreaterThan(0);
        RuleFor(request => request.ModelId).GreaterThan(0);
        RuleFor(request => request.VehicleType)
            .NotEmpty()
            .Must(value => string.Equals(value, "Car", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "Motorbike", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "Motorcycle", StringComparison.OrdinalIgnoreCase));
        RuleFor(request => request.Year)
            .InclusiveBetween((short)1900, (short)(DateTime.UtcNow.Year + 1));
        RuleFor(request => request.OdometerKm)
            .GreaterThanOrEqualTo(0)
            .When(request => request.OdometerKm.HasValue);
        RuleFor(request => request.Address).MaximumLength(500);
        RuleFor(request => request.ExistingDescription).MaximumLength(2000);
        RuleFor(request => request.FeatureIds)
            .NotNull()
            .Must(ids => ids is null || ids.Count <= 30);
        RuleForEach(request => request.FeatureIds).GreaterThan(0);
    }
}
