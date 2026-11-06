using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Services.Assistant;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public sealed class AssistantRolloutTests
{
    [Fact]
    public void Cohort_is_stable_and_emergency_switch_overrides_full_rollout()
    {
        var id = Guid.NewGuid();
        var options = new AssistantRolloutOptions(true, 5, false);
        var selected = AssistantRolloutService.SelectV3(id, options);
        Enumerable.Range(0, 100).Select(_ => AssistantRolloutService.SelectV3(id, options)).Should().OnlyContain(value => value == selected);
        AssistantRolloutService.SelectV3(id, new(true, 100, false)).Should().BeTrue();
        AssistantRolloutService.SelectV3(id, new(true, 100, true)).Should().BeFalse();
        AssistantRolloutService.SelectV3(id, new(false, 100, false)).Should().BeFalse();
    }

    [Fact]
    public void Small_samples_are_not_reported_as_a_reliable_p95()
    {
        AssistantRolloutService.P95([12000, 16000]).Should().BeNull();
        AssistantRolloutService.P95(Enumerable.Range(1, 20).Select(value => (double)value)).Should().Be(19);
    }

    [Fact]
    public async Task Missing_flags_default_to_disabled_and_admin_save_uses_existing_flags()
    {
        await using var fixture = await RolloutFixture.CreateAsync();
        var service = new AssistantRolloutService(fixture.Db, Validated());
        (await service.GetAsync()).Should().Be(new AssistantRolloutOptions(false, 0, false));
        await service.SaveAsync(new(true, 5, false), 1);
        (await service.GetAsync()).Should().Be(new AssistantRolloutOptions(true, 5, false));
        fixture.Db.FeatureFlags.Should().HaveCount(2);
        await service.SaveAsync(new(true, 25, true), 1);
        fixture.Db.FeatureFlags.Should().HaveCount(2);
    }

    [Fact]
    public async Task Committed_projection_is_not_counted_as_a_completed_turn()
    {
        await using var fixture = await RolloutFixture.CreateAsync();
        fixture.Db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = Guid.NewGuid(), ActorId = 1, ConversationId = Guid.NewGuid(), IdempotencyKey = "test", Kind = "turn", Status = "Committed", WorkClass = "business", CompletedAt = DateTime.UtcNow });
        await fixture.Db.SaveChangesAsync();
        var metrics = await new AssistantRolloutService(fixture.Db).MetricsAsync();
        metrics.Accepted.Should().Be(1); metrics.Completed.Should().Be(0); metrics.Projecting.Should().Be(1);
        metrics.P95NormalMs.Should().BeNull();
    }

    [Fact]
    public async Task Rejected_admissions_do_not_inflate_accepted_or_failed_turns()
    {
        await using var fixture = await RolloutFixture.CreateAsync();
        fixture.Db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = Guid.NewGuid(), Kind = "admission_rejected", IdempotencyKey = Guid.NewGuid().ToString(), Status = "Failed", ErrorCode = "AI_QUEUE_BUSY", CompletedAt = DateTime.UtcNow });
        await fixture.Db.SaveChangesAsync();
        var metrics = await new AssistantRolloutService(fixture.Db).MetricsAsync();
        metrics.AdmissionRejected.Should().Be(1); metrics.Accepted.Should().Be(0); metrics.Failed.Should().Be(0);
    }

    [Fact]
    public async Task Activation_needs_offline_gate_and_promotion_needs_stage_samples()
    {
        await using var fixture = await RolloutFixture.CreateAsync();
        var unvalidated = new AssistantRolloutService(fixture.Db);
        await FluentActions.Awaiting(() => unvalidated.SaveAsync(new(true, 5, false), 1)).Should().ThrowAsync<ValidationException>();
        var service = new AssistantRolloutService(fixture.Db, Validated());
        await service.SaveAsync(new(true, 5, false), 1);
        (await service.PromotionReadinessAsync()).Reason.Should().Be("stage_too_young");
        await FluentActions.Awaiting(() => service.SaveAsync(new(true, 25, false), 1)).Should().ThrowAsync<ValidationException>();
        await service.SaveAsync(new(false, 0, true), 1);
    }

    [Fact]
    public async Task Five_percent_can_promote_after_one_day_and_sixty_samples_per_class()
    {
        await using var fixture = await RolloutFixture.CreateAsync();
        var service = new AssistantRolloutService(fixture.Db, Validated());
        await service.SaveAsync(new(true, 5, false), 1);
        fixture.Db.FeatureFlags.Single(x => x.FlagKey == AssistantRolloutService.V3Flag).UpdatedAt = DateTime.UtcNow.AddHours(-25);
        var conversations = Enumerable.Range(0, 20).Select(_ => Guid.NewGuid()).ToArray();
        for (var index = 0; index < 120; index++)
        {
            var accepted = DateTime.UtcNow.AddHours(-1);
            fixture.Db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = Guid.NewGuid(), ActorId = 1, ConversationId = conversations[index % 20], IdempotencyKey = index.ToString(), Kind = "turn", Status = "Completed", Variant = "v3", WorkClass = index < 60 ? "business" : "complex", AcceptedAt = accepted, CompletedAt = accepted.AddSeconds(index < 60 ? 10 : 20), ResultJson = "{\"tokens\":100,\"measured\":true}" });
        }
        AddControl(fixture.Db);
        await fixture.Db.SaveChangesAsync();
        (await service.PromotionReadinessAsync()).CanIncrease.Should().BeTrue();
        await service.SaveAsync(new(true, 25, false), 1);
        (await service.GetAsync()).RolloutPercent.Should().Be(25);
    }

    [Theory]
    [InlineData(null, 0, "token_samples_missing")]
    [InlineData("{\"tokens\":0,\"measured\":false}", 0, "token_samples_missing")]
    [InlineData("{\"tokens\":151,\"measured\":true}", 0, "token_budget")]
    [InlineData("{\"tokens\":100,\"measured\":true}", 7, "admission_rejections")]
    public async Task Promotion_blocks_unknown_usage_excess_tokens_and_admission_rejections(string? usage, int rejected, string reason)
    {
        await using var fixture = await RolloutFixture.CreateAsync();
        var service = new AssistantRolloutService(fixture.Db, Validated());
        await service.SaveAsync(new(true, 5, false), 1);
        fixture.Db.FeatureFlags.Single(x => x.FlagKey == AssistantRolloutService.V3Flag).UpdatedAt = DateTime.UtcNow.AddHours(-25);
        var conversations = Enumerable.Range(0, 20).Select(_ => Guid.NewGuid()).ToArray();
        for (var index = 0; index < 120; index++)
        {
            var accepted = DateTime.UtcNow.AddHours(-1);
            fixture.Db.AssistantOperationReceipts.Add(new AssistantOperationReceipt { OperationId = Guid.NewGuid(), ConversationId = conversations[index % 20],
                IdempotencyKey = index.ToString(), Kind = "turn", Status = "Completed", Variant = "v3", WorkClass = index < 60 ? "business" : "complex",
                AcceptedAt = accepted, CompletedAt = accepted.AddSeconds(10), ResultJson = usage });
        }
        AddControl(fixture.Db);
        // Rejections are divided by all admissions, including control traffic.
        for (var index = 0; index < rejected * 2; index++) fixture.Db.AssistantOperationReceipts.Add(new() {
            OperationId = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid().ToString(), Kind = "admission_rejected", AcceptedAt = DateTime.UtcNow, Status = "Rejected" });
        await fixture.Db.SaveChangesAsync();
        var readiness = await service.PromotionReadinessAsync();
        readiness.CanIncrease.Should().BeFalse(); readiness.Reason.Should().Be(reason);
    }

    private static void AddControl(AppDbContext db)
    {
        for (var index = 0; index < 60; index++) db.AssistantOperationReceipts.Add(new() {
            OperationId = Guid.NewGuid(), IdempotencyKey = Guid.NewGuid().ToString(), Kind = "turn", Variant = "v2", Status = "Completed",
            WorkClass = index < 30 ? "business" : "complex", AcceptedAt = DateTime.UtcNow.AddHours(-1), CompletedAt = DateTime.UtcNow.AddMinutes(-59),
            ResultJson = "{\"tokens\":100,\"measured\":true}" });
    }

    private static IConfiguration Validated() => new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Assistant:V3:OfflineValidated"] = "true" }).Build();

    private sealed class RolloutContext(DbContextOptions<AppDbContext> options) : AssistantTestContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.Entity<FeatureFlag>().HasKey(flag => flag.Id);
        }
    }
    private sealed class RolloutFixture : IAsyncDisposable
    {
        public RolloutContext Db { get; } = new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString())
            .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)).Options);
        public static Task<RolloutFixture> CreateAsync() => Task.FromResult(new RolloutFixture());
        public ValueTask DisposeAsync() => Db.DisposeAsync();
    }
}
