using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public partial class ContractServiceTests
{
    [Fact]
    public async Task CreateContract_PreservesSavedSystemSourceAndRates_WhenVehiclePriceChanges()
    {
        var (db, service, _, _, _, _) = CreateService();
        var booking = await db.Bookings.SingleAsync(b => b.Id == BookingId);
        db.BookingSurchargeTerms.AddRange(BookingSurchargeTerms.Snapshot(booking, []));
        await db.SaveChangesAsync();
        (await db.Vehicles.SingleAsync()).PricePerDay = 9_000_000m;
        await db.SaveChangesAsync();

        var contract = await service.CreateAsync(BookingId, OwnerId);
        var term = Snapshot(contract)!.SurchargeTerms.Single();
        term.PolicySource.Should().Be("System");
        term.UnitPrice.Should().Be(50_000m);
        term.LateDailyRate.Should().Be(500_000m);
        term.DisplayDescription.Should().Contain("mặc định của MoveVN")
            .And.Contain("50.000 VNĐ/giờ").And.Contain("500.000 VNĐ/ngày");
    }

    [Fact]
    public async Task CreateContract_OldBookingWithoutTerms_DoesNotAddDefaultRetroactively()
    {
        var (_, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        Snapshot(contract)!.SurchargeTerms.Should().BeEmpty();
    }
}
