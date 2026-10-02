namespace MoveVN.Application.Modules.Bookings.Services;

/// <summary>
/// Pure delivery-pricing helpers: Haversine distance from the vehicle location
/// to the pickup point, free-radius tier, per-km fee tier and max-radius guard.
/// Kept side-effect free so it can be unit tested and mirrored on the client.
/// </summary>
public sealed record DeliveryQuote(decimal DistanceKm, decimal Fee, bool ExceedsMax);

public static class DeliveryPricing
{
    private const double EarthRadiusKm = 6371.0;

    public static double HaversineKm(double lat1, double lon1, double lat2, double lon2)
    {
        static double ToRadians(double degrees) => degrees * Math.PI / 180.0;

        var dLat = ToRadians(lat2 - lat1);
        var dLon = ToRadians(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
            + Math.Cos(ToRadians(lat1)) * Math.Cos(ToRadians(lat2))
            * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1.0, Math.Sqrt(a)));
    }

    public static DeliveryQuote Calculate(double distanceKm, decimal freeRadiusKm, decimal feePerKm, decimal maxRadiusKm)
    {
        var distance = (decimal)Math.Round(distanceKm, 1, MidpointRounding.AwayFromZero);
        if (distance > maxRadiusKm)
            return new DeliveryQuote(distance, 0m, ExceedsMax: true);
        if (distance <= freeRadiusKm)
            return new DeliveryQuote(distance, 0m, ExceedsMax: false);

        var fee = Math.Round((distance - freeRadiusKm) * feePerKm, 0, MidpointRounding.AwayFromZero);
        return new DeliveryQuote(distance, fee, ExceedsMax: false);
    }

    /// <summary>
    /// Vehicle-level settings win; any missing value falls back to the platform default.
    /// </summary>
    public static (decimal FreeKm, decimal PerKm, decimal MaxKm) EffectivePolicy(
        decimal? vehicleFreeKm,
        decimal? vehiclePerKm,
        decimal? vehicleMaxKm,
        decimal defaultFreeKm,
        decimal defaultPerKm,
        decimal defaultMaxKm)
    {
        return (
            vehicleFreeKm ?? defaultFreeKm,
            vehiclePerKm ?? defaultPerKm,
            vehicleMaxKm ?? defaultMaxKm);
    }
}
