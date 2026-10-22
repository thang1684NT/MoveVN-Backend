using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class BookingWalletServiceTests
{
    [Fact]
    public async Task CheckoutRevision_StaleReportWriterCannotOverwriteAnotherRevision()
    {
        var name = Guid.NewGuid().ToString();
        using var first = CreateContext(name); using var second = CreateContext(name);
        first.InspectionReports.Add(new InspectionReport { Id = 990, BookingId = 1, Type = "CheckOut", Version = 1 });
        await first.SaveChangesAsync();
        var stale = await second.InspectionReports.SingleAsync();
        var live = await first.InspectionReports.SingleAsync();
        live.Version = 2; live.OdometerKm = 1200; await first.SaveChangesAsync();
        stale.Version = 2; stale.OdometerKm = 1100;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        (await first.InspectionReports.AsNoTracking().SingleAsync()).OdometerKm.Should().Be(1200);
    }

    [Fact]
    public async Task CheckoutDecision_ConcurrentPartyAcceptanceCannotLoseTheFirstAcceptance()
    {
        var name = Guid.NewGuid().ToString();
        using var first = CreateContext(name); using var second = CreateContext(name);
        var stamp = DateTime.UtcNow;
        first.Disputes.Add(new Dispute { Id = 991, BookingId = 1, UpdatedAt = stamp }); await first.SaveChangesAsync();
        var stale = await second.Disputes.SingleAsync();
        var live = await first.Disputes.SingleAsync();
        live.CustomerAccepted = true; live.UpdatedAt = stamp.AddSeconds(1); await first.SaveChangesAsync();
        stale.OwnerAccepted = true; stale.UpdatedAt = stamp.AddSeconds(2);
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => second.SaveChangesAsync());
        (await first.Disputes.AsNoTracking().SingleAsync()).CustomerAccepted.Should().BeTrue();
    }
}
