using FluentValidation;
using MoveVN.Application.Modules.EmailAccounts.DTOs;

namespace MoveVN.Application.Modules.EmailAccounts.Validators;

public class CreateEmailAccountRequestValidator : AbstractValidator<CreateEmailAccountRequest>
{
    public CreateEmailAccountRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .MaximumLength(50);
        RuleFor(x => x.DisplayName)
            .NotEmpty()
            .MaximumLength(150);
        RuleFor(x => x.FromEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(320);
        RuleFor(x => x.FromName)
            .NotEmpty()
            .MaximumLength(200);
        RuleFor(x => x.ReplyToEmail)
            .EmailAddress()
            .When(x => !string.IsNullOrWhiteSpace(x.ReplyToEmail));
        RuleFor(x => x.SmtpHost)
            .NotEmpty()
            .MaximumLength(255);
        RuleFor(x => x.SmtpPort)
            .InclusiveBetween(1, 65535);
        RuleFor(x => x.DailyQuota)
            .GreaterThanOrEqualTo(0);
    }
}

public class UpdateEmailAccountRequestValidator : AbstractValidator<UpdateEmailAccountRequest>
{
    public UpdateEmailAccountRequestValidator()
    {
        RuleFor(x => x.Code)
            .NotEmpty()
            .MaximumLength(50);
        RuleFor(x => x.DisplayName)
            .NotEmpty()
            .MaximumLength(150);
        RuleFor(x => x.FromEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(320);
        RuleFor(x => x.FromName)
            .NotEmpty()
            .MaximumLength(200);
        RuleFor(x => x.ReplyToEmail)
            .EmailAddress()
            .When(x => !string.IsNullOrWhiteSpace(x.ReplyToEmail));
        RuleFor(x => x.SmtpHost)
            .NotEmpty()
            .MaximumLength(255);
        RuleFor(x => x.SmtpPort)
            .InclusiveBetween(1, 65535);
        RuleFor(x => x.DailyQuota)
            .GreaterThanOrEqualTo(0);
    }
}

public class TestEmailAccountRequestValidator : AbstractValidator<TestEmailAccountRequest>
{
    public TestEmailAccountRequestValidator()
    {
        RuleFor(x => x.ToEmail)
            .NotEmpty()
            .EmailAddress()
            .MaximumLength(320);
    }
}
