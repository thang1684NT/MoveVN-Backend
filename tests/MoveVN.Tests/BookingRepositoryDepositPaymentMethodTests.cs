using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;
using Xunit;

namespace MoveVN.Tests;

/// <summary>
/// Phương thức thanh toán cọc ("PayOS"/"Wallet") được lấy từ giao dịch BookingDeposit
/// hoàn tất gần nhất trong bảng Payments, phục vụ hiển thị "Chi tiết chi phí".
/// </summary>
public class BookingRepositoryDepositPaymentMethodTests
{
    private const long BookingId = 701;
    private const long PayerId = 461;

    private static (BookingRepository Repo, AppDbContext Context) CreateRepo()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        var context = new AppDbContext(options);
        return (new BookingRepository(context), context);
    }

    private static Payment PaidDeposit(string gateway, DateTime? paidAt = null) => new()
    {
        BookingId = BookingId,
        PayerId = PayerId,
        Type = "BookingDeposit",
        Amount = 300_000m,
        Gateway = gateway,
        Status = PaymentStatus.Paid,
        PaidAt = paidAt ?? DateTime.UtcNow,
    };

    [Fact]
    public async Task GetDepositPaymentMethodAsync_ReturnsLatestPaidDepositGateway()
    {
        var (repo, ctx) = CreateRepo();
        ctx.Payments.AddRange(
            PaidDeposit("Wallet", DateTime.UtcNow.AddHours(-2)),
            PaidDeposit("PayOS", DateTime.UtcNow.AddHours(-1)));
        await ctx.SaveChangesAsync();

        (await repo.GetDepositPaymentMethodAsync(BookingId)).Should().Be("PayOS");
    }

    [Fact]
    public async Task GetDepositPaymentMethodAsync_IgnoresPendingAndNonDepositPayments()
    {
        var (repo, ctx) = CreateRepo();
        ctx.Payments.AddRange(
            new Payment
            {
                BookingId = BookingId, PayerId = PayerId, Type = "BookingDeposit",
                Amount = 300_000m, Gateway = "PayOS", Status = PaymentStatus.Pending,
            },
            new Payment
            {
                BookingId = BookingId, PayerId = PayerId, Type = "BookingDepositTopUp",
                Amount = 100_000m, Gateway = "PayOS", Status = PaymentStatus.Paid, PaidAt = DateTime.UtcNow,
            });
        await ctx.SaveChangesAsync();

        (await repo.GetDepositPaymentMethodAsync(BookingId)).Should().BeNull();
    }

    [Fact]
    public async Task GetDepositPaymentMethodAsync_WithoutAnyPayment_ReturnsNull()
    {
        var (repo, _) = CreateRepo();

        (await repo.GetDepositPaymentMethodAsync(BookingId)).Should().BeNull();
    }

    [Fact]
    public async Task Projection_ExposesDepositPaymentMethod()
    {
        var (_, ctx) = CreateRepo();
        ctx.Bookings.Add(new Booking
        {
            Id = BookingId,
            BookingCode = "BK-DPM",
            CustomerId = PayerId,
            OwnerId = 462,
            VehicleId = 91,
            StartDate = DateTime.UtcNow,
            EndDate = DateTime.UtcNow.AddDays(1),
            TotalDays = 1,
            BasePrice = 100m,
            DepositAmount = 30m,
            TotalAmount = 130m,
            Status = "Approved",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        });
        ctx.Payments.Add(PaidDeposit("Wallet"));
        await ctx.SaveChangesAsync();

        var response = await ctx.ToResponse(ctx.Bookings.Where(b => b.Id == BookingId)).SingleAsync();

        response.DepositPaymentMethod.Should().Be("Wallet");
    }
}
