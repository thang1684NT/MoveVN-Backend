using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using MoveVN.Infrastructure.Persistence.Repositories.Disputes;

namespace MoveVN.Tests;

public class PlatformWalletServiceTests
{
    private sealed class Config(int platformUserId) : ISystemConfigService
    {
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken ct = default)
            => Task.FromResult(key == SystemConfigKeys.PlatformWalletUserId ? platformUserId : fallback);
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken ct = default) => Task.FromResult(fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken ct = default) => Task.FromResult(fallback);
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken ct = default) => Task.FromResult(fallback);
    }

    private static async Task<(PlatformWalletService Service, AppDbContext Db)> CreateAsync(int configuredId)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(x => x.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options;
        var db = new AppDbContext(options);
        db.Roles.Add(new Role { Id = 1, Name = "Admin" });
        db.Users.AddRange(
            new User { Id = 11, Email = "admin11@test.invalid", FullName = "Admin 11" },
            new User { Id = 22, Email = "admin22@test.invalid", FullName = "Admin 22" });
        db.UserRoles.AddRange(new UserRole { UserId = 11, RoleId = 1 }, new UserRole { UserId = 22, RoleId = 1 });
        await db.SaveChangesAsync();
        return (new PlatformWalletService(new WalletRepository(db), new DisputeRepository(db),
            NullLogger<PlatformWalletService>.Instance, new NoopAuditLogService(), new Config(configuredId)), db);
    }

    [Fact]
    public async Task ConfiguredAdmin_IsStablePlatformWalletOwner()
    {
        var (service, db) = await CreateAsync(22);
        await using (db)
        {
            (await service.GetPlatformWalletUserIdAsync()).Should().Be(22);
            (await service.GetOrCreatePlatformWalletAsync(DateTime.UtcNow)).UserId.Should().Be(22);
        }
    }

    [Fact]
    public async Task MultipleAdminsWithoutConfiguration_FailsClosed()
    {
        var (service, db) = await CreateAsync(0);
        await using (db)
            await service.Invoking(x => x.GetPlatformWalletUserIdAsync()).Should().ThrowAsync<ValidationException>();
    }

    [Fact]
    public async Task ConfiguredNonAdmin_FailsClosed()
    {
        var (service, db) = await CreateAsync(99);
        await using (db)
            await service.Invoking(x => x.GetPlatformWalletUserIdAsync()).Should().ThrowAsync<ValidationException>();
    }
}
