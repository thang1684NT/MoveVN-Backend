using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;
using MoveVN.Application.Common.Helpers;

namespace MoveVN.Infrastructure.Services.Assistant;

public static class AssistantConversationObligations
{
    public static void Observe(ConversationState state, string content, Guid messageId, long sequence, DateTime acceptedAt)
    {
        state.Memory ??= new();
        state.Memory.BlockedFields ??= [];
        state.Memory.UnresolvedTopics ??= [];
        var text = AssistantNaturalInput.Normalize(content);
        foreach (var (field, category) in new[] { ("fuelType", "fuel"), ("bodyType", "body") })
            if (VehicleSearchValues.HasNegatedValue(text, category)) AddField(field, "filter_value");
        var dailyMinimum = AssistantNaturalInput.MinimumBudget(text) && Regex.IsMatch(text, @"per day|/day|daily|moi ngay|/ngay|mot ngay");
        if (dailyMinimum) AddField("dailyPriceFrom", "daily_minimum");
        if (AssistantLanguage.HasForeignCurrency(text)) AddField(Regex.IsMatch(text, @"per day|/day|daily|moi ngay|/ngay") ? "dailyPriceTo" : "priceTo", "currency");
        if (Regex.IsMatch(text, @"\b(?:weekend|cuoi tuan)\b")) AddField("dates", "weekend");
        if (AssistantNaturalInput.AmbiguousSlashes(text, state.ReplyLocale)) AddField("dates", "date");
        if (Regex.IsMatch(text, @"\b(?:licen[cs]e|driving|passport|idp|bang lai|giay phep)\b")
            && Regex.IsMatch(text, @"\b(?:usa|american|foreign|international|passport|idp|nuoc ngoai|quoc te|us driving licen[cs]e|bang lai my)\b"))
        {
            state.Memory.UnresolvedTopics.RemoveAll(topic => topic.Key == "foreign_documents");
            state.Memory.UnresolvedTopics.Add(new("foreign_documents", Regex.IsMatch(text, @"\b(?:usa|american|us driving licen[cs]e|bang lai my)\b") ? "US" : null, messageId));
        }
        var patch = new JsonObject();
        var seats = Regex.Match(text, @"(?<!\d)(\d{1,2})[\s-]*(?:seats?|seaters?|cho)\b");
        if (seats.Success) patch["seatsMin"] = int.Parse(seats.Groups[1].Value, CultureInfo.InvariantCulture);
        var rejectAutomatic = AssistantNaturalInput.RejectsTransmission(text, "Automatic");
        var rejectManual = AssistantNaturalInput.RejectsTransmission(text, "Manual");
        if (rejectAutomatic || rejectManual)
        {
            var currentTransmission = state.ActiveFilters["transmission"]?.ToString();
            var rejectsCurrent = AssistantNaturalInput.RejectsTransmission(text, currentTransmission);
            if (currentTransmission == null || rejectsCurrent) AddField("transmission", "preference");
            if (rejectsCurrent) patch["transmission"] = null;
        }
        if (!rejectAutomatic && Regex.IsMatch(text, @"\b(?:automatic|tu dong)\b")) patch["transmission"] = "Automatic";
        else if (!rejectManual && Regex.IsMatch(text, @"\b(?:manual|so san)\b")) patch["transmission"] = "Manual";
        if (Regex.IsMatch(text, @"\b(?:any transmission|either transmission|hop so nao cung duoc|khong yeu cau hop so)\b"))
        {
            patch["transmission"] = null;
            state.Memory.BlockedFields.RemoveAll(field => field.Field == "transmission");
        }
        foreach (var (province, aliases) in new[] { ("Ha Noi", "ha noi|hanoi"), ("Da Nang", "da nang|danang"), ("Ho Chi Minh", "ho chi minh|hcmc|hcm|saigon|sai gon|tphcm") })
            if (Regex.IsMatch(text, @"\b(?:" + aliases + @")\b")) patch["province"] = province;
        if (!dailyMinimum && !AssistantLanguage.HasForeignCurrency(text) && (state.Memory.BlockedFields.Any(field => field.Reason is "currency" or "daily_minimum") || Regex.IsMatch(text, @"\b(?:budget|ngan sach|under|duoi|toi da)\b")))
        {
            var money = Regex.Match(text, @"(?<!\w)(\d+(?:[.,]\d+)*)\s*(k|trieu|tr|million|vnd|dong|d|₫)(?=$|[\s.,!?/])");
            if (money.Success)
            {
                var number = money.Groups[1].Value;
                number = Regex.IsMatch(number, @"^\d{1,3}(?:[.,]\d{3})+$") ? number.Replace(",", "").Replace(".", "") : number.Replace(',', '.');
                var multiplier = money.Groups[2].Value is "k" ? 1000 : money.Groups[2].Value is "trieu" or "tr" or "million" ? 1000000 : 1;
                if (decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                    && amount <= 1_000_000_000m / multiplier)
                {
                    amount *= multiplier;
                    var daily = Regex.IsMatch(text, @"per day|/day|daily|moi ngay|/ngay") || state.Memory.BlockedFields.Any(field => field.Field == "dailyPriceTo" && field.Reason == "currency");
                    var minimum = AssistantNaturalInput.MinimumBudget(text);
                    patch[minimum ? "priceFrom" : daily ? "dailyPriceTo" : "priceTo"] = amount;
                }
            }
        }
        AssistantStateReducer.Apply(state, patch, content, messageId, sequence, acceptedAt: acceptedAt);
        ResolveEvidencedFields(state, messageId);
        state.Memory.BlockedFields = state.Memory.BlockedFields.TakeLast(4).ToList();
        state.Memory.UnresolvedTopics = state.Memory.UnresolvedTopics.TakeLast(4).ToList();
        var pending = Complete(new("", [], [], []), state, state.ReplyLocale);
        if (pending.Outcome == "clarification") state.Memory.PendingQuestion = pending.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last();
        void AddField(string field, string reason)
        {
            state.Memory.BlockedFields.RemoveAll(item => item.Field == field);
            state.Memory.BlockedFields.Add(new(field, reason, messageId));
        }
    }
    public static void ResolveEvidencedFields(ConversationState state, Guid messageId)
    {
        if (new[] { "priceFrom", "priceTo", "dailyPriceTo" }.Any(key => state.SlotEvidence.TryGetValue(key, out var proof) && proof.SourceMessageId == messageId && proof.Confirmation == "Confirmed"))
            state.Memory.BlockedFields.RemoveAll(field => field.Reason == "daily_minimum");
        state.Memory.BlockedFields.RemoveAll(field => field.Reason == "currency" && state.SlotEvidence.TryGetValue(field.Field, out var proof)
            && proof.SourceMessageId == messageId && proof.Confirmation == "Confirmed");
        state.Memory.BlockedFields.RemoveAll(field => field.Reason == "preference" && state.ActiveFilters[field.Field] != null
            && state.SlotEvidence.TryGetValue(field.Field, out var proof) && proof.SourceMessageId == messageId && proof.Confirmation == "Confirmed");
        if (new[] { "startAt", "endAt" }.All(key => state.ActiveFilters[key] != null && state.SlotEvidence.TryGetValue(key, out var proof) && proof.SourceMessageId == messageId))
            state.Memory.BlockedFields.RemoveAll(field => field.Field == "dates");
    }
    public static string? PolicyQuery(ConversationState state) => state.Memory.UnresolvedTopics.Any(topic => topic.Key == "foreign_documents")
        ? "foreign visitor driving licence passport IDP international driving permit giấy phép lái xe nước ngoài " + string.Join(" ", state.Memory.UnresolvedTopics.Select(topic => topic.CountryHint).OfType<string>().Distinct()) : null;
    public static bool SearchNeedsClarification(ConversationState state) => state.Memory.BlockedFields.Any(field => field.Reason is "preference" or "daily_minimum" or "filter_value");
    public static JsonObject SearchFilters(ConversationState state, JsonObject? proposed = null)
    {
        var filters = (proposed ?? state.ActiveFilters).DeepClone().AsObject();
        foreach (var field in state.Memory.BlockedFields)
            if (field.Field == "dates") { filters.Remove("startAt"); filters.Remove("endAt"); }
            else if (field.Reason == "currency") { filters.Remove("priceFrom"); filters.Remove("priceTo"); filters.Remove("dailyPriceTo"); }
        return filters;
    }
    public static AssistantAnswer Complete(AssistantAnswer answer, ConversationState state, string locale)
    {
        if (answer.Outcome == "small_talk") return answer;
        if (state.LastIntent is "GENERAL_ADVICE" or "POLICY_QUERY" && answer.Cards.Count == 0 && answer.BusinessEvidence.Count == 0)
            return answer;
        // A new, standalone public how-to question does not need the unfinished
        // search's budget/date answer. Keep that search memory for a later turn.
        if (state.LastIntent == "KNOWLEDGE_GUIDE" && answer.Sources.Count > 0
            && answer.Sources.Any(source => source.ContentType is "GUIDE" or "FAQ")
            && answer.Cards.Count == 0 && answer.BusinessEvidence.Count == 0) return answer;
        var answerText = AssistantInputPolicy.Fold(answer.Content);
        bool ForeignDocumentText(string value) => Regex.IsMatch(value, @"\b(?:foreign|international|nuoc ngoai|quoc te|passport|idp)\b")
            && Regex.IsMatch(value, @"\b(?:licen[cs]e|driving|documents?|passport|idp|giay|bang lai)\b");
        if (answer.PolicyVerified && answer.Sources.Any(source => ForeignDocumentText(AssistantInputPolicy.Fold(source.Title + " " + source.Excerpt)))
            && ForeignDocumentText(answerText) && Regex.IsMatch(answerText, @"\b(?:accepted|eligible|permitted|allowed|can rent|chap nhan|duoc thue)\b")
            && !Regex.IsMatch(answerText, @"\b(?:staff|manual review|pending confirmation|nhan vien|cho xac nhan)\b")
            && answer.ReasonCode != "POLICY_UNVERIFIED" && !answer.Actions.Any(action => action.Type == "RequestHandoff"))
            state.Memory.UnresolvedTopics.RemoveAll(topic => topic.Key == "foreign_documents");
        var field = state.Memory.BlockedFields.FirstOrDefault(item => item.Reason == "currency") ?? state.Memory.BlockedFields.FirstOrDefault();
        string? question = field?.Reason switch {
            "currency" => locale == "en" ? "What is your budget in VND?" : "Ngân sách của bạn bằng VND là bao nhiêu?",
            "date" or "weekend" => locale == "en" ? "Which pickup and return dates do you mean (write both dates with the month in words or as YYYY-MM-DD)?" : "Bạn muốn nhận và trả xe vào hai ngày cụ thể nào?",
            "preference" => locale == "en" ? "Which transmission would you prefer, or should I leave it unrestricted?" : "Bạn muốn chọn hộp số nào, hay bỏ giới hạn hộp số?",
            "daily_minimum" => locale == "en" ? "Would you like to set a maximum daily budget, or a minimum budget for the whole trip?" : "Bạn muốn đặt ngân sách tối đa mỗi ngày, hay ngân sách tối thiểu cho cả chuyến?",
            "filter_value" => locale == "en" ? "Could you clarify the filter you want, such as seats, fuel or transmission? I haven't confirmed that requirement yet." : "Bạn nói rõ tiêu chí muốn lọc giúp mình nhé, ví dụ số chỗ, nhiên liệu hoặc hộp số? Mình chưa xác định được điều kiện này.",
            _ => null };
        if (question == null && state.Memory.UnresolvedTopics.Count > 0)
            question = locale == "en" ? "Would you like staff to check your foreign driving-document eligibility?" : "Bạn muốn nhân viên kiểm tra điều kiện giấy phép lái xe nước ngoài giúp không?";
        if (question == null) return answer;
        var statements = AssistantPolicySentences.Split(AssistantOutputLocalization.Text(answer.Content, locale)).Where(sentence => !sentence.Contains('?')).ToList();
        if (state.Memory.UnresolvedTopics.Count > 0 && answer.Sources.Count == 0)
            statements.Add(locale == "en" ? "The foreign driving-document requirements still need verification." : "Điều kiện giấy phép lái xe nước ngoài vẫn cần được xác minh.");
        return answer with { Content = string.Join(" ", statements.Distinct()) + "\n\n" + question,
            Outcome = "clarification", ReasonCode = field == null ? "CLARIFY_FOREIGN_DOCUMENTS" : "CLARIFY_" + field.Reason.ToUpperInvariant(), QuickReplies = [],
            RentalPeriod = state.Memory.BlockedFields.Any(blocked => blocked.Field == "dates") ? null : answer.RentalPeriod };
    }
}
