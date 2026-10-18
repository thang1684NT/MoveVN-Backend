using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using System.Text.Json;

namespace MoveVN.Application.Modules.Promotions.Services;

public class SponsorDisbursementService : ISponsorDisbursementService
{
    private readonly ISponsorObligationRepository _obligationRepo;
    private readonly IWalletRepository _walletRepo;
    private readonly IPlatformWalletService _platformWallet;
    private readonly IAuditLogService _auditLog;

    public SponsorDisbursementService(
        ISponsorObligationRepository obligationRepo,
        IWalletRepository walletRepo,
        IPlatformWalletService platformWallet,
        IAuditLogService auditLog)
    {
        _obligationRepo = obligationRepo;
        _walletRepo = walletRepo;
        _platformWallet = platformWallet;
        _auditLog = auditLog;
    }

    public async Task<SponsorDisbursementResult> DisburseAsync(
        long bookingId, long ownerId, decimal sponsorAmount, DateTime occurredAt, CancellationToken ct = default)
    {
        if (sponsorAmount <= 0m)
            return new(SponsorDisbursementOutcome.NothingDue, 0m, 0m, "Không có phần tài trợ cần chi.");
        if (ownerId <= 0)
            return new(SponsorDisbursementOutcome.NotPayable, 0m, 0m, "Thiếu chủ xe để chi tài trợ.");

        var obligation = await _obligationRepo.GetByIdempotencyKeyAsync($"sponsor_obligation_{bookingId}", ct);
        if (obligation is null)
            return new(SponsorDisbursementOutcome.NoObligation, 0m, 0m, "Chưa ghi nhận nghĩa vụ tài trợ cho booking.");
        if (obligation.Status == SponsorObligationStatus.Paid)
            return new(SponsorDisbursementOutcome.AlreadyDisbursed, 0m, 0m, "Nghĩa vụ đã được chi trả.");
        if (obligation.Status == SponsorObligationStatus.Cancelled)
            return new(SponsorDisbursementOutcome.NotPayable, 0m, 0m, "Nghĩa vụ đã bị hủy.");

        var remainingObligated = obligation.ObligatedAmount - obligation.PaidAmount - obligation.CancelledAmount;
        var amount = Math.Min(sponsorAmount, Math.Max(remainingObligated, 0m));
        if (amount <= 0m)
            return new(SponsorDisbursementOutcome.NothingDue, 0m, 0m, "Không còn phần tài trợ phải chi.");

        var disbKey = $"sponsor_disbursement_{bookingId}";
        var debitKey = $"{disbKey}_debit";
        var creditKey = $"{disbKey}_credit";
        if (await _walletRepo.TransactionExistsAsync(debitKey, ct)
            || await _walletRepo.TransactionExistsAsync(creditKey, ct))
        {
            return new(SponsorDisbursementOutcome.AlreadyDisbursed, 0m, 0m,
                "Phần tài trợ đã được chi (idempotent).");
        }

        var platformWallet = await _platformWallet.GetOrCreatePlatformWalletAsync(occurredAt, ct);
        await _obligationRepo.SaveChangesAsync(ct);
        platformWallet = (await _walletRepo.FindAsync(w => w.UserId == ((Wallet)platformWallet).UserId, ct)).FirstOrDefault()
            ?? platformWallet;

        var decision = SponsorFundingGate.Evaluate(amount, Math.Max(platformWallet.Balance, 0m), disbKey);
        if (decision.Outcome == SponsorFundingOutcome.HoldPending)
        {
            await _auditLog.LogAsync(null, "System", "SponsorDisbursement.Hold", "Booking", bookingId,
                null, JsonSerializer.Serialize(new { requested = amount, shortfall = decision.Shortfall }), ct: ct);
            return new(SponsorDisbursementOutcome.InsufficientFunds, 0m, decision.Shortfall,
                $"Ví nền tảng thiếu {decision.Shortfall:N0}đ để chi tài trợ; giữ nghĩa vụ để chi sau.");
        }

        if (obligation.Status is SponsorObligationStatus.Pending or SponsorObligationStatus.OnHold)
        {
            SponsorObligationLifecycle.GrantEligibility(
                obligation, obligation.ObligatedAmount - obligation.CancelledAmount);
        }

        platformWallet.Balance -= amount;
        platformWallet.TotalSpent += amount;
        platformWallet.UpdatedAt = occurredAt;
        _walletRepo.Update(platformWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = platformWallet.Id,
            Type = WalletTransactionType.SponsorSubsidy,
            Amount = -amount,
            BalanceAfter = platformWallet.Balance,
            ReferenceId = bookingId,
            IdempotencyKey = debitKey,
            Note = $"Chi tài trợ voucher cho booking #{bookingId}",
            Status = "Completed",
            CreatedAt = occurredAt,
        }, ct);

        var ownerWallet = (await _walletRepo.FindAsync(w => w.UserId == ownerId, ct)).FirstOrDefault();
        if (ownerWallet is null)
        {
            ownerWallet = new Wallet { UserId = ownerId, UpdatedAt = occurredAt };
            await _walletRepo.AddAsync(ownerWallet, ct);
            await _obligationRepo.SaveChangesAsync(ct);
        }

        ownerWallet.Balance += amount;
        ownerWallet.TotalEarned += amount;
        ownerWallet.UpdatedAt = occurredAt;
        _walletRepo.Update(ownerWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = ownerWallet.Id,
            Type = WalletTransactionType.SponsorSubsidy,
            Amount = amount,
            BalanceAfter = ownerWallet.Balance,
            ReferenceId = bookingId,
            IdempotencyKey = creditKey,
            Note = $"Nhận tài trợ voucher từ nền tảng cho booking #{bookingId}",
            Status = "Completed",
            CreatedAt = occurredAt,
        }, ct);

        SponsorObligationLifecycle.RecordPayment(obligation, amount);
        _obligationRepo.Update(obligation);
        await _obligationRepo.SaveChangesAsync(ct);

        await _auditLog.LogAsync(null, "System", "SponsorDisbursement.Paid", "Booking", bookingId,
            null, JsonSerializer.Serialize(new
            {
                amount,
                ownerId,
                obligationId = obligation.Id,
                obligationStatus = obligation.Status,
                paidAmount = obligation.PaidAmount,
            }), ct: ct);

        return new(SponsorDisbursementOutcome.Disbursed, amount, 0m, null!);
    }
}
