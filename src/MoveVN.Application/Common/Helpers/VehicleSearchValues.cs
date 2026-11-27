using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Vehicles.DTOs;

namespace MoveVN.Application.Common.Helpers;

// This boundary normalizes field values, never guesses a customer's intent or
// removes a constraint. Unsupported values are validation errors, not empty cars.
public static class VehicleSearchValues
{
    private static readonly Dictionary<string, Dictionary<string, string>> values = new()
    {
        ["type"] = Vocabulary("Car|car|cars|o to|oto|xe o to|xe oto|xe hoi|automobile", "Motorbike|motorbike|motorcycle|motorcycles|xe may|moto"),
        ["fuel"] = Vocabulary("Gasoline|gasoline|gas|petrol|xang", "Diesel|diesel|dau", "Electric|electric|ev|bev|dien",
            "Hybrid|hybrid|hev", "Plug-in Hybrid|plug-in hybrid|plug in hybrid|plugin hybrid|phev|hybrid sac dien"),
        ["transmission"] = Vocabulary("Automatic|automatic|auto|at|tu dong|so tu dong", "Manual|manual|mt|so san|san", "CVT|cvt", "DCT|dct"),
        ["body"] = Vocabulary("Sedan|sedan", "SUV|suv", "Hatchback|hatchback", "Coupe|coupe", "Convertible|convertible|mui tran",
            "Wagon|wagon|estate", "Pickup|pickup|pick up|ban tai", "MPV/Minivan|mpv/minivan|mpv|minivan|mini van"),
        ["bike"] = Vocabulary("Scooter|scooter|tay ga|xe ga", "Manual|manual|xe so", "Clutch|clutch|con tay",
            "Sport|sport|sportbike|sport bike", "Cruiser|cruiser", "Adventure|adventure")
    };

    public static string Fold(string value) => Regex.Replace(new string(value.Trim().ToLowerInvariant().Replace('đ', 'd')
        .Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray()), @"\s+", " ");

    private static string CategoryKey(string value) => Regex.Replace(Regex.Replace(Regex.Replace(Fold(value), @"[_-]+", " "), @"\s*/\s*", "/"), @"\s+", " ");

    public static string? Ids(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var ids = value.Split(',', StringSplitOptions.TrimEntries);
        if (ids.Any(id => !int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number <= 0))
            throw new ValidationException(["Mã hãng xe hoặc tiện ích chưa hợp lệ."]);
        return string.Join(',', ids.Select(id => int.Parse(id, CultureInfo.InvariantCulture)).Distinct());
    }

    private static Dictionary<string, string> Vocabulary(params string[] groups)
    {
        var result = new Dictionary<string, string>();
        foreach (var group in groups)
        {
            var parts = group.Split('|');
            foreach (var alias in parts) result[CategoryKey(alias)] = parts[0];
        }
        return result;
    }

    public static string EvidencePattern(string field, string canonical, params string[] exclude)
    {
        var aliases = values[field].Where(item => item.Value == canonical && !exclude.Contains(item.Key))
            .Select(item => Regex.Escape(item.Key).Replace(@"\ ", @"[\s_-]+")).ToArray();
        return aliases.Length == 0 ? "(?!)" : @"\b(?:" + string.Join('|', aliases) + @")\b";
    }

    public static bool HasNegatedValue(string text, string field) => values[field].Values.Distinct().Any(canonical =>
        Regex.IsMatch(text, @"\b(?:khong|dung|not|no|without|dont|don't|do not)\s+(?:(?:can|muon|chon|lay|xe|so|want|need|an?|any|car|cars)\s+){0,6}"
            + EvidencePattern(field, canonical), RegexOptions.None, TimeSpan.FromMilliseconds(50)));

    public static string? Category(string? value, string field, bool expandAutomatic = false)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = new List<string>();
        foreach (var item in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!values[field].TryGetValue(CategoryKey(item), out var canonical))
                throw new ValidationException([$"Không nhận diện được bộ lọc {field}: {item}. Vui lòng chọn lại tiêu chí này."]);
            normalized.AddRange(expandAutomatic && canonical == "Automatic" ? ["Automatic", "CVT", "DCT"] : new[] { canonical });
        }
        if (normalized.Count == 0) throw new ValidationException([$"Bộ lọc {field} không hợp lệ."]);
        if (field == "type" && normalized.Distinct().Count() > 1)
            throw new ValidationException(["Vui lòng chọn một loại phương tiện cho lần tìm kiếm này."]);
        return string.Join(',', normalized.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    public static string? Seats(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var match = Regex.Match(Fold(value), @"^(>=|at least|tu|toi thieu|it nhat)?\s*(\d{1,2})\s*[-]?\s*(?:cho|ghe|seats?|seater)?$", RegexOptions.None, TimeSpan.FromMilliseconds(50));
        if (!match.Success || !int.TryParse(match.Groups[2].Value, out var count) || count is < 1 or > 50)
            throw new ValidationException(["Số chỗ phải là số từ 1 đến 50; vui lòng nói rõ số chỗ hoặc số chỗ tối thiểu."]);
        return (match.Groups[1].Success ? ">=" : "") + count.ToString(CultureInfo.InvariantCulture);
    }

    public static string? Sort(string? value) => string.IsNullOrWhiteSpace(value) ? null : Fold(value) switch
    {
        "price_asc" or "cheapest" or "gia tang dan" => "price_asc",
        "price_desc" or "most expensive" or "gia giam dan" => "price_desc",
        "rating_desc" => "rating_desc", "distance_asc" => "distance_asc",
        "newest" or "created_desc" or "default" => null,
        _ => throw new ValidationException(["Thứ tự sắp xếp chưa hợp lệ."])
    };

    public static void ValidateRange(decimal? minimum, decimal? maximum, DateTime? start, DateTime? end)
    {
        if (minimum < 0 || maximum < 0 || minimum > maximum)
            throw new ValidationException(["Khoảng giá không hợp lệ: giá tối thiểu không được lớn hơn giá tối đa."]);
        if (start.HasValue && end.HasValue && RentalAvailabilityRules.InputToUtc(end.Value) <= RentalAvailabilityRules.InputToUtc(start.Value))
            throw new ValidationException(["Ngày trả xe phải sau ngày nhận xe."]);
    }

    public static PublicVehicleAiSearchFilters Normalize(PublicVehicleAiSearchFilters filters)
    {
        filters.Type = Category(filters.Type, "type");
        filters.FuelType = Category(filters.FuelType, "fuel");
        filters.Transmission = Category(filters.Transmission, "transmission", expandAutomatic: true);
        filters.SeatCount = Seats(filters.SeatCount);
        filters.BodyType = Category(filters.BodyType, "body");
        filters.BikeType = Category(filters.BikeType, "bike");
        filters.FuelTypes = Category(filters.FuelTypes, "fuel");
        filters.Transmissions = Category(filters.Transmissions, "transmission", expandAutomatic: true);
        filters.BodyTypes = Category(filters.BodyTypes, "body");
        filters.BikeTypes = Category(filters.BikeTypes, "bike");
        filters.BrandIds = Ids(filters.BrandIds);
        filters.FeatureIds = Ids(filters.FeatureIds);
        filters.Province = filters.Province?.Trim();
        filters.District = filters.District?.Trim();
        filters.EngineCapacity = filters.EngineCapacity?.Trim();
        if (filters.StartDate.HasValue) filters.StartDate = RentalAvailabilityRules.InputToUtc(filters.StartDate.Value);
        if (filters.EndDate.HasValue) filters.EndDate = RentalAvailabilityRules.InputToUtc(filters.EndDate.Value);
        if (filters.BrandId <= 0 || filters.ModelId <= 0 || filters.AreaId <= 0)
            throw new ValidationException(["Mã hãng, dòng xe hoặc khu vực không hợp lệ."]);
        if (filters.CustomerLat.HasValue && (!double.IsFinite(filters.CustomerLat.Value) || filters.CustomerLat is < -90 or > 90)
            || filters.CustomerLng.HasValue && (!double.IsFinite(filters.CustomerLng.Value) || filters.CustomerLng is < -180 or > 180)
            || filters.RadiusKm.HasValue && (!double.IsFinite(filters.RadiusKm.Value) || filters.RadiusKm <= 0))
            throw new ValidationException(["Tọa độ hoặc bán kính tìm xe không hợp lệ."]);
        ValidateRange(filters.PriceFrom, filters.PriceTo, filters.StartDate, filters.EndDate);
        return filters;
    }
}
