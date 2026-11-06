using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Api.Services;

/// <summary>Dispatch committed automatic withdrawals and reconcile bank transfers.</summary>
public sealed class BookingPayoutBackgroundService(
    IServiceScopeFactory scopes, ILogger<BookingPayoutBackgroundService> logger, IConfiguration configuration) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Công tắc tạm tắt đối soát payout để hết log lỗi khi kênh PayOS chưa sẵn sàng.
        // Bật lại khi làm tiếp: "Payout:EnableReconciliation": true trong appsettings
        // hoặc env Payout__EnableReconciliation=true (ưu tiên hơn appsettings).
        if (!configuration.GetValue("Payout:EnableReconciliation", false))
        {
            logger.LogInformation("Payout reconciliation disabled by config (Payout:EnableReconciliation=false).");
            return;
        }

        // Chi trả thủ công: chưa cấu hình kênh PayOS payout nên không có gì để đối soát.
        // Tắt hẳn vòng quét để tránh log lỗi lặp mỗi 30s và tránh tự động duyệt sai.
        using (var probe = scopes.CreateScope())
        {
            var payOs = probe.ServiceProvider.GetRequiredService<IPayOsService>();
            if (!payOs.IsPayoutConfigured)
            {
                logger.LogInformation(
                    "PayOS payout chưa được cấu hình (PAYOS_PAYOUT__*). Bỏ qua đối soát tự động — admin chi trả thủ công qua QR.");
                return;
            }
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(30));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { await RunOnceAsync(stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception ex) { logger.LogError(ex, "Payout reconciliation scan failed"); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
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
