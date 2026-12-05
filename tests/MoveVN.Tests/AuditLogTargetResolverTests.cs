using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class AuditLogTargetResolverTests
{
    private static AppDbContext CreateContext() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task SameNumericIdInDifferentEntitiesResolvesToTheActualParent()
    {
        await using var db = CreateContext();
        db.Contracts.Add(new Contract { Id = 17, BookingId = 88 });
        db.Wallets.Add(new Wallet { Id = 17, UserId = 8 });
        db.OwnerProfiles.Add(new OwnerProfile { Id = 17, UserId = 9 });
        db.CustomerProfiles.Add(new CustomerProfile { Id = 17, UserId = 40 });
        await db.SaveChangesAsync();
        var logs = new[] { "Contract", "Wallet", "OwnerProfile", "CustomerProfile", "Booking", "User", "Vehicle" }
            .Select(type => new AuditLogDocument { EntityType = type, EntityId = 17 }).ToArray();

        var targets = await new AuditLogTargetResolver(db).ResolveAsync(logs);

        targets[("Contract", 17)].Should().Be("/admin/bookings/88?contractId=17");
        targets[("Wallet", 17)].Should().Be("/admin/wallets?userId=8");
        targets[("OwnerProfile", 17)].Should().Be("/admin/users/9");
        targets[("CustomerProfile", 17)].Should().Be("/admin/users/40");
        targets[("Booking", 17)].Should().Be("/admin/bookings/17");
        targets[("User", 17)].Should().Be("/admin/users/17");
        targets[("Vehicle", 17)].Should().Be("/admin/vehicle-listings/17");
    }

    [Fact]
    public async Task MissingOrInvalidTargetsDoNotPointToAnUnrelatedRecord()
    {
        await using var db = CreateContext();
        var logs = new[] {
            new AuditLogDocument { EntityType = "Contract", EntityId = 999 },
            new AuditLogDocument { EntityType = "Wallet", EntityId = 999 },
            new AuditLogDocument { EntityType = "Booking", EntityId = 0 },
            new AuditLogDocument { EntityType = "User", EntityId = null },
            new AuditLogDocument { EntityType = "Unknown", EntityId = 17 },
        };

        (await new AuditLogTargetResolver(db).ResolveAsync(logs)).Should().BeEmpty();
    }

    [Fact]
    public async Task PaymentUsesBookingOrPayerWalletAndOtherLogsUseFocusedViews()
    {
        await using var db = CreateContext();
        db.Payments.AddRange(new Payment { Id = 10, BookingId = 88 }, new Payment { Id = 11, PayerId = 40 });
        await db.SaveChangesAsync();
        var logs = new[] {
            new AuditLogDocument { EntityType = "Payment", EntityId = 10 },
            new AuditLogDocument { EntityType = "Payment", EntityId = 11 },
            new AuditLogDocument { EntityType = "WithdrawalRequest", EntityId = 22 },
            new AuditLogDocument { EntityType = "Dispute", EntityId = 33 },
            new AuditLogDocument { EntityType = "SystemConfig", EntityId = 44 },
        };
        var targets = await new AuditLogTargetResolver(db).ResolveAsync(logs);
        targets[("Payment", 10)].Should().Be("/admin/bookings/88");
        targets[("Payment", 11)].Should().Be("/admin/wallets?userId=40");
        targets[("WithdrawalRequest", 22)].Should().Be("/admin/withdrawals?withdrawalId=22");
        targets[("Dispute", 33)].Should().Be("/admin/disputes?disputeId=33");
        targets[("SystemConfig", 44)].Should().Be("/admin/system-config#config-44");
    }
}
