using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantSearchContext
{
    internal static string ModelKey(string value) => new(AssistantInputPolicy.Fold(value).Where(char.IsLetterOrDigit).ToArray());

    internal static async Task<PublicVehicleAiSearchRequest> RequestAsync(IAssistantModelResolver? resolver,
        PublicVehicleAiSearchFilters filters, string keyword, int page, string? sort, CancellationToken ct)
    {
        var turn = AssistantTurnExecution.Current;
        var semantic = Query(turn?.StateContext as ConversationState, keyword, turn?.LatestMessage ?? "");
        var model = resolver == null ? null : await resolver.ResolveAsync(keyword, filters.Type ?? "Car", ct);
        if (model != null)
        {
            filters.BrandId = model.BrandId;
            filters.ModelId = model.ModelId;
            // Keep vector ranking for additional preferences. A name alone is already resolved.
            if (sort is "price_asc" or "price_desc" || ModelKey(semantic) == ModelKey(keyword)) semantic = "";
            keyword = "";
        }
        return new() { Query = keyword, SemanticQuery = semantic.Length > 0 ? semantic : null,
            CurrentFilters = filters, FiltersAreAuthoritative = true, Page = page, PageSize = 5, SortBy = sort };
    }

    public static bool IsContinuation(string text) => Regex.IsMatch(AssistantInputPolicy.Fold(text),
        @"\b(?:xem them|trang tiep|con.*khac|more vehicles|more cars|show more|next page|other options|other.*efficient)\b",
        RegexOptions.None, TimeSpan.FromMilliseconds(100));

    public static string Query(ConversationState? state, string? keyword, string latest)
    {
        if (state?.SearchQueryMessageId != null && state.SearchQueryMessageId == AssistantTurnExecution.Current?.MessageId
            && !string.IsNullOrWhiteSpace(state.SearchQuery)) return state.SearchQuery;
        var text = IsContinuation(latest) && !string.IsNullOrWhiteSpace(state?.SearchQuery)
            ? state.SearchQuery : !string.IsNullOrWhiteSpace(keyword) && ModelKey(latest) == ModelKey(keyword)
                ? keyword : string.Join(" ", new[] { keyword, latest }.Where(x => !string.IsNullOrWhiteSpace(x)));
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
