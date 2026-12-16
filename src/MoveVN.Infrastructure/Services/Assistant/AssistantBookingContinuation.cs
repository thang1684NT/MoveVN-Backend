using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using MoveVN.Application.Modules.Assistant;

namespace MoveVN.Infrastructure.Services.Assistant;

// A booking request starts a guided form; it never authorizes creating a booking.
public static class AssistantBookingContinuation
{
    public sealed record Selection(long? VehicleId);
    private static bool Match(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
    private static string Normalize(string content)
    {
        var text = AssistantNaturalInput.Normalize(content).Trim().TrimEnd('.', '!', '?');
        // Fold maps both 'hôm nay' and the common typo 'hôm này' to 'hom nay'.
        return Regex.Replace(text, @"\b(?:di|lun|luon|nhe|nha|a|please|also)\b", " ", RegexOptions.None, TimeSpan.FromMilliseconds(100)).Trim();
    }

    public static Selection? Select(string content, ConversationState state)
    {
        var text = Normalize(content);
        var selectedProgress = state.BookingProgress is { } saved && saved.VehicleId == state.FocusVehicleId;
        if (selectedProgress && (PickupDateEdit(text) != null || state.BookingProgress!.Issue == "returnDateChoice" && ReturnChoice(text) != null))
            return new(state.BookingProgress!.VehicleId);
        // Questions about procedure, completed bookings, negation and mixed policy
        // requests must keep the semantic planner and its normal evidence checks.
        if (Match(text, @"\b(?:khong|chua muon|dung dat|huy|cancel|don't|do not|not now|already|roi|neu|if|how|cach|thu tuc|quy trinh|can gi|giay to|bang lai|phi|coc|bao hiem|insurance|deposit|fees?|licen[cs]e|refund|payment|thanh toan|ngan sach|gia|budget|under|price|discount|khuyen mai|giao|delivery|promo|doi|change|instead|tai xe|driver)\b|\d\s*(?:cho|seats?)\b")) return null;
        var request = Regex.Match(text, @"^(?:(?:toi|minh|em|anh|chi)\s+)?(?:(?:muon|can|se)\s+)?(?:dat|thue|chot)(?:\s+|$)(.*)$|^(?:(?:i want to|i would like to|i'd like to|please|can you|could you)\s+)?(?:book|rent|reserve)(?:\s+|$)(.*)$", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (!request.Success)
        {
            if (state.LastIntent == "BOOKING_REQUEST")
            {
                if (state.BookingProgress?.ProposedTime != null && Match(text, @"^(?:gio\s+)?(?:nhan|tra|pickup|return)(?:\s+xe)?$")) return new(state.FocusVehicleId);
                var namedReply = state.ShownVehicles.Where(vehicle => !string.IsNullOrWhiteSpace(vehicle.Name)
                    && text == AssistantNaturalInput.Normalize(vehicle.Name.Trim())).Select(vehicle => vehicle.Id).Distinct().ToList();
                if (namedReply.Count > 0) return new(namedReply.Count == 1 ? namedReply[0] : null);
            }
            // A short answer to our date question continues the selected car.
            // Anything other than literal date/time words stays with the planner.
            var dateReply = @"^(?:(?:hom nay|ngay mai|ngay kia|mai|today|tomorrow|tonight|nhan|lay|tra|xe|pickup|return|ngay|luc|gio|sang|trua|chieu|toi|vao|tu|den|sau|tiep|va|and|in|for|trong|days?|at|on|am|pm|ca hai|both|cung gio)|\d[\d/:hTtZz+.-]*|\s|,)+$";
            return (state.LastIntent == "BOOKING_REQUEST" || selectedProgress && PendingField(state.BookingProgress!) != "ready") && state.FocusVehicleId is > 0
                && Match(text, @"\d|\b(?:hom nay|ngay mai|ngay kia|mai|today|tomorrow|tonight)\b") && Match(text, dateReply)
                ? new(state.FocusVehicleId) : null;
        }
        var target = request.Groups[1].Success ? request.Groups[1].Value : request.Groups[2].Value;
        var ordinal = AssistantNaturalInput.Ordinal(target);
        if (ordinal > 0) return new(state.ShownVehicles.SingleOrDefault(vehicle => vehicle.Idx == ordinal)?.Id);
        var named = state.ShownVehicles.Where(vehicle => !string.IsNullOrWhiteSpace(vehicle.Name)
            && Match(target, @"(?<!\w)" + Regex.Escape(AssistantNaturalInput.Normalize(vehicle.Name.Trim())) + @"(?!\w)"))
            .Select(vehicle => vehicle.Id).Distinct().ToList();
        if (named.Count > 0) return new(named.Count == 1 ? named[0] : null);
        // Only an unqualified reference may reuse focus. A different model name
        // must go through catalog resolution instead of booking the previous car.
        var objectText = Regex.Split(target, @"\b(?:vao|tu|trong|ngay|hom nay|mai|today|tomorrow|tonight|from|for|on|at)\b|(?<!\w)\d", RegexOptions.None, TimeSpan.FromMilliseconds(100))[0].Trim();
        if (!Match(objectText, @"^(?:(?:giup|ho)\s+(?:toi|minh)\s*)?(?:(?:chiec|con|xe|nay|do|vua xem|vua roi|nhe|nha|a|voi|this|that|the|car|vehicle|motorbike|motorcycle|one|it|please)\s*)*$")) return null;
        var focusIsCurrent = state.FocusVehicleId is > 0 && (state.SelectedVehicle?.Id == state.FocusVehicleId || state.ShownVehicles.Count == 0 || state.ShownVehicles.Any(vehicle => vehicle.Id == state.FocusVehicleId));
        return new(focusIsCurrent ? state.FocusVehicleId : state.ShownVehicles.Count == 1 ? state.ShownVehicles[0].Id : null);
    }

    private static string? PickupDateEdit(string text)
    {
        // Only the unsubmitted proposal is editable here. Existing booking
        // changes and policy questions must still use their business tools.
        if (Match(text, @"\b(?:don|booking|da dat|hop dong|huy|cancel|refund|phi|coc|gia|giay to)\b")) return null;
        if (!Match(text, @"\b(?:doi|chuyen|change|move|reschedule)\b") || !Match(text, @"\b(?:ngay|hom nay|mai|pickup|date|tomorrow|today)\b")) return null;
        var destination = Regex.Match(text, @"\b(?:sang|qua|to)\s+(.+)$", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        return "nhan " + (destination.Success ? destination.Groups[1].Value : text);
    }

    private static string? ReturnChoice(string text)
    {
        if (Match(text, @"^(?:giu(?: nguyen)?(?: ngay)? tra(?: cu)?|giu ngay tra cu|giu nhu cu|keep return date|old date)$")) return "keep";
        if (Match(text, @"^(?:lui(?: ngay tra)?(?: theo)?|dich(?: ngay tra)?|giu thoi luong|giu \d{1,2} ngay|van thue \d{1,2} ngay|same duration|shift both)$")) return "shift";
        return null;
    }

    public static AssistantRentalPeriod? Period(string content, DateTime acceptedAt, string locale, AssistantRentalPeriod? previous)
    {
        var text = Normalize(content);
        var today = DateOnly.FromDateTime(DateTime.SpecifyKind(acceptedAt, DateTimeKind.Utc).AddHours(7));
        if (AssistantNaturalInput.AmbiguousSlashes(text, locale) || Match(text, @"\b(?:weekend|cuoi tuan)\b")) return null;
        var dates = AssistantNaturalInput.Dates(text, today, locale, out _);
        if (dates.Count == 0)
        {
            // Keep textual order for a pickup today / return tomorrow request.
            foreach (Match relative in Regex.Matches(text, @"\b(?:sau\s+(\d{1,2})\s*ngay|(\d{1,2})\s*ngay\s*(?:toi|nua)|in\s+(\d{1,2})\s*days?|ngay kia|day after tomorrow|ngay mai|tomorrow|mai|hom nay|today|tonight)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100)))
            {
                var offset = relative.Groups.Cast<Group>().Skip(1).FirstOrDefault(group => group.Success);
                dates.Add(today.AddDays(offset != null ? int.Parse(offset.Value, CultureInfo.InvariantCulture)
                    : relative.Value is "ngay kia" or "day after tomorrow" ? 2 : relative.Value is "ngay mai" or "tomorrow" or "mai" ? 1 : 0));
            }
        }
        var clocks = Regex.Matches(text, @"(?<![\w:])(\d{1,2})(?::(\d{2})|\s*(?:h|gio)(?:\s*(\d{1,2}))?|\s*(am|pm)\b)(?!\w)", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        var duration = Regex.Match(text, @"\b(\d{1,2})\s*(?:ngay|days?)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        var returningOnly = Match(text, @"\b(?:tra|return)\b") && !Match(text, @"\b(?:nhan|pickup)\b") && dates.Count <= 1;
        var previousDays = false;
        if (dates.Count == 0 && previous != null)
        {
            if (clocks.Count == 1)
            {
                // A single clock answers the remaining endpoint, without losing
                // the other endpoint or making the customer repeat its date.
                if (!Match(text, @"\b(?:nhan|pickup)\b") && previous.StartAt is { Length: > 10 } && previous.EndAt is { Length: 10 }) returningOnly = true;
                var knownDay = returningOnly ? previous.EndAt : previous.StartAt;
                if (knownDay is { Length: >= 10 } && DateOnly.TryParseExact(knownDay[..10], "yyyy-MM-dd", out var day))
                { dates.Add(day); previousDays = true; }
            }
            else if (clocks.Count == 2 && previous.StartAt is { Length: >= 10 } && previous.EndAt is { Length: >= 10 }
                && DateOnly.TryParseExact(previous.StartAt[..10], "yyyy-MM-dd", out var pickup)
                && DateOnly.TryParseExact(previous.EndAt[..10], "yyyy-MM-dd", out var returning))
            { dates.Add(pickup); dates.Add(returning); previousDays = true; }
            else if (duration.Success && previous.StartAt is { Length: >= 10 }
                && DateOnly.TryParseExact(previous.StartAt[..10], "yyyy-MM-dd", out var pickupDay))
            { dates.Add(pickupDay); previousDays = true; }
        }
        if (dates.Count == 0) return previous;
        var startAt = returningOnly ? previous?.StartAt : dates[0].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var endAt = returningOnly ? dates[0].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : dates.Count > 1 ? dates[1].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : previousDays ? previous?.EndAt : null;
        if (previousDays && !returningOnly) startAt = previous?.StartAt;
        // Attach clocks only when the user supplied one for every stated date.
        if (clocks.Count == dates.Count)
        {
            var values = new List<string>();
            for (var index = 0; index < dates.Count; index++)
            {
                var clock = clocks[index];
                var hour = int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture);
                var minute = int.Parse(clock.Groups[2].Success ? clock.Groups[2].Value : clock.Groups[3].Success ? clock.Groups[3].Value : "0", CultureInfo.InvariantCulture);
                if (clock.Groups[4].Success)
                {
                    if (hour is < 1 or > 12) return new(startAt, endAt);
                    hour = hour % 12 + (clock.Groups[4].Value == "pm" ? 12 : 0);
                }
                if (hour > 23 || minute > 59) return new(startAt, endAt);
                values.Add($"{dates[index]:yyyy-MM-dd}T{hour:00}:{minute:00}:00+07:00");
            }
            if (returningOnly) endAt = values[0];
            else { startAt = values[0]; if (values.Count > 1) endAt = values[1]; }
        }
        if (!returningOnly && duration.Success && int.TryParse(duration.Groups[1].Value, out var days) && days > 0 && dates.Count == 1)
            endAt = dates[0].AddDays(days).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        // Calendar days are proposals; no default clock or invented return date.
        // A new pickup date invalidates an old return date unless supplied again.
        return new(startAt, endAt);
    }

    public static AssistantRentalPeriod? ProgressPeriod(AssistantBookingProgress progress)
    {
        string? Endpoint(string? date, string? time) => date == null ? null : time == null ? date : $"{date}T{time}:00+07:00";
        var start = Endpoint(progress.PickupDate, progress.PickupTime);
        var end = Endpoint(progress.ReturnDate, progress.ReturnTime);
        return start == null && end == null ? null : new(start, end);
    }

    public static string PendingField(AssistantBookingProgress progress) => progress.Issue switch
    {
        "pastPickup" => "pickupTime", "returnBeforePickup" => "returnTime", "returnDateBeforePickup" => "returnDate", "clockTarget" => "clockTarget", "returnDateChoice" => "returnDateChoice",
        _ => progress.PickupDate == null ? "pickupDate" : progress.ReturnDate == null ? "returnDate"
            : progress.PickupTime == null ? "pickupTime" : progress.ReturnTime == null ? "returnTime" : "ready"
    };

    public static AssistantBookingProgress Update(ConversationState state, long vehicleId, string content, DateTime acceptedAt, string locale, AssistantRentalPeriod? historicalPeriod)
    {
        var progress = state.BookingProgress;
        if (progress == null || progress.VehicleId != vehicleId)
        {
            progress = new() { VehicleId = vehicleId };
            // Legacy conversations can seed explicit structured periods. A newly
            // selected vehicle does not inherit another vehicle's partial form.
            if (state.BookingProgress == null && historicalPeriod != null) MergePeriod(progress, historicalPeriod);
        }
        var pending = PendingField(progress);
        var oldPickupDate = progress.PickupDate;
        var oldReturnDate = progress.ReturnDate;
        progress.Issue = null;
        var text = Normalize(content);
        var dateEdit = PickupDateEdit(text);
        if (dateEdit != null) text = dateEdit;
        if (pending == "returnDateChoice" && ReturnChoice(text) is { } choice)
        {
            if (choice == "shift")
            {
                var duration = Regex.Match(text, @"\b(\d{1,2}) ngay\b", RegexOptions.None, TimeSpan.FromMilliseconds(100));
                progress.ReturnDate = duration.Success && DateOnly.TryParseExact(progress.PickupDate, "yyyy-MM-dd", out var pickupDay)
                    ? pickupDay.AddDays(int.Parse(duration.Groups[1].Value, CultureInfo.InvariantCulture)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : progress.ProposedReturnDate;
            }
            progress.ProposedReturnDate = null;
            ValidateProgress(progress, acceptedAt);
            state.BookingProgress = progress;
            return progress;
        }
        var pickupLabel = Match(text, @"\b(?:nhan|lay|pickup|pick up)\b");
        var returnLabel = Match(text, @"\b(?:tra|return)\b");
        var clockMatches = Regex.Matches(text, @"(?<![\w:])(\d{1,2})(?::(\d{2})|\s*(?:h|gio)(?:\s*(\d{1,2}))?|\s*(am|pm)\b)(?!\w)", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        var clocks = new List<string>();
        foreach (Match clock in clockMatches)
        {
            var hour = int.Parse(clock.Groups[1].Value, CultureInfo.InvariantCulture);
            var minute = int.Parse(clock.Groups[2].Success ? clock.Groups[2].Value : clock.Groups[3].Success ? clock.Groups[3].Value : "0", CultureInfo.InvariantCulture);
            if (clock.Groups[4].Success)
            {
                if (hour is < 1 or > 12) { progress.Issue = "invalidClock"; break; }
                hour = hour % 12 + (clock.Groups[4].Value == "pm" ? 12 : 0);
            }
            if (hour > 23 || minute > 59) { progress.Issue = "invalidClock"; break; }
            clocks.Add($"{hour:00}:{minute:00}");
        }
        // Period() resolves dates using the accepted turn's Vietnam date. Prefix
        // an unlabelled clock with its pending endpoint instead of guessing again.
        var temporalText = !pickupLabel && !returnLabel && pending.StartsWith("return", StringComparison.Ordinal) ? "tra " + text
            : !pickupLabel && !returnLabel && pending.StartsWith("pickup", StringComparison.Ordinal) && clocks.Count == 1 ? "nhan " + text : text;
        var unassignedClock = pending is "ready" or "clockTarget" && !pickupLabel && !returnLabel && clocks.Count == 1
            && !Match(text, @"\b(?:today|tomorrow|hom nay|ngay mai|ngay kia)\b|\d{4}-\d{2}-\d{2}");
        var endpoints = Regex.Matches(text, @"\b(?:nhan|lay|pickup|pick up|tra|return)\b", RegexOptions.None, TimeSpan.FromMilliseconds(100));
        if (endpoints.Count > 0)
        {
            // Bind each clock/date to its own clause, never to whichever slot was
            // pending. 'lay xe 12h ... tra sau 2 ngay' supplies no return clock.
            for (var index = 0; index < endpoints.Count; index++)
            {
                var marker = endpoints[index];
                var end = index + 1 < endpoints.Count ? endpoints[index + 1].Index : text.Length;
                var isPickup = marker.Value is "nhan" or "lay" or "pickup" or "pick up";
                var clause = (isPickup ? "nhan " : "tra ") + text[(marker.Index + marker.Length)..end];
                var scoped = Period(clause, acceptedAt, locale, ProgressPeriod(progress));
                if (scoped != null) MergePeriod(progress, isPickup ? new(scoped.StartAt, null) : new(null, scoped.EndAt));
                if (scoped != null && endpoints.Count == 1 && isPickup && Match(clause, @"\b(?:trong|for)\s+\d{1,2}\s*(?:ngay|days?)\b"))
                    MergePeriod(progress, new(null, scoped.EndAt));
                if (progress.Issue == null && clocks.Count == clockMatches.Count)
                {
                    var assigned = clockMatches.Cast<Match>().Select((match, clockIndex) => (match.Index, Value: clocks[clockIndex]))
                        .Where(clock => clock.Index >= marker.Index && clock.Index < end).ToList();
                    if (assigned.Count == 1) { if (isPickup) progress.PickupTime = assigned[0].Value; else progress.ReturnTime = assigned[0].Value; }
                }
            }
        }
        else
        {
            var period = unassignedClock ? null : Period(temporalText, acceptedAt, locale, ProgressPeriod(progress));
            if (period != null) MergePeriod(progress, period);
        }
        if (endpoints.Count == 0 && progress.Issue == null && clocks.Count == 1)
        {
            if (Match(text, @"\b(?:ca hai|both|cung gio)\b")) progress.PickupTime = progress.ReturnTime = clocks[0];
            else if (returnLabel && !pickupLabel || !pickupLabel && pending.StartsWith("return", StringComparison.Ordinal)) progress.ReturnTime = clocks[0];
            else if (pickupLabel && !returnLabel || pending != "ready" && pending != "clockTarget") progress.PickupTime = clocks[0];
            else if (progress.PickupTime != clocks[0] || progress.ReturnTime != clocks[0])
            { progress.Issue = "clockTarget"; progress.ProposedTime = clocks[0]; }
        }
        else if (endpoints.Count == 0 && progress.Issue == null && clocks.Count == 2)
        { progress.PickupTime = clocks[0]; progress.ReturnTime = clocks[1]; }
        else if (progress.Issue == null && clocks.Count == 0 && progress.ProposedTime is { } proposed && pickupLabel != returnLabel)
        { if (pickupLabel) progress.PickupTime = proposed; else progress.ReturnTime = proposed; }
        if (progress.Issue != "clockTarget") progress.ProposedTime = null;
        if (oldPickupDate != progress.PickupDate && oldReturnDate == progress.ReturnDate && !returnLabel
            && DateOnly.TryParseExact(oldPickupDate, "yyyy-MM-dd", out var oldDay) && DateOnly.TryParseExact(progress.PickupDate, "yyyy-MM-dd", out var newDay)
            && DateOnly.TryParseExact(oldReturnDate, "yyyy-MM-dd", out var oldEnd))
        {
            progress.ProposedReturnDate = oldEnd.AddDays(newDay.DayNumber - oldDay.DayNumber).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            progress.Issue = "returnDateChoice";
        }
        if (pending == "returnDateChoice" && progress.Issue == null && progress.ProposedReturnDate != null)
        {
            if ((returnLabel || !pickupLabel && pending.StartsWith("return", StringComparison.Ordinal))
                && Match(text, @"\b(?:hom nay|ngay mai|ngay kia|today|tomorrow)\b|\d{4}-\d{2}-\d{2}|\d{1,2}/\d{1,2}")) progress.ProposedReturnDate = null;
            else progress.Issue = "returnDateChoice";
        }
        ValidateProgress(progress, acceptedAt);
        state.BookingProgress = progress;
        return progress;

    }

    public static void ValidateProgress(AssistantBookingProgress progress, DateTime acceptedAt)
    {
        if (DateOnly.TryParseExact(progress.PickupDate, "yyyy-MM-dd", out var first) && DateOnly.TryParseExact(progress.ReturnDate, "yyyy-MM-dd", out var last) && last < first)
        { progress.Issue = "returnDateBeforePickup"; return; }
        if (!DateTimeOffset.TryParse(ProgressPeriod(progress)?.StartAt is { Length: > 10 } start ? start : null, out var pickup)) return;
        if (pickup.UtcDateTime <= DateTime.SpecifyKind(acceptedAt, DateTimeKind.Utc)) progress.Issue = "pastPickup";
        else if (DateTimeOffset.TryParse(ProgressPeriod(progress)?.EndAt is { Length: > 10 } end ? end : null, out var returning) && returning <= pickup)
            progress.Issue = "returnBeforePickup";
    }

    public static void MergePeriod(AssistantBookingProgress progress, AssistantRentalPeriod period)
    {
        Read(period.StartAt, true); Read(period.EndAt, false);
        void Read(string? value, bool pickup)
        {
            string? date = null, time = null;
            if (value is { Length: 10 } && DateOnly.TryParseExact(value, "yyyy-MM-dd", out var day)) date = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            else if (value is { Length: > 10 } && DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var instant))
            {
                var local = instant.ToOffset(TimeSpan.FromHours(7));
                date = local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture); time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
            }
            if (date == null) return;
            if (pickup) { progress.PickupDate = date; if (time != null) progress.PickupTime = time; }
            else { progress.ReturnDate = date; if (time != null) progress.ReturnTime = time; }
        }
    }

    public static AssistantAnswer Answer(AssistantToolResult detail, AssistantRentalPeriod? period, string locale, AssistantBookingProgress? progress = null, bool continued = false)
    {
        var data = detail.Data;
        string? Field(string name) => data.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        var name = AssistantVehicleOverview.Name(Field("brandName"), Field("modelName"), Field("variantName"));
        if (name.Length == 0) name = locale == "en" ? "this vehicle" : "xe này";
        if (progress == null)
        {
            progress = new() { VehicleId = data.GetProperty("id").GetInt64() };
            if (period != null) MergePeriod(progress, period);
        }
        var answer = Describe(progress, name, locale, continued);
        // Intermediate slot replies need no repeated catalog card.
        var cardData = System.Text.Json.Nodes.JsonNode.Parse(data.GetRawText())!.AsObject();
        cardData.Remove("description"); cardData.Remove("features");
        var card = detail with { Data = JsonSerializer.SerializeToElement(cardData) };
        return answer with { Cards = continued && answer.ReasonCode != "BOOKING_READY" ? [] : [card], BusinessEvidence = [detail] };
    }

    internal static AssistantAnswer FormAnswer(ConversationState state, string locale) =>
        Describe(state.BookingProgress!, state.SelectedVehicle!.Name, locale, true);

    private static AssistantAnswer Describe(AssistantBookingProgress progress, string name, string locale, bool continued)
    {
        var en = locale == "en";
        var field = PendingField(progress);
        var complete = field == "ready" && progress.Issue == null;
        var question = field switch {
            "pickupDate" => en ? "What pickup date would you like?" : "Bạn muốn nhận xe vào ngày nào?",
            "returnDate" => en ? "What return date would you like?" : "Bạn muốn trả xe vào ngày nào?",
            "pickupTime" => en ? "What pickup time would you like?" : "Bạn muốn nhận xe lúc mấy giờ?",
            "returnTime" => en ? "What return time would you like?" : "Bạn muốn trả xe lúc mấy giờ?",
            "clockTarget" => en ? "Would you like to change the pickup time or the return time?" : "Bạn muốn đổi giờ nhận hay giờ trả xe?",
            "returnDateChoice" => en ? $"Keep the return date {progress.ReturnDate}, or move it to {progress.ProposedReturnDate} to keep the rental duration?"
                : $"Bạn muốn giữ ngày trả {progress.ReturnDate}, hay lùi sang {progress.ProposedReturnDate} để giữ thời lượng thuê?",
            _ => "" };
        var issue = progress.Issue switch {
            "pastPickup" => en ? "The pickup time has already passed. Please choose a future time. " : "Giờ nhận xe đã qua. Bạn chọn thời gian nhận trong tương lai nhé. ",
            "returnBeforePickup" or "returnDateBeforePickup" => en ? "Return must be after pickup. " : "Thời gian trả xe cần sau thời gian nhận xe. ",
            "invalidClock" => en ? "Please use a valid time, for example 12:00 or 14:30. " : "Giờ chưa hợp lệ. Bạn nhập giờ như 12:00 hoặc 14:30 nhé. ", _ => "" };
        var summary = Summary(progress, name, locale);
        var next = en ? "Use Quick booking to review these details, check availability and get a quote before confirming."
            : "Bạn bấm Đặt xe nhanh để kiểm tra lịch trống và báo giá theo lịch này trước khi xác nhận nhé.";
        var content = summary + "\n\n" + issue + (complete ? next : question + (!continued ? "\n\n" + next : ""));
        return new(content, [], [], []) { Outcome = complete ? "answered" : "clarification",
            ReasonCode = complete ? "BOOKING_READY" : "BOOKING_DETAILS_REQUIRED",
            RentalPeriod = ProgressPeriod(progress), PolicyVerified = true };
    }

    // Customer requirements, not a claim that availability, delivery or a booking is confirmed.
    public static string Summary(AssistantBookingProgress progress, string name, string locale)
    {
        var en = locale == "en";
        string When(string? date, string? time) => date == null ? (en ? "date not chosen" : "chưa chọn ngày") + (time == null ? "" : ", " + time)
            : (DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day) ? day.ToString(en ? "yyyy-MM-dd" : "dd/MM/yyyy", CultureInfo.InvariantCulture) : date)
                + (time == null ? en ? " (time not chosen)" : " (chưa chọn giờ)" : " " + time);
        var summary = en ? $"{name}\nPickup: {When(progress.PickupDate, progress.PickupTime)}\nReturn: {When(progress.ReturnDate, progress.ReturnTime)}"
            : $"{name}\nNhận xe: {When(progress.PickupDate, progress.PickupTime)}\nTrả xe: {When(progress.ReturnDate, progress.ReturnTime)}";
        if (progress.PickupMode == "self_pickup") summary += en ? "\nCollection: self pickup" : "\nNhận xe: tự đến nhận";
        if (progress.PickupMode == "delivery" && !string.IsNullOrWhiteSpace(progress.PickupAddress))
            summary += (en ? "\nRequested delivery address: " : "\nĐịa chỉ yêu cầu giao xe: ") + progress.PickupAddress;
        if (!string.IsNullOrWhiteSpace(progress.ReturnAddress))
            summary += (en ? "\nRequested return address: " : "\nĐịa chỉ yêu cầu trả xe: ") + progress.ReturnAddress;
        return summary;
    }

    public static AssistantAnswer ChooseVehicle(string locale) => new(locale == "en"
        ? "Which vehicle would you like to book? Choose a vehicle card or tell me its name."
        : "Bạn muốn đặt chiếc xe nào? Bạn chọn thẻ xe hoặc cho mình biết tên xe nhé.", [], [], [])
        { Outcome = "clarification", ReasonCode = "BOOKING_VEHICLE_REQUIRED" };
}
