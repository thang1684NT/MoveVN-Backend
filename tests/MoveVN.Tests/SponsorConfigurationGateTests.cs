using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Promotions.DTOs;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

/// <summary>
/// Issue #4: sponsor limits must fail closed. When the SYSTEM/SHARED feature is ON,
/// SponsorBudgetTotal and SponsorMaxPerVoucher are mandatory and must be strictly
/// positive; 0/negative/missing never means "unlimited".
/// </summary>
public class SponsorConfigurationGateTests
{
    private static Promotion Promo(string whoBears, decimal? ownerBearsPercent = null) => new()
    {
        Id = 1,
        Code = "SPONSOR",
        Name = "Sponsored voucher",
        DiscountType = "Fixed",
        DiscountValue = 200_000m,
        VehicleType = "All",
        WhoBears = whoBears,
        OwnerBearsPercent = ownerBearsPercent,
        StartAt = DateTime.UtcNow.AddDays(-1),
        MaxUsageCount = 100,
        UsageCount = 0,
        IsActive = true,
        ApprovalStatus = "Approved",
        CreatedByRole = "Admin",
    };

    private static StubConfig Config(
        bool enabled,
        decimal budgetTotal,
        decimal perVoucherCap,
        bool includeLimits = true)
    {
        var values = new Dictionary<string, string>
        {
            [SystemConfigKeys.SponsorSystemSharedEnabled] = enabled ? "true" : "false",
        };
        if (includeLimits)
        {
            values[SystemConfigKeys.SponsorBudgetTotal] = budgetTotal.ToString(System.Globalization.CultureInfo.InvariantCulture);
            values[SystemConfigKeys.SponsorMaxPerVoucher] = perVoucherCap.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return new StubConfig(values);
    }

    // ---------------- SponsorVoucherGate: fail-closed configuration ----------------

    [Theory]
    [InlineData("System", 0, 500_000)]
    [InlineData("Shared", 0, 500_000)]
    [InlineData("System", 1_000_000, 0)]
    [InlineData("Shared", 1_000_000, 0)]
    [InlineData("System", -1, 500_000)]
    [InlineData("Shared", 1_000_000, -1)]
    [InlineData("System", 0, 0)]
    public async Task Gate_rejects_zero_or_negative_limits(string whoBears, decimal budget, decimal cap)
    {
        var failure = await SponsorVoucherGate.CheckAsync(
            Promo(whoBears), 200_000m, Config(enabled: true, budget, cap), null, null);

        failure.Should().NotBeNull();
        failure.Should().Contain("lớn hơn 0").And.Contain("không có nghĩa là không giới hạn");
    }

    [Theory]
    [InlineData("System")]
    [InlineData("Shared")]
    public async Task Gate_rejects_missing_limits(string whoBears)
    {
        // Missing keys fall back to 0 (the historical default) => invalid, not unlimited.
        var failure = await SponsorVoucherGate.CheckAsync(
            Promo(whoBears), 200_000m, Config(enabled: true, 0m, 0m, includeLimits: false), null, null);

        failure.Should().NotBeNull();
        failure.Should().Contain("lớn hơn 0");
    }

    [Theory]
    [InlineData("System")]
    [InlineData("Shared")]
    public async Task Gate_allows_when_feature_off_even_with_zero_limits(string whoBears)
    {
        // Feature OFF keeps its previous behavior: the sponsored voucher is blocked
        // with the feature-off message, not a configuration error.
        var failure = await SponsorVoucherGate.CheckAsync(
            Promo(whoBears), 200_000m, Config(enabled: false, 0m, 0m), null, null);

        failure.Should().Be("Mã khuyến mãi do nền tảng tài trợ (System/Shared) hiện chưa được bật.");
    }

    [Fact]
    public async Task Gate_allows_with_valid_limits()
    {
        var failure = await SponsorVoucherGate.CheckAsync(
            Promo("System"), 200_000m, Config(enabled: true, 1_000_000m, 500_000m), null, null);

        failure.Should().BeNull();
    }

    [Fact]
    public async Task Gate_still_blocks_per_voucher_cap_with_valid_config()
    {
        var failure = await SponsorVoucherGate.CheckAsync(
            Promo("System"), 600_000m, Config(enabled: true, 1_000_000m, 500_000m), null, null);

        failure.Should().NotBeNull().And.Contain("vuot tran");
    }

    [Fact]
    public async Task Gate_still_blocks_when_period_budget_is_exhausted()
    {
        var failure = await SponsorVoucherGate.CheckAsync(
            Promo("System"), 200_000m, Config(enabled: true, 1_000_000m, 500_000m),
            new StubBudgetRepo(committed: 950_000m), null);

        failure.Should().NotBeNull().And.Contain("khong du");
    }

    // ---------------- Preview agrees with the runtime gate ----------------

    [Theory]
    [InlineData("System")]
    [InlineData("Shared")]
    public async Task Preview_rejects_sponsored_voucher_with_invalid_limits(string whoBears)
    {
        var svc = new PromotionService(
            new FakeRepo(Promo(whoBears)),
            pricingService: new PromotionPricingStub(1_000_000m),
            systemConfigService: Config(enabled: true, 0m, 0m));

        var res = await svc.ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "SPONSOR",
            VehicleId = 10,
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        }, customerId: 3, CancellationToken.None);

        res.Success.Should().BeFalse();
        res.Message.Should().Contain("lớn hơn 0");
    }

    [Fact]
    public async Task Preview_accepts_sponsored_voucher_with_valid_limits()
    {
        var svc = new PromotionService(
            new FakeRepo(Promo("System")),
            pricingService: new PromotionPricingStub(1_000_000m),
            systemConfigService: Config(enabled: true, 1_000_000m, 500_000m));

        var res = await svc.ValidateAndCalculateAsync(new ApplyPromotionRequest
        {
            Code = "SPONSOR",
            VehicleId = 10,
            StartDate = new DateTime(2026, 11, 1, 8, 0, 0, DateTimeKind.Utc),
            EndDate = new DateTime(2026, 11, 2, 8, 0, 0, DateTimeKind.Utc),
        }, customerId: 3, CancellationToken.None);

        res.Success.Should().BeTrue();
        res.DiscountAmount.Should().Be(200_000m);
        res.SystemPaidAmount.Should().Be(200_000m);
    }

    // ---------------- Creating a sponsored voucher from an invalid config ----------------

    [Theory]
    [InlineData("System")]
    [InlineData("Shared")]
    public async Task Create_sponsored_voucher_rejected_when_feature_on_and_limits_invalid(string whoBears)
    {
        var repo = new InMemoryPromotionRepo();
        var svc = new PromotionService(repo, pricingService: null,
            systemConfigService: Config(enabled: true, budgetTotal: 0m, perVoucherCap: 0m));

        await Assert.ThrowsAsync<ValidationException>(() => svc.CreateAsync(new CreatePromotionRequest
        {
            Code = "NEW",
            Name = "New",
            DiscountType = "Fixed",
            DiscountValue = 100_000m,
            VehicleType = "All",
            WhoBears = whoBears,
            OwnerBearsPercent = whoBears == "Shared" ? 50m : null,
            StartAt = DateTime.UtcNow,
            MaxUsageCount = 10,
        }, ownerIdOverride: null));

        repo.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Create_system_voucher_allowed_when_feature_off()
    {
        // Feature OFF keeps the old behavior: the voucher may be created but cannot
        // be used until the flag is enabled with valid limits.
        var repo = new InMemoryPromotionRepo();
        var svc = new PromotionService(repo, pricingService: null,
            systemConfigService: Config(enabled: false, budgetTotal: 0m, perVoucherCap: 0m));

        var created = await svc.CreateAsync(new CreatePromotionRequest
        {
            Code = "NEW",
            Name = "New",
            DiscountType = "Fixed",
            DiscountValue = 100_000m,
            VehicleType = "All",
            WhoBears = "System",
            StartAt = DateTime.UtcNow,
            MaxUsageCount = 10,
        }, ownerIdOverride: null);

        created.Code.Should().Be("NEW");
        repo.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task Create_system_voucher_allowed_when_feature_on_with_valid_limits()
    {
        var repo = new InMemoryPromotionRepo();
        var svc = new PromotionService(repo, pricingService: null,
            systemConfigService: Config(enabled: true, budgetTotal: 1_000_000m, perVoucherCap: 500_000m));

        var created = await svc.CreateAsync(new CreatePromotionRequest
        {
            Code = "NEW",
            Name = "New",
            DiscountType = "Fixed",
            DiscountValue = 100_000m,
            VehicleType = "All",
            WhoBears = "System",
            StartAt = DateTime.UtcNow,
            MaxUsageCount = 10,
        }, ownerIdOverride: null);

        created.Code.Should().Be("NEW");
        repo.Items.Should().ContainSingle();
    }

    // ---------------- Admin config update is validated before saving ----------------

    private static async Task<(AppDbContext ctx, SqliteConnection conn)> CreateConfigDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var ctx = new AppDbContext(options);
        await ctx.Database.EnsureCreatedAsync();
        return (ctx, conn);
    }

    private static SystemConfigService ConfigService(AppDbContext ctx) => new(
        ctx,
        new NoopHttpClientFactory(),
        new ConfigurationBuilder().Build(),
        new NoopAuditLogService(),
        NullLogger<SystemConfigService>.Instance);

    [Fact]
    public async Task Config_update_cannot_enable_sponsorship_with_zero_limits()
    {
        var (ctx, conn) = await CreateConfigDbAsync();
        await using var _ = conn;
        var svc = ConfigService(ctx);

        var error = await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(new UpdateSystemConfigRequest
        {
            Items =
            [
                new() { ConfigKey = SystemConfigKeys.SponsorSystemSharedEnabled, ConfigValue = "true" },
                new() { ConfigKey = SystemConfigKeys.SponsorBudgetTotal, ConfigValue = "0" },
                new() { ConfigKey = SystemConfigKeys.SponsorMaxPerVoucher, ConfigValue = "0" },
            ],
        }, updatedBy: null));

        error.Errors.Should().ContainSingle(e => e.Contains("lớn hơn 0"));
        ctx.ChangeTracker.Clear();
        var flag = await ctx.SystemConfig.AsNoTracking()
            .SingleAsync(x => x.ConfigKey == SystemConfigKeys.SponsorSystemSharedEnabled);
        flag.ConfigValue.Should().Be("false");
    }

    [Fact]
    public async Task Config_update_cannot_enable_sponsorship_when_limits_are_not_in_request()
    {
        var (ctx, conn) = await CreateConfigDbAsync();
        await using var _ = conn;
        var svc = ConfigService(ctx);

        // Effective budget/cap are still the defaults (0), so enabling alone must fail.
        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(new UpdateSystemConfigRequest
        {
            Items =
            [
                new() { ConfigKey = SystemConfigKeys.SponsorSystemSharedEnabled, ConfigValue = "true" },
            ],
        }, updatedBy: null));
    }

    [Fact]
    public async Task Config_update_cannot_zero_a_limit_while_sponsorship_is_on()
    {
        var (ctx, conn) = await CreateConfigDbAsync();
        await using var _ = conn;
        var svc = ConfigService(ctx);

        await svc.UpdateAsync(new UpdateSystemConfigRequest
        {
            Items =
            [
                new() { ConfigKey = SystemConfigKeys.SponsorSystemSharedEnabled, ConfigValue = "true" },
                new() { ConfigKey = SystemConfigKeys.SponsorBudgetTotal, ConfigValue = "1000000" },
                new() { ConfigKey = SystemConfigKeys.SponsorMaxPerVoucher, ConfigValue = "500000" },
            ],
        }, updatedBy: null);

        await Assert.ThrowsAsync<ValidationException>(() => svc.UpdateAsync(new UpdateSystemConfigRequest
        {
            Items = [new() { ConfigKey = SystemConfigKeys.SponsorBudgetTotal, ConfigValue = "0" }],
        }, updatedBy: null));

        ctx.ChangeTracker.Clear();
        var budget = await ctx.SystemConfig.AsNoTracking()
            .SingleAsync(x => x.ConfigKey == SystemConfigKeys.SponsorBudgetTotal);
        budget.ConfigValue.Should().Be("1000000");
    }

    [Fact]
    public async Task Config_update_with_valid_limits_succeeds()
    {
        var (ctx, conn) = await CreateConfigDbAsync();
        await using var _ = conn;
        var svc = ConfigService(ctx);

        var updated = await svc.UpdateAsync(new UpdateSystemConfigRequest
        {
            Items =
            [
                new() { ConfigKey = SystemConfigKeys.SponsorSystemSharedEnabled, ConfigValue = "true" },
                new() { ConfigKey = SystemConfigKeys.SponsorBudgetTotal, ConfigValue = "1000000" },
                new() { ConfigKey = SystemConfigKeys.SponsorMaxPerVoucher, ConfigValue = "500000" },
            ],
        }, updatedBy: null);

        updated.Single(x => x.ConfigKey == SystemConfigKeys.SponsorSystemSharedEnabled).ConfigValue.Should().Be("true");
        updated.Single(x => x.ConfigKey == SystemConfigKeys.SponsorBudgetTotal).ConfigValue.Should().Be("1000000");
        updated.Single(x => x.ConfigKey == SystemConfigKeys.SponsorMaxPerVoucher).ConfigValue.Should().Be("500000");
    }

    [Fact]
    public async Task Unrelated_config_update_still_works_with_legacy_invalid_sponsor_state()
    {
        var (ctx, conn) = await CreateConfigDbAsync();
        await using var _ = conn;
        var svc = ConfigService(ctx);
        await svc.GetAllAsync(); // seed defaults

        // Simulate a legacy DB state: feature ON with 0 limits. Unrelated admin
        // updates must not become impossible just because of it.
        foreach (var config in await ctx.SystemConfig.ToListAsync())
        {
            if (config.ConfigKey == SystemConfigKeys.SponsorSystemSharedEnabled) config.ConfigValue = "true";
            if (config.ConfigKey == SystemConfigKeys.SponsorBudgetTotal) config.ConfigValue = "0";
            if (config.ConfigKey == SystemConfigKeys.SponsorMaxPerVoucher) config.ConfigValue = "0";
        }
        await ctx.SaveChangesAsync();

        var updated = await svc.UpdateAsync(new UpdateSystemConfigRequest
        {
            Items = [new() { ConfigKey = SystemConfigKeys.AutoCancelHours, ConfigValue = "48" }],
        }, updatedBy: null);

        updated.Single(x => x.ConfigKey == SystemConfigKeys.AutoCancelHours).ConfigValue.Should().Be("48");
    }

    // ---------------- test doubles ----------------

    private sealed class StubConfig(Dictionary<string, string> values) : ISystemConfigService
    {
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) ? v : fallback);

        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) && int.TryParse(v, out var parsed) ? parsed : fallback);

        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v)
                && decimal.TryParse(v, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
                    ? parsed
                    : fallback);

        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(values.TryGetValue(key, out var v) && bool.TryParse(v, out var parsed) ? parsed : fallback);
    }

    private sealed class StubBudgetRepo(decimal committed) : ISponsorBudgetRepository
    {
        public Task<bool> TryReserveAsync(string periodKey, decimal budgetTotal, decimal amount, long promotionId, long bookingId, string idempotencyKey, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> ReleaseAsync(string idempotencyKey, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> ReleaseByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CommitByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<decimal> GetCommittedAsync(string periodKey, CancellationToken ct = default) => Task.FromResult(committed);
        public Task<decimal> GetBudgetTotalAsync(string periodKey, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SponsorBudgetReservation?> GetReservationByKeyAsync(string idempotencyKey, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<List<SponsorBudgetReservation>> GetReservationsByBookingAsync(long bookingId, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeRepo(Promotion promo) : IPromotionRepository
    {
        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(promo.Id == id ? promo : null);
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(string.Equals(promo.Code, code, StringComparison.OrdinalIgnoreCase) ? promo : null);
        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddAsync(Promotion entity, CancellationToken ct = default) => throw new NotSupportedException();
        public void Update(Promotion entity) { }
        public void Remove(Promotion entity) { }
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);
        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default)
            => Task.FromResult(new List<PromotionUsage>());
        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default)
            => Task.FromResult(0);
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class InMemoryPromotionRepo : IPromotionRepository
    {
        public List<Promotion> Items { get; } = [];

        public Task<Promotion?> GetByCodeAsync(string code, CancellationToken ct = default)
            => Task.FromResult(Items.SingleOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase)));
        public Task AddAsync(Promotion entity, CancellationToken ct = default)
        {
            entity.Id = Items.Count + 1;
            Items.Add(entity);
            return Task.CompletedTask;
        }
        public void Remove(Promotion entity) => Items.Remove(entity);
        public Task<int> SaveChangesAsync(CancellationToken ct = default) => Task.FromResult(1);

        public Task<Promotion?> GetByIdAsync(long id, CancellationToken ct = default)
            => Task.FromResult(Items.SingleOrDefault(p => p.Id == id));
        public Task<List<Promotion>> GetByIdsAsync(IEnumerable<long> ids, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetListAsync(string? keyword, bool? isActive, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> GetListCountAsync(string? keyword, bool? isActive, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetActivePromotionsAsync(DateTime now, CancellationToken ct = default)
            => throw new NotSupportedException();
        public void Update(Promotion entity) { }
        public Task<List<PromotionUsage>> GetUsagesAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<PromotionUsage>> GetUsagesByBookingAsync(long bookingId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task AddUsageAsync(PromotionUsage usage, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<bool> TryConsumeUsageAsync(long promotionId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CountActiveUsagesByUserAsync(long promotionId, long userId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<int> CountLrtnForCustomerSinceAsync(long customerId, DateTime since, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<Vehicle?> GetVehicleByIdAsync(long id, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetPendingForOwnerAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public Task<List<Promotion>> GetMyPromotionsAsync(long ownerId, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private sealed class NoopHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new();
    }

    private sealed class NoopAuditLogService : IAuditLogService
    {
        public Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId,
            object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
            string? entityType, string? action, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
