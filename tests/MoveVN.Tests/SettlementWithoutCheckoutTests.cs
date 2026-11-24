using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Bookings.DTOs;
using MoveVN.Application.Modules.Bookings.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;
using Xunit;

namespace MoveVN.Tests;

// Booking Completed nhưng không có biên bản check-out (hệ thống tự hoàn tất sau thời
// gian chờ, hoặc dữ liệu cũ): cọc vẫn được quyết toán sau cửa sổ tranh chấp 48h,
// không kẹt vô thời hạn. Cửa sổ 48h tính theo CompletedAt, rồi lịch sử trạng thái,
// rồi lần cập nhật gần nhất khi thiếu cả hai.
public partial class BookingServiceStaffCheckInTests
{
    private static async Task CompleteHeldWithoutCheckoutAsync(AppDbContext db, DateTime? completedAt)
    {
        var booking = await db.Bookings.SingleAsync();
        booking.Status = "Completed";
        booking.CompletedAt = completedAt;
        booking.EscrowStatus = "Held";
        booking.EscrowHeldAt = DateTime.UtcNow.AddDays(-5);
        booking.StartDate = DateTime.UtcNow.AddDays(-5);
        booking.EndDate = DateTime.UtcNow.AddDays(-2);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task RequestSettlement_CompletedWithoutCheckout_AfterWindow_ReleasesEscrow()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        await CompleteHeldWithoutCheckoutAsync(db, DateTime.UtcNow.AddHours(-72));

        var response = await service.RequestSettlementAsync(BookingId, OwnerId);

        response.Status.Should().Be("Completed");
        wallet.EscrowReleaseCalls.Should().Be(1);
        wallet.SurchargeCollectionCalls.Should().Be(1);
        (await db.InspectionReports.CountAsync(r => r.Type == "CheckOut")).Should().Be(0);
    }

    [Fact]
    public async Task RequestSettlement_CompletedWithoutCheckout_WithinWindow_HoldsEscrow()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        await CompleteHeldWithoutCheckoutAsync(db, DateTime.UtcNow.AddHours(-10));

        var error = await Assert.ThrowsAsync<ValidationException>(() => service.RequestSettlementAsync(BookingId, OwnerId));

        error.Errors.Should().Contain(e => e.Contains("48 giờ"));
        wallet.EscrowReleaseCalls.Should().Be(0);
    }

    [Fact]
    public async Task RequestSettlement_CompletedWithoutCheckout_LegacyNoCompletedAt_UsesHistoryAnchor()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        var booking = await db.Bookings.SingleAsync();
        booking.Status = "Completed";
        booking.CompletedAt = null;
        booking.EscrowStatus = "Held";
        booking.StartDate = DateTime.UtcNow.AddDays(-5);
        await db.BookingStatusHistory.AddAsync(new BookingStatusHistory
        {
            BookingId = booking.Id,
            FromStatus = "Returned",
            ToStatus = "Completed",
            CreatedAt = DateTime.UtcNow.AddHours(-72),
        });
        await db.SaveChangesAsync();

        var response = await service.RequestSettlementAsync(BookingId, OwnerId);

        response.Status.Should().Be("Completed");
        wallet.EscrowReleaseCalls.Should().Be(1);
    }

    [Fact]
    public async Task AutoRelease_CompletedHeldWithoutCheckout_AfterWindow_ReleasesEscrow()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        await CompleteHeldWithoutCheckoutAsync(db, DateTime.UtcNow.AddHours(-72));

        var released = await service.AutoReleaseCompletedEscrowAsync(50);

        released.Should().Be(1);
        wallet.EscrowReleaseCalls.Should().Be(1);
    }

    [Fact]
    public async Task AutoRelease_CompletedHeldWithoutCheckout_WithinWindow_HoldsEscrow()
    {
        var wallet = new FakeDisputeBookingWalletService();
        var (service, db, _) = CreateService("Completed", true, true, seedCheckOut: false, wallet: wallet);
        await using var database = db;
        await CompleteHeldWithoutCheckoutAsync(db, DateTime.UtcNow.AddHours(-10));

        var released = await service.AutoReleaseCompletedEscrowAsync(50);

        released.Should().Be(0);
        wallet.EscrowReleaseCalls.Should().Be(0);
        var booking = await db.Bookings.AsNoTracking().SingleAsync();
        booking.EscrowStatus.Should().Be("Held");
    }
}
