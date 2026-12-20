using System.Globalization;

namespace MoveVN.Application.Common;

/// <summary>Calendar boundaries and display helpers for Vietnam time (UTC+7); timestamps remain UTC in storage.</summary>
public static class VietnamTime
{
    public static readonly TimeSpan Offset = TimeSpan.FromHours(7);

    public static DateTime StartOfDayUtc(DateOnly date)
        => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);

    public static DateTime ToVietnam(DateTime utc)
        => (utc.Kind == DateTimeKind.Local ? utc.ToUniversalTime() : utc).Add(Offset);

    public static DateOnly Date(DateTime utc) => DateOnly.FromDateTime(ToVietnam(utc));

    public static string FormatDate(DateTime utc)
        => ToVietnam(utc).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    public static string FormatDateTime(DateTime utc)
        => ToVietnam(utc).ToString("HH:mm:ss, dd/MM/yyyy", CultureInfo.InvariantCulture);
}
