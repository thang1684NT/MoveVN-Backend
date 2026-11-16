using System.Linq.Expressions;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Common;

public static class VehicleLicensePlate
{
    /// <summary>
    /// Strips every non-alphanumeric character and upper-cases the result,
    /// e.g. "43C2-072.90" and "43c2-07290" both normalize to "43C207290".
    /// </summary>
    public static string Normalize(string value)
        => new(value.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>
    /// EF-translatable filter that matches active vehicles whose license plate is the same as
    /// <paramref name="normalizedPlate"/> once common separators are removed. Rejected vehicles
    /// are ignored so owners can re-register the same physical vehicle. Keeps the duplicate
    /// check inside the database instead of loading the table into memory.
    /// </summary>
    public static Expression<Func<Vehicle, bool>> DuplicateFilter(string normalizedPlate)
        => v => v.Status != VehicleStatus.Rejected
            && v.LicensePlate
            .Replace(" ", "")
            .Replace("-", "")
            .Replace(".", "")
            .Replace("/", "")
            .ToUpper() == normalizedPlate;
}
