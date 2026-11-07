namespace MoveVN.Application.Common;

/// <summary>Calendar boundaries used by Vietnam-facing filters; timestamps remain UTC in storage.</summary>
public static class VietnamTime
{
    public static DateTime StartOfDayUtc(DateOnly date)
        => date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-7);

    public static DateOnly Date(DateTime utc) => DateOnly.FromDateTime(utc.AddHours(7));
}
