using FluentValidation;
using MoveVN.Application.Modules.Auth.DTOs;

namespace MoveVN.Application.Modules.Auth.Validators;

public class GoogleLoginRequestValidator : AbstractValidator<GoogleLoginRequest>
{
    public GoogleLoginRequestValidator()
    {
        RuleFor(x => x.IdToken)
            .NotEmpty()
            .When(x => string.IsNullOrWhiteSpace(x.AccessToken))
            .WithMessage("IdToken hoặc AccessToken là bắt buộc.");
    }
}
