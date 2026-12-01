using MoveVN.Domain.Entities;
using System.Linq.Expressions;

namespace MoveVN.Application.Modules.Payments.Interfaces;

public interface IWalletRepository
{
    Task<MoveVN.Application.Modules.Wallets.DTOs.WalletFinancialTotals> GetFinancialTotalsAsync(long userId, CancellationToken ct = default)
        => Task.FromResult(new MoveVN.Application.Modules.Wallets.DTOs.WalletFinancialTotals(0, 0, 0));
    Task<Wallet?> GetByIdAsync(long id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Wallet>> FindAsync(Expression<Func<Wallet, bool>> predicate, CancellationToken cancellationToken = default);
    Task AddAsync(Wallet wallet, CancellationToken cancellationToken = default);
    void Update(Wallet wallet);

    Task AddTransactionAsync(WalletTransaction transaction, CancellationToken cancellationToken = default);
    Task<bool> TransactionExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default);
    Task<List<WalletTransaction>> FindTransactionsAsync(Expression<Func<WalletTransaction, bool>> predicate, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<WalletTransaction> Items, int TotalCount)> GetTransactionsPagedAsync(long walletId, int page, int pageSize, string? type = null, string? direction = null, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<(Wallet Wallet, string UserFullName, string UserEmail)> Items, int TotalCount)> GetAllWalletsPagedAsync(int page, int pageSize, string? keyword = null, CancellationToken cancellationToken = default);
}
