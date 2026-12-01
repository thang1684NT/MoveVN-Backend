using MoveVN.Domain.Entities;

namespace MoveVN.Application.Modules.Bookings.Services;

public sealed record LateReturnSurchargeResult(
    decimal UnitPrice,
    decimal Quantity,
    string CalculationMethod,
    decimal Amount);

public static class LateReturnSurchargeCalculator
{
    public static LateReturnSurchargeResult? Calculate(
        Booking booking,
        DateTime actualReturnAt,
        BookingSurchargeTerm term)
    {
        ArgumentNullException.ThrowIfNull(booking);
        ArgumentNullException.ThrowIfNull(term);

        var lateHours = (actualReturnAt - booking.EndDate).TotalHours;
        if (lateHours <= 0d)
            return null;

        var grace = term.LateGraceHours ?? 0m;
        var excessHours = Math.Max(lateHours - (double)grace, 0d);
        if (excessHours <= 0d)
            return null;

        decimal unitPrice;
        decimal quantity;
        string calculationMethod;

        // The threshold uses total lateness; grace only discounts hourly charges.
        // Once exceeded, charge whole 24-hour days, including any partial day.
        if (term.LateDailyRate.HasValue && term.LateDayThresholdHours is > 0m
            && lateHours > (double)term.LateDayThresholdHours.Value)
        {
            unitPrice = term.LateDailyRate.Value;
            quantity = Math.Max(Math.Ceiling((decimal)lateHours / 24m), 1m);
            calculationMethod = "PerDayLate";
        }
        else if (term.CalculationMethod.Equals("PerHour", StringComparison.OrdinalIgnoreCase) && term.UnitPrice > 0m)
        {
            unitPrice = term.UnitPrice;
            quantity = Math.Round((decimal)excessHours, 2);
            calculationMethod = "PerHour";
        }
        else
        {
            unitPrice = term.UnitPrice;
            quantity = Math.Max(Math.Ceiling((decimal)excessHours / 24m), 1m);
            calculationMethod = "PerDay";
        }

        var amount = unitPrice * quantity;
        if (term.MaxAmount.HasValue)
            amount = Math.Min(amount, term.MaxAmount.Value);
        if (amount <= 0m)
            return null;

        return new LateReturnSurchargeResult(unitPrice, quantity, calculationMethod, amount);
    }
}
