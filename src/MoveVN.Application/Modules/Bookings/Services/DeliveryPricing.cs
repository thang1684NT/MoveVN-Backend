using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

/// <summary>
/// Pure delivery-pricing helpers: Haversine distance from the vehicle location
/// to the pickup point, free-radius tier, per-km fee tier and max-radius guard.
/// Kept side-effect free so it can be unit tested and mirrored on the client.
/// </summary>
public sealed record DeliveryQuote(decimal DistanceKm, decimal Fee, bool ExceedsMax)
{
    public decimal? FreeRadiusKm { get; init; }
    public decimal? FeePerKm { get; init; }
    public decimal? MaxRadiusKm { get; init; }
}

public static class DeliveryPricing
{
    private const double EarthRadiusKm = 6371.0;

    /// <summary>Shared by ordinary booking and assistant quotes. Null preserves
    /// the ordinary booking's legacy handling of an unlocated vehicle; callers
    /// requiring a verified delivery fee must reject that result.</summary>
    public static async Task<DeliveryQuote?> ResolveAsync(Vehicle vehicle, decimal? latitude, decimal? longitude,
        ISystemConfigService configs, CancellationToken ct, bool returnPoint = false)
    {
        var point = returnPoint ? "trả" : "nhận";
        if (!latitude.HasValue || !longitude.HasValue)
            throw new ValidationException([$"Vui lòng chọn địa chỉ {point} xe từ danh sách gợi ý để xác định khoảng cách giao xe."]);
        if (latitude is < -90 or > 90 || longitude is < -180 or > 180)
            throw new ValidationException([$"Tọa độ điểm {point} xe không hợp lệ."]);
        if (!vehicle.Latitude.HasValue || !vehicle.Longitude.HasValue) return null;
        var policy = EffectivePolicy(vehicle.DeliveryFreeRadiusKm, vehicle.DeliveryFeePerKm, vehicle.DeliveryMaxRadiusKm,
            await configs.GetDecimalAsync(SystemConfigKeys.DeliveryFreeRadiusKm, 5m, ct),
            await configs.GetDecimalAsync(SystemConfigKeys.DeliveryFeePerKm, 10000m, ct),
            await configs.GetDecimalAsync(SystemConfigKeys.DeliveryMaxRadiusKm, 50m, ct));
        var raw = HaversineKm((double)vehicle.Latitude.Value, (double)vehicle.Longitude.Value, (double)latitude.Value, (double)longitude.Value);
        var quote = Calculate(raw, policy.FreeKm, policy.PerKm, policy.MaxKm);
        if (quote.ExceedsMax)
            throw new ValidationException([$"Điểm {point} xe cách vị trí xe {quote.DistanceKm:N1} km, vượt quá phạm vi {(returnPoint ? "nhận" : "giao")} xe ({policy.MaxKm:N0} km). Vui lòng chọn địa điểm {point} gần hơn."]);
        return quote with { FreeRadiusKm = policy.FreeKm, FeePerKm = policy.PerKm, MaxRadiusKm = policy.MaxKm };
    }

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
