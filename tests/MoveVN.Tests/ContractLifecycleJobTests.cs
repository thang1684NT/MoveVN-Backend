using System.Reflection;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Contracts.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class ContractLifecycleJobTests
{
    private const long OwnerId = 101;
    private const long CustomerId = 202;

    [Fact]
    public async Task MarkOverdueContracts_ExcludesUnsignedExtension()
    {
        using var db = Db();
        var now = DateTime.UtcNow;
        db.Bookings.AddRange(
            Booking(1, start: now.AddDays(-1)),                                          // hợp đồng thường quá hạn → phải bị đòi
            Booking(2, start: now.AddDays(-1)));                                         // đang trong kỳ thuê, có bản gia hạn chưa ký
        db.Contracts.AddRange(
            Contract(10, bookingId: 1, "HD-1", "1.0", ContractStatus.PendingSigning, now.AddDays(-5)),
            Contract(20, bookingId: 2, "HD-2", "1.0", ContractStatus.Superseded, now.AddDays(-5)),
            Contract(21, bookingId: 2, "HD-2", "1.1", ContractStatus.PendingSigning, now.AddDays(-2)));
        await db.SaveChangesAsync();

        var svc = Service(db);
        var overdue = await svc.MarkOverdueContractsAsync(db, now, CancellationToken.None);

        overdue.Select(x => x.BookingId).Should().Contain(1).And.NotContain(2);

        var extension = await db.Contracts.AsNoTracking().FirstAsync(c => c.Id == 21);
        extension.Status.Should().Be(ContractStatus.PendingSigning);

        var plain = await db.Contracts.AsNoTracking().FirstAsync(c => c.Id == 10);
        plain.Status.Should().Be(ContractStatus.Overdue);
    }

    [Fact]
    public async Task AutoExpireUnsignedExtensions_SkipsWhenTopUpDeadlineIsInFuture()
    {
        using var db = Db();
        var now = DateTime.UtcNow;
        var booking = Booking(3, start: now.AddDays(10));
        booking.PaymentDueAt = now.AddHours(12); // vẫn còn hạn thanh toán cọc bổ sung
        db.Bookings.Add(booking);
        db.Contracts.AddRange(
            Contract(30, bookingId: 3, "HD-3", "1.0", ContractStatus.Superseded, now.AddDays(-5)),
            Contract(31, bookingId: 3, "HD-3", "1.1", ContractStatus.PendingSigning, now.AddHours(-100)));
        await db.SaveChangesAsync();

        var cancels = new List<long>();
        var svc = Service(db);
        var config = Proxy<ISystemConfigService>((method, _) =>
            method.Name == nameof(ISystemConfigService.GetIntAsync) ? Task.FromResult(48) : throw new InvalidOperationException(method.Name));
        var contracts = Proxy<IContractService>((method, args) =>
        {
            if (method.Name == nameof(IContractService.CancelPendingExtensionAsync))
            {
                cancels.Add((long)args![0]!);
                return Task.FromResult(true);
            }
            throw new InvalidOperationException(method.Name);
        });

        await svc.AutoExpireUnsignedExtensionsAsync(db, contracts, config, now, CancellationToken.None);

        cancels.Should().BeEmpty();
        (await db.Contracts.AsNoTracking().FirstAsync(c => c.Id == 31)).Status.Should().Be(ContractStatus.PendingSigning);
    }

    [Fact]
    public async Task AutoExpireUnsignedExtensions_CancelsExpiredWhenNoPendingDeadline()
    {
        using var db = Db();
        var now = DateTime.UtcNow;
        db.Bookings.Add(Booking(4, start: now.AddDays(10)));
        db.Contracts.AddRange(
            Contract(40, bookingId: 4, "HD-4", "1.0", ContractStatus.Superseded, now.AddDays(-5)),
            Contract(41, bookingId: 4, "HD-4", "1.1", ContractStatus.PendingSigning, now.AddHours(-100)));
        await db.SaveChangesAsync();

        var cancels = new List<long>();
        var svc = Service(db);
        var config = Proxy<ISystemConfigService>((method, _) =>
            method.Name == nameof(ISystemConfigService.GetIntAsync) ? Task.FromResult(48) : throw new InvalidOperationException(method.Name));
        var contracts = Proxy<IContractService>((method, args) =>
        {
            if (method.Name == nameof(IContractService.CancelPendingExtensionAsync))
            {
                cancels.Add((long)args![0]!);
                return Task.FromResult(true);
            }
            throw new InvalidOperationException(method.Name);
        });

        await svc.AutoExpireUnsignedExtensionsAsync(db, contracts, config, now, CancellationToken.None);

        cancels.Should().Contain(41);
    }

    private static ContractLifecycleBackgroundService Service(AppDbContext db)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => db);
        using var provider = services.BuildServiceProvider();
        return new ContractLifecycleBackgroundService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<ContractLifecycleBackgroundService>.Instance);
    }

    private static AppDbContext Db()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    private static Booking Booking(long id, DateTime start)
        => new()
        {
            Id = id,
            BookingCode = $"BK{id:D4}",
            CustomerId = CustomerId,
            OwnerId = OwnerId,
            VehicleId = 1,
            StartDate = start,
            EndDate = start.AddDays(3),
            Status = "DepositPaid",
        };

    private static Contract Contract(long id, long bookingId, string number, string version, string status, DateTime sentAt)
        => new()
        {
            Id = id,
            BookingId = bookingId,
            ContractNumber = number,
            Version = version,
            VerificationCode = $"VC{id:D4}",
            Status = status,
            SentAt = sentAt,
            OwnerId = OwnerId,
            OwnerSignStatus = ContractSignStatus.Unsigned,
            CustomerId = CustomerId,
            CustomerSignStatus = ContractSignStatus.Unsigned,
            SignMethod = "OTP",
            CreatedBy = OwnerId,
            CreatedAt = sentAt,
            UpdatedAt = sentAt,
        };

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, AssistantToolProxy>();
        ((AssistantToolProxy)(object)proxy).Handler = handler;
        return proxy;
    }
}