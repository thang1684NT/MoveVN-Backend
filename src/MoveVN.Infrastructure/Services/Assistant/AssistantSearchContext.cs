using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantSearchContext
{
    public static bool IsContinuation(string text) => Regex.IsMatch(AssistantInputPolicy.Fold(text),
        @"\b(?:xem them|trang tiep|con.*khac|more vehicles|more cars|show more|next page|other options|other.*efficient)\b",
        RegexOptions.None, TimeSpan.FromMilliseconds(100));

    public static string Query(ConversationState? state, string? keyword, string latest)
    {
        if (state?.SearchQueryMessageId != null && state.SearchQueryMessageId == AssistantTurnExecution.Current?.MessageId
            && !string.IsNullOrWhiteSpace(state.SearchQuery)) return state.SearchQuery;
        var text = IsContinuation(latest) && !string.IsNullOrWhiteSpace(state?.SearchQuery)
            ? state.SearchQuery : string.Join(" ", new[] { keyword, latest }.Where(x => !string.IsNullOrWhiteSpace(x)));
        text = text.Length > 1000 ? text[..1000] : text;
        if (state != null && text.Length > 0)
        {
            state.SearchQuery = text;
            state.SearchQueryMessageId = AssistantTurnExecution.Current?.MessageId;
        }
        return text;
    }
    public static void Prepare(ConversationState state, string semanticQuery, string latest, Guid messageId)
    {
        if (!IsContinuation(latest) || string.IsNullOrWhiteSpace(state.SearchQuery))
            state.SearchQuery = semanticQuery.Length > 1000 ? semanticQuery[..1000] : semanticQuery;
        state.SearchQueryMessageId = messageId;
    }
}
