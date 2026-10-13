using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

/// <summary>Dispatch committed automatic withdrawals and reconcile bank transfers.</summary>
public sealed class BookingPayoutBackgroundService(
    IServiceScopeFactory scopes, ILogger<BookingPayoutBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try { await RunOnceAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Payout reconciliation scan failed"); }
        }
    }

    public async Task RunOnceAsync(CancellationToken ct)
    {
        using var scan = scopes.CreateScope();
        var db = scan.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = await (from w in db.WithdrawalRequests.AsNoTracking()
                         where w.Status == "Approved" || w.Status == "NeedsManualReview"
                             || (w.Status == "Pending" && db.WalletTransactions.Any(t =>
                                 t.Id == w.WalletTransactionId
                                 && t.IdempotencyKey.StartsWith("auto_payout_booking_")
                                 && (t.Type == WalletTransactionType.AutoPayout || t.Type == WalletTransactionType.Withdrawal)))
                         orderby w.ProcessedAt, w.Id
                         select w.Id).ToListAsync(ct);
        foreach (var id in ids)
        {
            // A fresh context per instruction prevents one failed transaction contaminating others.
            using var scope = scopes.CreateScope();
            try
            {
                var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var withdrawal = await context.WithdrawalRequests.SingleAsync(w => w.Id == id, ct);
                var service = scope.ServiceProvider.GetRequiredService<IWithdrawalService>();
                if (withdrawal.Status == "Pending")
                    await service.ApproveAsync(id, withdrawal.UserId, new ProcessWithdrawalRequest
                        { Note = "Automatic booking payout" }, ct, "System");
                if (withdrawal.Status is "Approved" or "NeedsManualReview")
                {
                    if (withdrawal.ProcessedAt < DateTime.UtcNow.AddMinutes(-15))
                        logger.LogError(
                            "PAYOUT_RECONCILIATION_OVERDUE: withdrawal {WithdrawalId} has remained {Status} since {ProcessedAt}",
                            withdrawal.Id, withdrawal.Status, withdrawal.ProcessedAt);
                    await service.ReconcileAsync(id, withdrawal.ProcessedBy ?? withdrawal.UserId, ct, "System");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { logger.LogWarning(ex, "Payout {WithdrawalId} remains pending reconciliation", id); }
        }
    }
}
