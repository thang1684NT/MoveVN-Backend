using MoveVN.Application.Common.Models;

namespace MoveVN.Application.Modules.Owner.Analytics;

public sealed class OwnerAnalyticsBreakdown
{
    public OwnerCashBreakdown? Cash { get; init; }
    public PagedResult<OwnerBookingFinancials>? Bookings { get; init; }
    public IReadOnlyList<OwnerPromotionFinancials>? Promotions { get; init; }
    public OwnerCancellationBreakdown? Cancellations { get; init; }
}

public sealed record OwnerCancellationBreakdown(decimal TotalIncome, PagedResult<OwnerCancellationBooking> Bookings);
public sealed record OwnerCancellationBooking(long Id, string BookingCode, long VehicleId, string VehicleName,
    string LicensePlate, DateTime LastRecordedAt, decimal Compensation, decimal WalletSurcharge,
    decimal ExternalSurcharge, decimal Adjustments, IReadOnlyList<OwnerCancellationTransaction> Transactions)
{
    public decimal TotalIncome => Compensation + WalletSurcharge + ExternalSurcharge + Adjustments;
}
public sealed record OwnerCancellationTransaction(DateTime RecordedAt, string Type, decimal Amount);

public sealed record OwnerCashBreakdown(decimal BaseRental, decimal DepositPaid, decimal DepositHeld,
    IReadOnlyList<OwnerCashPoint> Trend);

public sealed record OwnerCashPoint(string Period, decimal BaseRental, decimal DepositPaid);

public sealed record OwnerTripRevenue(decimal Rental, decimal PlatformFee, decimal DirectRental,
    decimal WalletSurcharge, decimal ExternalSurcharge)
{
    public decimal Surcharge => WalletSurcharge + ExternalSurcharge;
    public decimal Direct => DirectRental + ExternalSurcharge;
    public decimal BeforeFee => Rental + Surcharge;
    public decimal AfterFee => BeforeFee - PlatformFee;
    public decimal WalletRental => Rental - DirectRental - PlatformFee;
    public decimal Wallet => WalletRental + WalletSurcharge;
}

public sealed record OwnerBookingFinancials(long Id, string BookingCode, long VehicleId, DateTime CreatedAt,
    DateTime StartDate, DateTime EndDate, string Status, decimal BasePrice, decimal TotalAmount,
    decimal DepositRequired, decimal DepositPaid, decimal DepositHeld, decimal SecurityDeposit, decimal DirectPlanned,
    decimal? DirectReceived, decimal WalletIncome, decimal WalletSurcharge, decimal ExternalSurcharge,
    string? PromotionCode, decimal PromotionDiscount, decimal? OwnerShare, decimal? PlatformShare, decimal SponsorIncome,
    decimal PlatformFee)
{
    public OwnerTripRevenue Revenue => new(TotalAmount, PlatformFee, DirectPlanned, WalletSurcharge, ExternalSurcharge);
    public decimal TripRevenue => Revenue.BeforeFee;
    public decimal DirectTotalReceived => (DirectReceived ?? 0m) + ExternalSurcharge;
    public decimal TotalReceived => WalletIncome + DirectTotalReceived;
}

public sealed record OwnerPromotionFinancials(long PromotionId, string Name, string Code, int Trips,
    decimal Discount, decimal OwnerShare, decimal PlatformShare);
