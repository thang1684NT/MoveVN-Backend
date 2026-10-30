using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class BookingPayoutBackgroundServiceTests
{
    private sealed class Calls
    {
        public List<long> Approved { get; } = [];
        public List<long> Reconciled { get; } = [];
    }

    private sealed class FakeWithdrawalService(AppDbContext db, Calls calls) : IWithdrawalService
    {
        public Task<WithdrawalRequestDto> GetByIdAsync(long withdrawalId, CancellationToken ct = default)
            => throw new NotSupportedException();
        public async Task<WithdrawalRequestDto> ApproveAsync(long id, long actorId, ProcessWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
        {
            calls.Approved.Add(id);
            var row = await db.WithdrawalRequests.FindAsync([id], ct);
            row!.Status = "Approved";
            row.ProcessedAt = DateTime.UtcNow;
            await db.SaveChangesAsync(ct);
            return Dto(row);
        }

        public async Task<WithdrawalRequestDto> ReconcileAsync(long id, long actorId, CancellationToken ct = default, string actorRole = "System")
        {
            calls.Reconciled.Add(id);
            return Dto((await db.WithdrawalRequests.FindAsync([id], ct))!);
        }

        private static WithdrawalRequestDto Dto(WithdrawalRequest w) => new(w.Id, w.UserId, null, null,
            w.Amount, w.BankAccountNumber, w.BankName, w.BankAccountHolderName, w.BankBin, w.Status,
            w.ProcessedBy, null, w.ProcessNote, w.ExternalTransactionRef, w.ProcessedAt, w.CreatedAt);

        public Task<WithdrawalRequestDto> CreateAsync(long userId, CreateWithdrawalRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> CancelAsync(long userId, long withdrawalId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(List<WithdrawalRequestDto> Items, int TotalCount)> GetMyWithdrawalsAsync(long userId, WithdrawalListRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<(List<WithdrawalRequestDto> Items, int TotalCount)> GetAllWithdrawalsAsync(WithdrawalListRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> CompleteAsync(long withdrawalId, long staffId, ProcessWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff") => throw new NotSupportedException();
        public Task<WithdrawalRequestDto> RejectAsync(long withdrawalId, long staffId, RejectWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff") => throw new NotSupportedException();
        public Task<OwnerBankDetailsDto> GetBankAccountAsync(long userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RequestBankAccountOtpAsync(long userId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task VerifyBankAccountOtpAsync(long userId, VerifyBankAccountOtpRequest request, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<decimal> GetPayOsBalanceAsync(CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task RunOnce_DispatchesAutoPayout_AndReconcilesAllUncertainOutcomes()
    {
        var services = new ServiceCollection();
        var databaseName = Guid.NewGuid().ToString();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
        services.AddSingleton<Calls>();
        services.AddScoped<IWithdrawalService, FakeWithdrawalService>();
        await using var provider = services.BuildServiceProvider();

        long autoId;
        long legacyUncertainId;
        long manualPendingId;
        await using (var scope = provider.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.WalletTransactions.AddRange(
                new WalletTransaction { Id = 1, WalletId = 1, Type = WalletTransactionType.AutoPayout, Amount = -100_000m, BalanceAfter = 0m, IdempotencyKey = "auto_payout_booking_123", Status = "Pending" },
                new WalletTransaction { Id = 2, WalletId = 1, Type = WalletTransactionType.Withdrawal, Amount = -50_000m, BalanceAfter = 0m, IdempotencyKey = "worker_manual", Status = "Pending" });
            var auto = Request(1, "Pending");
            var legacyUncertain = Request(999, "NeedsManualReview"); // ledger row missing: still must be surfaced.
            var manualPending = Request(2, "Pending");
            db.WithdrawalRequests.AddRange(auto, legacyUncertain, manualPending);
            await db.SaveChangesAsync();
            autoId = auto.Id;
            legacyUncertainId = legacyUncertain.Id;
            manualPendingId = manualPending.Id;
        }

        var worker = new BookingPayoutBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<BookingPayoutBackgroundService>.Instance,
            new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build());
        await worker.RunOnceAsync(default);

        var calls = provider.GetRequiredService<Calls>();
        calls.Approved.Should().Equal(autoId);
        calls.Reconciled.Should().BeEquivalentTo([autoId, legacyUncertainId]);
        calls.Approved.Should().NotContain(manualPendingId);

        static WithdrawalRequest Request(long txId, string status) => new()
        {
            UserId = 1,
            WalletTransactionId = txId,
            Amount = 100_000m,
            BankAccountNumber = "123456789",
            BankName = "VIETCOMBANK",
            BankAccountHolderName = "OWNER",
            Status = status,
            ProcessedAt = DateTime.UtcNow
        };
    }
}
