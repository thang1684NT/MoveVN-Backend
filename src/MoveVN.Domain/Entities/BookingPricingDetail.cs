namespace MoveVN.Domain.Entities;

public class BookingPricingDetail
{
    public long Id { get; set; }
    public long BookingId { get; set; }
    public Booking Booking { get; set; } = null!;
    public DateOnly RentalDate { get; set; }
    public decimal BasePrice { get; set; }
    public decimal DateAdjustment { get; set; }
    public decimal DemandRate { get; set; }
    public decimal DemandAdjustment { get; set; }
    public int IdleDays { get; set; }
    public decimal IdleAdjustment { get; set; }
    public decimal TotalAdjustment { get; set; }
    public decimal FinalMultiplier { get; set; }
    public decimal FinalDailyPrice { get; set; }
    public string AppliedRuleNames { get; set; } = "[]";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
