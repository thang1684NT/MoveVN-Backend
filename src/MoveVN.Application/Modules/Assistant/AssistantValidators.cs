using FluentValidation;

namespace MoveVN.Application.Modules.Assistant;

public class SendAssistantMessageValidator : AbstractValidator<SendAssistantMessageRequest>
{
    public SendAssistantMessageValidator()
    {
        RuleFor(x => x.ClientMessageId).NotEmpty();
        RuleFor(x => x.Content).NotEmpty().MaximumLength(2000);
        RuleFor(x => x.UiLocale).Must(locale => locale == null || locale is "vi" or "en");
        RuleFor(x => x.Context).Must(context => context == null || context.VehicleId > 0
            && context.Source is "vehicle_detail" or "assistant_card"
            && (context.Source != "assistant_card" || context.SourceMessageId is { } id && id != Guid.Empty));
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
