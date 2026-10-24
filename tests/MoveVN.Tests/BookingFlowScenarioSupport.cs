using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Each named scenario is independently discoverable with --filter BookingFlow_.
// EF InMemory verifies service decisions and persisted records, not SQL rollback.
public partial class BookingServiceStaffCheckInTests
{
    private static async Task<(BookingSurcharge Target, BookingSurcharge Unrelated, BookingSurcharge OtherBooking)>
        SeedFlowSurchargesAsync(MoveVN.Infrastructure.Persistence.AppDbContext db, string feeType, string feeState)
    {
        var target = new BookingSurcharge
        {
            BookingId = BookingId,
            FeeType = feeType,
            Name = "Handover surcharge",
            BookingSurchargeTermId = 701,
            CalculationMethod = "Fixed",
            UnitPrice = 37_500m,
            Quantity = 1m,
            Amount = 37_500m,
            Status = feeState,
            EvidenceNote = "Inspection evidence",
            CreatedBy = OwnerId,
        };
        var unrelated = new BookingSurcharge
        {
            BookingId = BookingId,
            FeeType = "TrafficFine",
            Amount = 10_000m,
            Status = "Unpaid",
            EvidenceNote = "Separate fine review",
        };
        var otherBooking = new BookingSurcharge
        {
            BookingId = 900001,
            FeeType = "Custom",
            Amount = 45_000m,
            Status = "ExternalPending",
        };
        db.BookingSurcharges.AddRange(target, unrelated, otherBooking);
        await db.SaveChangesAsync();
        return (target, unrelated, otherBooking);
    }
}
