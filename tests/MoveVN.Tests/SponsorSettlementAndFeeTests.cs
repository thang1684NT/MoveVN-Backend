using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Application.Modules.Promotions.Services;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

// D1-A/D2-A/D3-A/D4-A: pure settlement + budget arithmetic and the money-moving
// services (fee receivable + sponsor disbursement) on a real Sqlite transaction
// store. No external I/O, no production DB, no real money.
public class SponsorSettlementAndFeeTests
{
    // ---------------- Pure: settlement calculator ----------------

    [Fact]
    public void Settlement_no_voucher_matches_legacy_completion()
    {
        var s = SponsorSettlementCalculator.Compute(escrowCollected: 200_000m, platformFeeDue: 100_000m, sponsorSubsidy: 0m);
        Assert.Equal(100_000m, s.PlatformFeeCollected);
        Assert.Equal(0m, s.FeeReceivable);
        Assert.Equal(100_000m, s.OwnerEscrowCredit);
        Assert.Equal(100_000m, s.OwnerPayout);
        Assert.Equal(100_000m, s.PlatformNet);
    }

    [Fact]
    public void Settlement_owner_large_voucher_creates_receivable()
    {
        // Real BK202610171593 numbers: fee 30,374 > deposit 20,748.
        var s = SponsorSettlementCalculator.Compute(escrowCollected: 20_748m, platformFeeDue: 30_374m, sponsorSubsidy: 0m);
        Assert.Equal(20_748m, s.PlatformFeeCollected);
        Assert.Equal(9_626m, s.FeeReceivable);
        Assert.Equal(0m, s.OwnerEscrowCredit);
        Assert.Equal(0m, s.OwnerPayout);
        Assert.Equal(20_748m, s.PlatformNet);
    }

    [Fact]
    public void Settlement_system_voucher_platform_spends_budget()
    {
        // Vi du 3: customer 800k, owner still 900k, platform pays 200k subsidy.
        var s = SponsorSettlementCalculator.Compute(escrowCollected: 160_000m, platformFeeDue: 100_000m, sponsorSubsidy: 200_000m);
        Assert.Equal(100_000m, s.PlatformFeeCollected);
        Assert.Equal(0m, s.FeeReceivable);
        Assert.Equal(200_000m, s.SponsorSubsidy);
        Assert.Equal(60_000m, s.OwnerEscrowCredit);
        Assert.Equal(260_000m, s.OwnerPayout);
        Assert.Equal(-100_000m, s.PlatformNet);
    }

    [Fact]
    public void Settlement_shared_50_50_is_platform_neutral()
    {
        var (ownerShare, systemShare) = VoucherSponsorshipCalculator.Split(200_000m, SponsorType.Shared, 50m);
        Assert.Equal(100_000m, ownerShare);
        Assert.Equal(100_000m, systemShare);
        Assert.Equal(200_000m, ownerShare + systemShare);

        var s = SponsorSettlementCalculator.Compute(escrowCollected: 160_000m, platformFeeDue: 100_000m, sponsorSubsidy: systemShare);
        Assert.Equal(160_000m, s.OwnerPayout);
        Assert.Equal(0m, s.PlatformNet);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    public void Settlement_never_returns_negative_components(decimal escrow, decimal fee)
    {
        var s = SponsorSettlementCalculator.Compute(escrow, fee, -100m);
        Assert.True(s.FeeReceivable >= 0m);
        Assert.True(s.OwnerEscrowCredit >= 0m);
        Assert.True(s.OwnerPayout >= 0m);
        Assert.True(s.SponsorSubsidy >= 0m);
    }

    // ---------------- Pure: budget gate ----------------

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 100_000)]
    [InlineData(1_000_000, 0)]
    [InlineData(-1, 100_000)]
    [InlineData(1_000_000, -1)]
    public void BudgetGate_fails_closed_when_limits_are_not_positive(decimal budgetTotal, decimal perVoucherCap)
    {
        // Zero/negative is an invalid configuration, never "unlimited".
        var d = SponsorBudgetGate.Evaluate(500_000m, 0m, budgetTotal, perVoucherCap);
        Assert.Equal(SponsorBudgetOutcome.InvalidConfiguration, d.Outcome);
        Assert.False(string.IsNullOrWhiteSpace(d.Reason));
    }

    [Fact]
    public void BudgetGate_allows_within_valid_limits()
    {
        var d = SponsorBudgetGate.Evaluate(500_000m, 0m, budgetTotal: 1_000_000m, perVoucherCap: 600_000m);
        Assert.Equal(SponsorBudgetOutcome.Allowed, d.Outcome);
    }

    [Fact]
    public void BudgetGate_blocks_per_voucher_cap()
    {
        var d = SponsorBudgetGate.Evaluate(120_000m, 0m, 1_000_000m, perVoucherCap: 100_000m);
        Assert.Equal(SponsorBudgetOutcome.ExceedsPerVoucherCap, d.Outcome);
    }

    [Fact]
    public void BudgetGate_blocks_total_budget()
    {
        var d = SponsorBudgetGate.Evaluate(120_000m, committedInPeriod: 950_000m, budgetTotal: 1_000_000m, perVoucherCap: 1_000_000m);
        Assert.Equal(SponsorBudgetOutcome.ExceedsBudget, d.Outcome);
    }

    [Fact]
    public void BudgetGate_period_start_is_stable()
    {
        var now = new DateTime(2026, 10, 18, 5, 0, 0, DateTimeKind.Utc);
        var start = SponsorBudgetGate.PeriodStart(now, 30);
        Assert.True(start <= now);
        Assert.True((now - start).TotalDays < 30);
        Assert.Equal(start, SponsorBudgetGate.PeriodStart(now.AddDays(1), 30));
    }

    // ---------------- Sqlite-backed services ----------------

    private sealed class DbCtx(DbContextOptions<AppDbContext> options) : AppDbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            Type[] allowed =
            [
                typeof(Wallet), typeof(WalletTransaction), typeof(SponsorObligation),
                typeof(BookingFeeReceivable), typeof(BookingFeeReceivablePayment),
            ];
            foreach (var entity in builder.Model.GetEntityTypes().ToArray())
                if (!allowed.Contains(entity.ClrType))
                    builder.Ignore(entity.ClrType);
        }
    }

    private sealed class FakePlatformWallet(AppDbContext ctx) : IPlatformWalletService
    {
        public const long PlatformUserId = 999;

        public Task<long> GetPlatformWalletUserIdAsync(CancellationToken ct = default) => Task.FromResult(PlatformUserId);
        public Task<long?> TryGetPlatformWalletUserIdAsync(CancellationToken ct = default) => Task.FromResult<long?>(PlatformUserId);
        public async Task<Wallet?> TryGetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default)
            => await GetOrCreatePlatformWalletAsync(now, ct);

        public async Task<Wallet> GetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default)
        {
            var wallet = (await ctx.Wallets.Where(w => w.UserId == PlatformUserId).ToListAsync(ct)).FirstOrDefault();
            if (wallet is null)
            {
                wallet = new Wallet { UserId = PlatformUserId, UpdatedAt = now };
                await ctx.Wallets.AddAsync(wallet, ct);
            }
            return wallet;
        }

        public Task<long?> TryGetPlatformWalletUserIdAsync(CancellationToken ct = default) => Task.FromResult<long?>(PlatformUserId);

        public Task<Wallet?> TryGetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default)
            => GetOrCreatePlatformWalletAsync(now, ct).ContinueWith(t => (Wallet?)t.Result, ct);
    }

    private sealed class NoopAudit : IAuditLogService
    {
        public Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId,
            object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
            string? entityType, string? action, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
            => throw new NotSupportedException();
    }

    private static async Task<(AppDbContext ctx, SqliteConnection conn)> CreateDbAsync()
    {
        var conn = new SqliteConnection("DataSource=:memory:");
        await conn.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(conn).Options;
        var ctx = new DbCtx(options);
        await ctx.Database.EnsureCreatedAsync();
        return (ctx, conn);
    }

    private static async Task<SponsorObligation> SeedObligationAsync(AppDbContext ctx, long bookingId, string sponsorType, decimal discount, decimal systemShare)
    {
        var obligation = SponsorObligationLifecycle.CreateObligation(
            bookingId, promotionId: 7, sponsorType, discount, systemShare, $"sponsor_obligation_{bookingId}");
        ctx.SponsorObligations.Add(obligation);
        await ctx.SaveChangesAsync();
        return obligation;
    }

    // -------- fee receivable --------

    [Fact]
    public async Task FeeReceivable_partial_then_full_then_idempotent()
    {
        var (ctx, conn) = await CreateDbAsync();
        using var _ = conn;
        var repo = new FeeReceivableRepository(ctx);
        var walletRepo = new WalletRepository(ctx);
        var svc = new FeeReceivableService(repo, new NoopAudit(), walletRepo, new FakePlatformWallet(ctx));

        var created = await svc.EnsureReceivableAsync(bookingId: 10, ownerId: 42, amountDue: 9_626m, "booking_fee_receivable_10");
        Assert.NotNull(created);
        Assert.Equal(FeeReceivableStatus.Pending, created!.Status);
        Assert.Equal(9_626m, created.AmountOutstanding);

        // Re-ensure is idempotent (returns same row).
        var again = await svc.EnsureReceivableAsync(10, 42, 9_626m, "booking_fee_receivable_10");
        Assert.Equal(created.Id, again!.Id);

        var partial = await svc.RecordCollectionAsync(10, new FeeReceivableCollectionRequest(5_000m, "PayOS", 555, "collect-1"));
        Assert.True(partial.Applied);
        Assert.Equal(FeeReceivableStatus.PartiallyPaid, partial.Receivable!.Status);
        Assert.Equal(4_626m, partial.Receivable.AmountOutstanding);

        // Duplicate key is idempotent (no double count).
        var dup = await svc.RecordCollectionAsync(10, new FeeReceivableCollectionRequest(5_000m, "PayOS", 555, "collect-1"));
        Assert.False(dup.Applied);
        Assert.Equal(4_626m, dup.Receivable!.AmountOutstanding);

        var final = await svc.RecordCollectionAsync(10, new FeeReceivableCollectionRequest(10_000m, "PayOS", 556, "collect-2"));
        Assert.True(final.Applied);
        Assert.Equal(FeeReceivableStatus.Paid, final.Receivable!.Status);
        Assert.Equal(0m, final.Receivable.AmountOutstanding);
        Assert.Equal(9_626m, final.Receivable.AmountCollected);

        var rows = await repo.GetPaymentsAsync(created.Id);
        Assert.Equal(2, rows.Count);

        // Platform wallet received the shortfall exactly once per collection.
        var platform = (await ctx.Wallets.ToListAsync()).Single(w => w.UserId == FakePlatformWallet.PlatformUserId);
        Assert.Equal(9_626m, platform.Balance);
        var revenue = await ctx.WalletTransactions.Where(t => t.Type == WalletTransactionType.PlatformFeeRevenue).ToListAsync();
        Assert.Equal(2, revenue.Count);
    }

    [Fact]
    public async Task FeeReceivable_waive_requires_admin_and_reason()
    {
        var (ctx, conn) = await CreateDbAsync();
        using var _ = conn;
        var repo = new FeeReceivableRepository(ctx);
        var svc = new FeeReceivableService(repo, new NoopAudit(), new WalletRepository(ctx), new FakePlatformWallet(ctx));
        await svc.EnsureReceivableAsync(bookingId: 11, ownerId: 42, amountDue: 9_626m, "booking_fee_receivable_11");

        await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.ValidationException>(
            () => svc.WaiveAsync(11, 0m, "ly do", adminUserId: 0));
        await Assert.ThrowsAsync<MoveVN.Application.Common.Exceptions.ValidationException>(
            () => svc.WaiveAsync(11, 0m, "", adminUserId: 5));

        var result = await svc.WaiveAsync(11, 0m, "Chính sách đối tác", adminUserId: 5);
        Assert.True(result.Applied);
        Assert.Equal(FeeReceivableStatus.Paid, result.Receivable!.Status);
        Assert.Equal(0m, result.Receivable.AmountOutstanding);

        var payments = await repo.GetPaymentsAsync(result.Receivable.Id);
        Assert.Single(payments);
        Assert.Equal(FeeReceivableService.WaiverMethod, payments[0].Method);

        // Waiver does not create platform revenue.
        Assert.Empty(await ctx.WalletTransactions.Where(t => t.Type == WalletTransactionType.PlatformFeeRevenue).ToListAsync());
    }

    // -------- sponsor disbursement --------

    [Fact]
    public async Task Disbursement_fails_when_platform_balance_insufficient()
    {
        var (ctx, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedObligationAsync(ctx, bookingId: 20, SponsorType.System, discount: 200_000m, systemShare: 200_000m);
        var svc = BuildDisbursement(ctx);

        var result = await svc.DisburseAsync(20, ownerId: 42, sponsorAmount: 200_000m, DateTime.UtcNow);
        Assert.Equal(SponsorDisbursementOutcome.InsufficientFunds, result.Outcome);
        Assert.Equal(200_000m, result.Shortfall);

        var obligation = await ctx.SponsorObligations.SingleAsync();
        Assert.Equal(SponsorObligationStatus.Pending, obligation.Status);
        Assert.Equal(0m, obligation.PaidAmount);
        Assert.Empty(await ctx.Wallets.Where(w => w.UserId == 42).ToListAsync());
        Assert.Empty(await ctx.WalletTransactions.ToListAsync());
    }

    [Fact]
    public async Task Disbursement_moves_money_once_and_marks_obligation_paid()
    {
        var (ctx, conn) = await CreateDbAsync();
        using var _ = conn;
        await SeedObligationAsync(ctx, bookingId: 21, SponsorType.System, discount: 200_000m, systemShare: 200_000m);
        ctx.Wallets.Add(new Wallet { UserId = FakePlatformWallet.PlatformUserId, Balance = 500_000m });
        await ctx.SaveChangesAsync();

        var svc = BuildDisbursement(ctx);
        var result = await svc.DisburseAsync(21, ownerId: 42, sponsorAmount: 200_000m, DateTime.UtcNow);
        Assert.Equal(SponsorDisbursementOutcome.Disbursed, result.Outcome);
        Assert.Equal(200_000m, result.Amount);

        var platform = await ctx.Wallets.SingleAsync(w => w.UserId == FakePlatformWallet.PlatformUserId);
        var owner = await ctx.Wallets.SingleAsync(w => w.UserId == 42);
        Assert.Equal(300_000m, platform.Balance);
        Assert.Equal(200_000m, owner.Balance);

        var obligation = await ctx.SponsorObligations.SingleAsync();
        Assert.Equal(SponsorObligationStatus.Paid, obligation.Status);
        Assert.Equal(200_000m, obligation.PaidAmount);

        var subsidyRows = await ctx.WalletTransactions.Where(t => t.Type == WalletTransactionType.SponsorSubsidy).ToListAsync();
        Assert.Equal(2, subsidyRows.Count);
        Assert.Equal(-200_000m, subsidyRows.Single(t => t.Amount < 0m).Amount);
        Assert.Equal(200_000m, subsidyRows.Single(t => t.Amount > 0m).Amount);

        // Retry is idempotent: no extra ledger row, no extra money moved.
        var retry = await svc.DisburseAsync(21, ownerId: 42, sponsorAmount: 200_000m, DateTime.UtcNow);
        Assert.Equal(SponsorDisbursementOutcome.AlreadyDisbursed, retry.Outcome);
        Assert.Equal(2, await ctx.WalletTransactions.CountAsync(t => t.Type == WalletTransactionType.SponsorSubsidy));
        Assert.Equal(300_000m, (await ctx.Wallets.SingleAsync(w => w.UserId == FakePlatformWallet.PlatformUserId)).Balance);
    }

    [Fact]
    public async Task Disbursement_no_obligation_is_not_paid()
    {
        var (ctx, conn) = await CreateDbAsync();
        using var _ = conn;
        ctx.Wallets.Add(new Wallet { UserId = FakePlatformWallet.PlatformUserId, Balance = 500_000m });
        await ctx.SaveChangesAsync();
        var svc = BuildDisbursement(ctx);

        var result = await svc.DisburseAsync(99, ownerId: 42, sponsorAmount: 100_000m, DateTime.UtcNow);
        Assert.Equal(SponsorDisbursementOutcome.NoObligation, result.Outcome);
        Assert.Empty(await ctx.WalletTransactions.ToListAsync());
    }

    private static SponsorDisbursementService BuildDisbursement(AppDbContext ctx)
        => new(new SponsorObligationRepository(ctx), new WalletRepository(ctx), new FakePlatformWallet(ctx), new NoopAudit());
}
