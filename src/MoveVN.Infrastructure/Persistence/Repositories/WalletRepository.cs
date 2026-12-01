using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using System.Linq.Expressions;
using MoveVN.Infrastructure.Persistence.Repositories.Bookings;

namespace MoveVN.Infrastructure.Persistence.Repositories;

public class WalletRepository : IWalletRepository
{
    private readonly AppDbContext _context;

    public WalletRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task AddAsync(Wallet wallet, CancellationToken cancellationToken = default)
    {
        await _context.Wallets.AddAsync(wallet, cancellationToken);
    }

    public async Task<MoveVN.Application.Modules.Wallets.DTOs.WalletFinancialTotals> GetFinancialTotalsAsync(long userId, CancellationToken ct = default)
    {
        var withdrawals = await _context.WithdrawalRequests.AsNoTracking().Where(x => x.UserId == userId)
            .Select(x => new { x.Amount, x.Status }).ToListAsync(ct);
        var income = await (from p in _context.WalletTransactions.AsNoTracking()
            join w in _context.Wallets.AsNoTracking() on p.WalletId equals w.Id
            join b in _context.Bookings.AsNoTracking() on p.ReferenceId equals (long?)b.Id
            where w.UserId == userId && b.OwnerId == userId && p.Status == "Completed"
                && (p.Type == "BookingEarning" || p.Type == "SponsorSubsidy" || p.Type == "Penalty" || p.Type == "BookingEarningReversal")
            select p.Amount).ToListAsync(ct);
        var adjustmentHistory = await (from log in BookingFinanceHistory.SurchargeReceipts(_context)
            join b in _context.Bookings.AsNoTracking() on log.EntityId equals (long?)b.Id
            where b.OwnerId == userId select log).ToListAsync(ct);
        var adjustments = adjustmentHistory.Select(BookingFinanceHistory.ReadSurcharge).Where(r => r.Type == "WalletSurchargeAdjustment").Select(r => r.Amount);
        return new(withdrawals.Where(x => x.Status is "Pending" or "Approved" or "NeedsManualReview").Sum(x => x.Amount),
            withdrawals.Where(x => x.Status == "Completed").Sum(x => x.Amount), income.Sum() + adjustments.Sum());
    }

    public async Task AddTransactionAsync(WalletTransaction transaction, CancellationToken cancellationToken = default)
    {
        await _context.WalletTransactions.AddAsync(transaction, cancellationToken);
    }

    public Task<bool> TransactionExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default)
        => _context.WalletTransactions.AnyAsync(transaction => transaction.IdempotencyKey == idempotencyKey, cancellationToken);

    public async Task<IReadOnlyList<Wallet>> FindAsync(Expression<Func<Wallet, bool>> predicate, CancellationToken cancellationToken = default)
    {
        return await _context.Wallets.Where(predicate).ToListAsync(cancellationToken);
    }

    public async Task<List<WalletTransaction>> FindTransactionsAsync(Expression<Func<WalletTransaction, bool>> predicate, CancellationToken cancellationToken = default)
    {
        return await _context.WalletTransactions.Where(predicate).ToListAsync(cancellationToken);
    }

    public async Task<Wallet?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        return await _context.Wallets.FindAsync(new object[] { id }, cancellationToken);
    }

    public void Update(Wallet wallet)
    {
        _context.Wallets.Update(wallet);
    }

    public async Task<(IReadOnlyList<WalletTransaction> Items, int TotalCount)> GetTransactionsPagedAsync(long walletId, int page, int pageSize, string? type = null, string? direction = null, CancellationToken cancellationToken = default)
    {
        var query = _context.WalletTransactions.Where(t => t.WalletId == walletId);
        
        if (!string.IsNullOrEmpty(type))
        {
            query = query.Where(t => t.Type == type);
        }

        if (direction == "credit")
        {
            query = query.Where(t => t.Amount > 0m);
        }
        else if (direction == "debit")
        {
            query = query.Where(t => t.Amount < 0m);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        
        var items = await query
            .OrderByDescending(t => t.CreatedAt)
            .ThenByDescending(t => t.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<(IReadOnlyList<(Wallet Wallet, string UserFullName, string UserEmail)> Items, int TotalCount)> GetAllWalletsPagedAsync(
        int page, int pageSize, string? keyword = null, CancellationToken cancellationToken = default)
    {
        var query = from w in _context.Wallets
                    join u in _context.Users on w.UserId equals u.Id
                    select new { Wallet = w, u.FullName, u.Email };

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            var kw = keyword.ToLower();
            query = query.Where(x => x.FullName.ToLower().Contains(kw) || x.Email.ToLower().Contains(kw));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var items = await query
            .OrderByDescending(x => x.Wallet.Balance)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        var result = items.Select(x => (x.Wallet, x.FullName, x.Email)).ToList();
        return (result, totalCount);
    }
}
