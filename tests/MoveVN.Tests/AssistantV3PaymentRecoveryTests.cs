using System.Linq.Expressions;
using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Bookings.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

public class AssistantV3PaymentRecoveryTests
{
    [Fact]
    public async Task Lost_provider_response_reuses_durable_order_without_cancellation_or_duplicate_call()
    {
        var payments = new List<Payment>(); var providerCalls = 0;
        var booking = new Booking { Id = 71, CustomerId = 1, VehicleId = 7, Status = "Approved", DepositAmount = 200000,
            StartDate = DateTime.UtcNow.AddDays(2), EndDate = DateTime.UtcNow.AddDays(3), BookingCode = "B71" };
        var repo = Proxy<IPaymentRepository>((m,a) => m.Name switch {
            "FindAsync" => Task.FromResult<IReadOnlyList<Payment>>(payments.Where(((Expression<Func<Payment,bool>>)a![0]!).Compile()).ToList()),
            "AddAsync" => Add((Payment)a![0]!), _ => throw new InvalidOperationException(m.Name) });
        Task Add(Payment payment) { payments.Add(payment); return Task.CompletedTask; }
        var service = new PaymentService(repo, Proxy<IWalletRepository>(),
            Proxy<IBookingRepository>((m,a) => m.Name switch
            {
                "GetByIdAsync" => Task.FromResult<Booking?>(booking),
                "GetRestrictionAsync" => Task.FromResult(MoveVN.Application.Modules.Bookings.Services.BookingRestriction.None),
                _ => Task.FromResult(false)
            }),
            Proxy<IPayOsService>((m,a) => { providerCalls++; throw new HttpRequestException("Response lost after provider accepted request"); }),
            Proxy<IUnitOfWork>((m,a) => Task.FromResult(1)), NullLogger<PaymentService>.Instance,
            Proxy<IRedisLockService>((m,a) => m.Name switch
            {
                "AcquireLockAsync" => Task.FromResult<RedisLock?>(new RedisLock((string)a![0]!, "test", DateTime.UtcNow)),
                "ReleaseLockAsync" => Task.CompletedTask,
                _ => throw new InvalidOperationException("Unexpected external action: " + m.Name)
            }), Proxy<INotificationService>(), Proxy<IDisputeRepository>());
        var operation = Guid.NewGuid();
        await FluentActions.Awaiting(() => service.CreatePaymentLinkForOperationAsync(71,1,operation)).Should().ThrowAsync<HttpRequestException>();
        var order = payments.Single().OrderCode;
        var retried = await service.CreatePaymentLinkForOperationAsync(71,1,operation);
        retried.Status.Should().Be("PendingReconciliation");
        retried.OrderCode.Should().Be(order);
        providerCalls.Should().Be(1); payments.Should().ContainSingle();
        booking.DepositAmount++;
        await FluentActions.Awaiting(() => service.CreatePaymentLinkForOperationAsync(71,1,operation)).Should().ThrowAsync<MoveVN.Application.Common.Exceptions.ValidationException>();
        providerCalls.Should().Be(1);
    }

    private static T Proxy<T>(Func<MethodInfo,object?[]?,object?>? handler = null) where T : class
    {
        var proxy = DispatchProxy.Create<T,AssistantToolProxy>();
        ((AssistantToolProxy)(object)proxy).Handler = handler ?? ((m,a) => throw new InvalidOperationException("Unexpected external action: " + m.Name));
        return proxy;
    }
}
