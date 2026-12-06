using System.Globalization;
using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public static class BookingSurchargeTerms
{
    // Called only when creating a booking. Existing bookings keep their saved terms.
    public static List<BookingSurchargeTerm> Snapshot(Booking booking, IEnumerable<VehicleSurchargePolicy> policies)
    {
        var now = DateTime.UtcNow;
        var terms = policies.Where(p => p.IsActive).Select(policy => new BookingSurchargeTerm
        {
            BookingId = booking.Id, VehicleId = booking.VehicleId,
            VehicleSurchargePolicyId = policy.Id, PolicySource = "Owner",
            FeeType = policy.FeeType, Name = policy.Name, Description = policy.Description,
            CalculationMethod = policy.CalculationMethod, UnitPrice = policy.UnitPrice,
            IncludedKm = policy.IncludedKm, AllowanceScope = policy.AllowanceScope,
            LateGraceHours = policy.LateGraceHours, LateDayThresholdHours = policy.LateDayThresholdHours,
            LateDailyRate = policy.LateDailyRate, MaxAmount = policy.MaxAmount, CreatedAt = now
        }).ToList();

        if (!terms.Any(t => t.FeeType.Equals("LateReturn", StringComparison.OrdinalIgnoreCase)))
        {
            if (booking.TotalDays <= 0 || booking.BasePrice < 0)
                throw new ArgumentException("Booking must have a valid rental price and duration.", nameof(booking));

            // BasePrice is the agreed rental subtotal, before promotions, delivery and platform fees.
            var dailyRate = Math.Round(booking.BasePrice / booking.TotalDays, 0, MidpointRounding.AwayFromZero);
            var hourlyRate = Math.Round(dailyRate * 0.1m, 0, MidpointRounding.AwayFromZero);
            terms.Add(new BookingSurchargeTerm
            {
                BookingId = booking.Id, VehicleId = booking.VehicleId, PolicySource = "System",
                FeeType = "LateReturn", Name = "Phí trả trễ",
                Description = $"Căn cứ: tiền thuê xe / số ngày đã chốt = {dailyRate.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"))} VNĐ/ngày, trước giảm giá, không gồm phí dịch vụ và giao xe. Phí giờ = 10% giá ngày; đơn giá làm tròn đến đồng.",
                CalculationMethod = "PerHour", UnitPrice = hourlyRate,
                LateGraceHours = 1m, LateDayThresholdHours = 6m, LateDailyRate = dailyRate,
                MaxAmount = null, CreatedAt = now
            });
        }
        return terms;
    }
}
