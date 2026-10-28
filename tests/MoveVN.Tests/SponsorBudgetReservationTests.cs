using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// P1: atomic sponsor-budget reservation on a real (Sqlite) transaction store.
// Sequential semantics + idempotency, release and commit. Postgres concurrency
// proof lives in SponsorBudgetPostgresTests.
public class SponsorBudgetReservationTests
{
    private const string Period = "2026-10-01";

    private static async Task<(AppDbContext ctx, SqliteConnection conn)> CreateDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var ctx = new AppDbContext(options);
        await ctx.Database.EnsureCreatedAsync();
        return (ctx, conn);
    }

    private static SponsorBudgetRepository Repo(AppDbContext ctx) => new(ctx);

    [Fact]
    public async Task Reserve_allows_within_budget_and_tracks_committed()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        Assert.True(await repo.TryReserveAsync(Period, 1_000m, 400m, 7, 1, "k1"));
        Assert.True(await repo.TryReserveAsync(Period, 1_000m, 600m, 7, 2, "k2"));

        Assert.Equal(1_000m, await repo.GetCommittedAsync(Period));
        Assert.Equal(1_000m, await repo.GetBudgetTotalAsync(Period));
    }

    [Fact]
    public async Task Reserve_blocks_when_over_budget()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        Assert.True(await repo.TryReserveAsync(Period, 1_000m, 900m, 7, 1, "k1"));
        Assert.False(await repo.TryReserveAsync(Period, 1_000m, 200m, 7, 2, "k2"));

        Assert.Equal(900m, await repo.GetCommittedAsync(Period));
        Assert.Null(await repo.GetReservationByKeyAsync("k2"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Reserve_fails_closed_when_budget_is_not_positive(decimal budgetTotal)
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        Assert.False(await repo.TryReserveAsync(Period, budgetTotal, 5_000_000m, 7, 1, "k1"));
        Assert.False(await repo.TryReserveAsync(Period, budgetTotal, 5_000_000m, 7, 2, "k2"));

        Assert.Equal(0m, await repo.GetCommittedAsync(Period));
        Assert.Null(await repo.GetReservationByKeyAsync("k1"));
    }

    [Fact]
    public async Task Reserve_is_idempotent_by_key()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        Assert.True(await repo.TryReserveAsync(Period, 1_000m, 400m, 7, 1, "k1"));
        Assert.True(await repo.TryReserveAsync(Period, 1_000m, 400m, 7, 1, "k1"));

        Assert.Equal(400m, await repo.GetCommittedAsync(Period));
        Assert.Single(await repo.GetReservationsByBookingAsync(1));
    }

    [Fact]
    public async Task Release_frees_budget_and_is_idempotent()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        await repo.TryReserveAsync(Period, 1_000m, 900m, 7, 1, "k1");
        Assert.True(await repo.ReleaseAsync("k1"));
        Assert.Equal(0m, await repo.GetCommittedAsync(Period));

        // Double release must not free budget twice.
        Assert.False(await repo.ReleaseAsync("k1"));
        Assert.Equal(0m, await repo.GetCommittedAsync(Period));

        // Full budget is available again.
        Assert.True(await repo.TryReserveAsync(Period, 1_000m, 1_000m, 7, 2, "k2"));
        Assert.Equal(1_000m, await repo.GetCommittedAsync(Period));
    }

    [Fact]
    public async Task ReleaseByBooking_releases_only_that_booking()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        await repo.TryReserveAsync(Period, 1_000m, 300m, 7, 1, "k1");
        await repo.TryReserveAsync(Period, 1_000m, 300m, 7, 2, "k2");

        Assert.Equal(1, await repo.ReleaseByBookingAsync(1));
        Assert.Equal(300m, await repo.GetCommittedAsync(Period));
        Assert.Equal(0, await repo.ReleaseByBookingAsync(1)); // no-op second time
    }

    [Fact]
    public async Task CommitByBooking_marks_committed_without_changing_budget()
    {
        var (ctx, conn) = await CreateDbAsync();
        await using var _ = conn;
        var repo = Repo(ctx);

        await repo.TryReserveAsync(Period, 1_000m, 400m, 7, 1, "k1");
        Assert.Equal(1, await repo.CommitByBookingAsync(1));

        var reservation = await repo.GetReservationByKeyAsync("k1");
        Assert.Equal("Committed", reservation!.Status);
        Assert.Equal(400m, await repo.GetCommittedAsync(Period));
        Assert.Equal(0, await repo.CommitByBookingAsync(1)); // idempotent
    }

    [Fact]
    public async Task BudgetGate_period_key_is_stable()
    {
        var dayA = new DateTime(2026, 10, 18, 0, 0, 0, DateTimeKind.Utc);
        Assert.Equal("2026-10-18", SponsorBudgetGate.PeriodKey(new DateTime(2026, 10, 18, 12, 0, 0, DateTimeKind.Utc), 1));

        var start = SponsorBudgetGate.PeriodStart(dayA, 30);
        Assert.True(start <= dayA);
        Assert.True((dayA - start).TotalDays < 30);
    }
}
