using MoveVN.Domain.Entities;
using MoveVN.Application.Common.Exceptions;

namespace MoveVN.Application.Modules.Bookings.Services;

public sealed record ExcessMileageResult(decimal TravelledKm, decimal IncludedKm, decimal ExcessKm, decimal Amount);

public static class ExcessMileageSurchargeCalculator
{
    public static ExcessMileageResult? Calculate(Booking booking, int? initialKm, int? finalKm, BookingSurchargeTerm? term)
    {
        if (term is null) return null;
        if (!initialKm.HasValue || !finalKm.HasValue)
            throw new ValidationException(["Cần số km nhận và trả xe để tính phụ phí vượt km."]);
        if (initialKm < 0 || finalKm < initialKm)
            throw new ValidationException(["Số km trả xe không được thấp hơn số km nhận xe."]);
        if (term.CalculationMethod != "PerKm" || term.IncludedKm is null or < 0 || term.UnitPrice < 0)
            throw new ValidationException(["Điều khoản vượt km không hợp lệ; cần đối soát trước khi checkout."]);
        var included = (decimal)term.IncludedKm.Value * (term.AllowanceScope == "PerDay" ? Math.Max(booking.TotalDays, 1) : 1);
        var travelled = (decimal)finalKm.Value - initialKm.Value;
        var excess = Math.Max(travelled - included, 0);
        var amount = excess * term.UnitPrice;
        if (term.MaxAmount.HasValue) amount = Math.Min(amount, Math.Max(term.MaxAmount.Value, 0));
        return new(travelled, included, excess, Math.Round(amount, 0, MidpointRounding.AwayFromZero));
    }
}
