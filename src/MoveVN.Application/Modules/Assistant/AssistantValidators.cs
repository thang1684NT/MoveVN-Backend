using FluentValidation;

namespace MoveVN.Application.Modules.Assistant;

public class SendAssistantMessageValidator : AbstractValidator<SendAssistantMessageRequest>
{
    public SendAssistantMessageValidator()
    {
        RuleFor(x => x.ClientMessageId).NotEmpty();
        RuleFor(x => x.Content).NotEmpty().MaximumLength(2000);
    }
}

public class AssistantHandoffValidator : AbstractValidator<AssistantHandoffRequest>
{
    public AssistantHandoffValidator()
    {
        RuleFor(x => x.Confirmed).Equal(true);
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Message).NotEmpty().MaximumLength(4000);
    }
}

public class AssistantFeedbackValidator : AbstractValidator<AssistantFeedbackRequest>
{
    public AssistantFeedbackValidator() => RuleFor(x => x.MessageId).NotEmpty();
}
