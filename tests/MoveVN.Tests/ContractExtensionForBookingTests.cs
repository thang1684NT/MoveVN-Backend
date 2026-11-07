using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using Xunit;

namespace MoveVN.Tests;

public partial class ContractServiceTests
{
    [Fact]
    public async Task CancelPendingExtensionForBooking_FindsPendingExtension_AndRevertsBooking()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 3, OwnerId);
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionForBookingAsync(BookingId, "Khách hủy booking khi gia hạn chưa ký");

        cancelled.Should().BeTrue();
        (await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == extension.Id)).Status.Should().Be(ContractStatus.Cancelled);
        (await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id)).Status.Should().Be(ContractStatus.Active);
        var booking = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        booking.EndDate.Should().Be(new DateTime(2026, 10, 3, 18, 0, 0));
        booking.TotalDays.Should().Be(3);
        booking.TotalAmount.Should().Be(1_575_000m);
    }

    [Fact]
    public async Task CancelPendingExtensionForBooking_ReturnsFalse_WhenNoPendingExtension()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionForBookingAsync(BookingId, "Khách hủy booking");

        cancelled.Should().BeFalse();
        (await context.Contracts.AsNoTracking().FirstAsync(c => c.Id == contract.Id)).Status.Should().Be(ContractStatus.Active);
    }

    [Fact]
    public async Task CancelPendingExtensionForBooking_WithPaidWalletTopUp_RefundsTopUpAndRestoresEscrow()
    {
        var (context, service, _, _, _, _) = CreateService();
        context.Wallets.Add(new Wallet { Id = 1, UserId = CustomerId, Balance = 1_000_000m, TotalEarned = 0, TotalSpent = 0 });
        await context.SaveChangesAsync();

        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 2, OwnerId);
        (await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId)).EscrowAmount.Should().Be(450_000m);
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionForBookingAsync(BookingId, "Khách hủy booking khi gia hạn chưa ký");

        cancelled.Should().BeTrue();
        var booking = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        booking.EscrowAmount.Should().Be(300_000m);
        (await context.Wallets.AsNoTracking().FirstAsync(w => w.UserId == CustomerId)).Balance.Should().Be(1_000_000m);
        var topUp = await context.Payments.AsNoTracking().FirstAsync(p => p.BookingId == BookingId && p.Type == "BookingDepositTopUp");
        topUp.Status.Should().Be("Refunded");
        topUp.RefundedAmount.Should().Be(150_000m);
        _ = extension;
    }

    [Fact]
    public async Task CancelPendingExtensionForBooking_WithCompensatedHours_KeepsCompensationOnRestoredEndDate()
    {
        var (context, service, _, _, _, _) = CreateService();
        var contract = await service.CreateAsync(BookingId, OwnerId);
        contract.Status = ContractStatus.Active;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var booking = await context.Bookings.SingleAsync(b => b.Id == BookingId);
        booking.LatePickupCompensatedAt = new DateTime(2026, 10, 3, 12, 0, 0);
        booking.LatePickupCompensationHours = 2m;
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        await PreparePaidBookingForExtensionAsync(context);
        var extension = await service.CreateExtensionAsync(contract.Id, 3, OwnerId);
        context.ChangeTracker.Clear();

        var cancelled = await service.CancelPendingExtensionForBookingAsync(BookingId, "Khách hủy booking khi gia hạn chưa ký");

        cancelled.Should().BeTrue();
        var restored = await context.Bookings.AsNoTracking().FirstAsync(b => b.Id == BookingId);
        restored.EndDate.Should().Be(new DateTime(2026, 10, 3, 20, 0, 0));
        restored.LatePickupCompensationHours.Should().Be(2m);
        restored.LatePickupCompensatedAt.Should().NotBeNull();
        _ = extension;
    }
}
