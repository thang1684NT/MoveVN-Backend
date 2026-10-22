using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Payments.Services;
using MoveVN.Application.Modules.Promotions.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using System.Text.Json;

namespace MoveVN.Application.Modules.Promotions.Services;

public class FeeReceivableService : IFeeReceivableService
{
    public const string WaiverMethod = "Waiver";

    private readonly IFeeReceivableRepository _repo;
    private readonly IAuditLogService _auditLog;
    private readonly IWalletRepository? _walletRepo;
    private readonly IPlatformWalletService? _platformWallet;

    public FeeReceivableService(
        IFeeReceivableRepository repo,
        IAuditLogService auditLog,
        IWalletRepository? walletRepo = null,
        IPlatformWalletService? platformWallet = null)
    {
        _repo = repo;
        _auditLog = auditLog;
        _walletRepo = walletRepo;
        _platformWallet = platformWallet;
    }

    public async Task<BookingFeeReceivable?> EnsureReceivableAsync(
        long bookingId, long ownerId, decimal amountDue, string idempotencyKey, CancellationToken ct = default)
    {
        var existing = await _repo.GetByBookingAsync(bookingId, ct);
        if (existing is not null)
            return existing;

        var due = Math.Round(Math.Max(amountDue, 0m), 0);
        if (due <= 0m)
            return null;

        var now = DateTime.UtcNow;
        var receivable = new BookingFeeReceivable
        {
            BookingId = bookingId,
            OwnerId = ownerId,
            AmountDue = due,
            AmountCollected = 0m,
            AmountOutstanding = due,
            Status = FeeReceivableStatus.Pending,
            IdempotencyKey = idempotencyKey.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };

        await _repo.AddAsync(receivable, ct);
        try
        {
            await _repo.SaveChangesAsync(ct);
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            // Unique BookingId backstop: another request created it concurrently.
            var raced = await _repo.GetByBookingAsync(bookingId, ct);
            if (raced is not null)
                return raced;
            throw;
        }

        await _auditLog.LogAsync(null, "System", "FeeReceivable.Created", "Booking", bookingId,
            null, JsonSerializer.Serialize(new { ownerId, amountDue = due }), ct: ct);
        return receivable;
    }

    public Task<BookingFeeReceivable?> GetByBookingAsync(long bookingId, CancellationToken ct = default)
        => _repo.GetByBookingAsync(bookingId, ct);

    public async Task<bool> HasOutstandingAsync(long bookingId, CancellationToken ct = default)
    {
        var receivable = await _repo.GetByBookingAsync(bookingId, ct);
        return receivable is not null && receivable.AmountOutstanding > 0m;
    }

    public async Task<List<BookingFeeReceivablePayment>> GetPaymentsAsync(long bookingId, CancellationToken ct = default)
    {
        var receivable = await _repo.GetByBookingAsync(bookingId, ct);
        return receivable is null ? new List<BookingFeeReceivablePayment>() : await _repo.GetPaymentsAsync(receivable.Id, ct);
    }

    public async Task<decimal> GetOutstandingByOwnerAsync(long ownerId, CancellationToken ct = default)
    {
        var open = await _repo.GetOutstandingByOwnerAsync(ownerId, ct);
        return open.Sum(r => r.AmountOutstanding);
    }

    public async Task<FeeReceivableResult> RecordCollectionAsync(
        long bookingId, FeeReceivableCollectionRequest request, CancellationToken ct = default)
    {
        var receivable = await _repo.GetByBookingAsync(bookingId, ct);
        if (receivable is null)
            return new FeeReceivableResult(null, false, "Không có khoản phải thu cho booking này.");
        if (receivable.AmountOutstanding <= 0m)
            return new FeeReceivableResult(receivable, false, "Khoản phải thu đã tất toán.");

        var key = request.IdempotencyKey?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(key))
            throw new ValidationException(["IdempotencyKey bắt buộc cho mọi lần thu."]);

        if (await _repo.PaymentExistsAsync(key, ct))
            return new FeeReceivableResult(receivable, false, "Lần thu này đã được ghi nhận (idempotent).");

        var amount = Math.Round(Math.Min(Math.Max(request.Amount, 0m), receivable.AmountOutstanding), 0);
        if (amount <= 0m)
            return new FeeReceivableResult(receivable, false, "Số tiền thu không hợp lệ.");

        var now = DateTime.UtcNow;
        await _repo.AddPaymentAsync(new BookingFeeReceivablePayment
        {
            FeeReceivableId = receivable.Id,
            BookingId = bookingId,
            Amount = amount,
            Method = string.IsNullOrWhiteSpace(request.Method) ? "Manual" : request.Method.Trim(),
            ReferenceId = request.ReferenceId,
            IdempotencyKey = key,
            Note = request.Note,
            CreatedAt = now,
        }, ct);

        ApplyCollection(receivable, amount, now);
        _repo.Update(receivable);
        await _repo.SaveChangesAsync(ct);

        await CreditPlatformFeeRevenueAsync(bookingId, receivable.Id, amount, key, now, ct);

        await _auditLog.LogAsync(null, "System", "FeeReceivable.Collected", "Booking", bookingId,
            null, JsonSerializer.Serialize(new
            {
                amount,
                method = request.Method,
                referenceId = request.ReferenceId,
                outstanding = receivable.AmountOutstanding,
                status = receivable.Status,
            }), ct: ct);

        return new FeeReceivableResult(receivable, true, null);
    }

    public async Task<FeeReceivableResult> WaiveAsync(
        long bookingId, decimal amount, string reason, long adminUserId, CancellationToken ct = default)
    {
        if (adminUserId <= 0)
            throw new ValidationException(["Chỉ Admin được quyền miễn khoản phải thu."]);
        if (string.IsNullOrWhiteSpace(reason))
            throw new ValidationException(["Lý do miễn khoản phải thu là bắt buộc."]);

        var receivable = await _repo.GetByBookingAsync(bookingId, ct);
        if (receivable is null)
            return new FeeReceivableResult(null, false, "Không có khoản phải thu cho booking này.");
        if (receivable.AmountOutstanding <= 0m)
            return new FeeReceivableResult(receivable, false, "Khoản phải thu đã tất toán.");

        var waiveAmount = amount <= 0m
            ? receivable.AmountOutstanding
            : Math.Round(Math.Min(amount, receivable.AmountOutstanding), 0);
        if (waiveAmount <= 0m)
            return new FeeReceivableResult(receivable, false, "Số tiền miễn không hợp lệ.");

        var now = DateTime.UtcNow;
        var key = $"fee_receivable_waiver_{bookingId}_{receivable.AmountCollected}";
        if (await _repo.PaymentExistsAsync(key, ct))
            return new FeeReceivableResult(receivable, false, "Lần miễn này đã được ghi nhận (idempotent).");

        await _repo.AddPaymentAsync(new BookingFeeReceivablePayment
        {
            FeeReceivableId = receivable.Id,
            BookingId = bookingId,
            Amount = waiveAmount,
            Method = WaiverMethod,
            IdempotencyKey = key,
            Note = reason,
            CreatedAt = now,
        }, ct);

        ApplyCollection(receivable, waiveAmount, now);
        _repo.Update(receivable);
        await _repo.SaveChangesAsync(ct);

        await _auditLog.LogAsync(adminUserId, "Admin", "FeeReceivable.Waived", "Booking", bookingId,
            null, JsonSerializer.Serialize(new
            {
                amount = waiveAmount,
                reason,
                outstanding = receivable.AmountOutstanding,
                status = receivable.Status,
            }), ct: ct);

        return new FeeReceivableResult(receivable, true, null);
    }

    private static void ApplyCollection(BookingFeeReceivable receivable, decimal amount, DateTime now)
    {
        receivable.AmountCollected += amount;
        receivable.AmountOutstanding = Math.Max(receivable.AmountDue - receivable.AmountCollected, 0m);
        receivable.Status = receivable.AmountOutstanding == 0m
            ? FeeReceivableStatus.Paid
            : FeeReceivableStatus.PartiallyPaid;
        receivable.UpdatedAt = now;
    }

    /// <summary>
    /// Credits the received shortfall into the platform wallet ledger. Idempotent
    /// per collection key; only run for verified collections (never for waivers).
    /// </summary>
    private async Task CreditPlatformFeeRevenueAsync(
        long bookingId, long receivableId, decimal amount, string key, DateTime now, CancellationToken ct)
    {
        if (_walletRepo is null || _platformWallet is null || amount <= 0m)
            return;

        var creditKey = $"fee_receivable_revenue_{receivableId}_{key}";
        if (await _walletRepo.TransactionExistsAsync(creditKey, ct))
            return;

        var platformWallet = await _platformWallet.GetOrCreatePlatformWalletAsync(now, ct);
        await _repo.SaveChangesAsync(ct);
        platformWallet = (await _walletRepo.FindAsync(w => w.UserId == platformWallet.UserId, ct)).FirstOrDefault()
            ?? platformWallet;

        platformWallet.Balance += amount;
        platformWallet.TotalEarned += amount;
        platformWallet.UpdatedAt = now;
        _walletRepo.Update(platformWallet);
        await _walletRepo.AddTransactionAsync(new WalletTransaction
        {
            WalletId = platformWallet.Id,
            Type = WalletTransactionType.PlatformFeeRevenue,
            Amount = amount,
            BalanceAfter = platformWallet.Balance,
            ReferenceId = bookingId,
            IdempotencyKey = creditKey,
            Note = $"Thu phí sàn còn thiếu của booking #{bookingId}",
            Status = "Completed",
            CreatedAt = now,
        }, ct);
        await _repo.SaveChangesAsync(ct);
    }
}
