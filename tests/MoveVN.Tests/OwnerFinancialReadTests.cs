using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Tests;

public partial class BookingServiceStaffCheckInTests
{
    [Fact]
    public async Task Analytics_UsesExistingSchema_AndReadsLegacyPaidFeesWithoutBackfill()
    {
        var (_, db, _) = CreateService("Completed", true, true); await using var scope = db;
        db.Model.FindEntityType(typeof(BookingDirectReceipt)).Should().BeNull();
        db.Model.FindEntityType(typeof(BookingSurchargeReceipt)).Should().BeNull();
        db.Model.FindEntityType(typeof(Booking))!.FindProperty("SettlementHoldReason").Should().BeNull();
        db.BookingSurcharges.Add(new() { BookingId = BookingId, Amount = 40000, Status = "PaidExternal" });
        await db.SaveChangesAsync();
        var receipts = await BookingFinanceHistory.ReadSurchargesAsync(db, db.Bookings.Where(x => x.OwnerId == OwnerId), default);
        receipts.Sum(x => x.Amount).Should().Be(40000);
        (await BookingFinanceHistory.SurchargeReceipts(db).CountAsync()).Should().Be(0);
        (await db.BookingSurcharges.SingleAsync()).Status.Should().Be("PaidExternal");
        db.ChangeTracker.HasChanges().Should().BeFalse();
    }

    [Fact]
    public async Task OwnerAlerts_MatchFinanceFiltersAndReturnQueue_AndExcludeOtherOwners()
    {
        var (service, db, _) = CreateService("Completed", true, true); await using var scope = db;
        var b = await db.Bookings.SingleAsync(); b.EscrowStatus = "Held";
        db.Bookings.AddRange(new Booking { Id = 52, OwnerId = OwnerId, Status = "Returning", TotalAmount = 200 },
            new Booking { Id = 53, OwnerId = OwnerId, Status = "Returned", TotalAmount = 100 },
            new Booking { Id = 54, OwnerId = 9999, Status = "Completed", TotalAmount = 1000, EscrowStatus = "Held" });
        db.BookingSurcharges.Add(new() { BookingId = 52, Status = "ExternalPending", Amount = 10 });
        await db.SaveChangesAsync();
        var alerts = await service.GetOwnerFinancialAlertsAsync(OwnerId);
        alerts.HeldBookings.Should().Be(1); alerts.OutstandingSurchargeBookings.Should().Be(1);
        var own = db.Bookings.Where(x => x.OwnerId == OwnerId);
        (await BookingListFilter.Apply(own, new() { Status = "ReturnQueue" }).Select(x => x.Id).ToListAsync()).Should().BeEquivalentTo([52L, 53L]);
        (await (await BookingListFilter.ApplyFinanceAsync(own, "SurchargeOutstanding", db)).CountAsync()).Should().Be(alerts.OutstandingSurchargeBookings);
        db.ChangeTracker.HasChanges().Should().BeFalse();
    }
}
