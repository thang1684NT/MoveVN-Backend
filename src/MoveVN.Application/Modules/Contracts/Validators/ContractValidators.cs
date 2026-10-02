using FluentValidation;
using MoveVN.Application.Modules.Contracts.DTOs;

namespace MoveVN.Application.Modules.Contracts.Validators;

public class CreateContractRequestValidator : AbstractValidator<CreateContractRequest>
{
    public CreateContractRequestValidator()
    {
        RuleFor(x => x.BookingId).GreaterThan(0);
    }
}

public class ConfirmContractOtpRequestValidator : AbstractValidator<ConfirmContractOtpRequest>
{
    public ConfirmContractOtpRequestValidator()
    {
        RuleFor(x => x.Otp).NotEmpty().Length(6);
    }
}

public class VerifyContractPinRequestValidator : AbstractValidator<VerifyContractPinRequest>
{
    public VerifyContractPinRequestValidator()
    {
        RuleFor(x => x.PinCode).NotEmpty().Matches(@"^\d{6}$");
    }
}

public class ExtendContractRequestValidator : AbstractValidator<ExtendContractRequest>
{
    public ExtendContractRequestValidator()
    {
        RuleFor(x => x.AdditionalDays).InclusiveBetween(1, 90);
    }
}

public class CancelContractRequestValidator : AbstractValidator<CancelContractRequest>
{
    public CancelContractRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
    }
}