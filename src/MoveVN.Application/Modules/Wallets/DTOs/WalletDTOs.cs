using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Wallets.DTOs;

public record WalletDto(
    long Id,
    long UserId,
    decimal Balance,
    decimal TotalEarned,
    decimal TotalSpent,
    DateTime UpdatedAt
)
{
    public decimal PendingWithdrawalAmount { get; init; }
    public decimal CompletedWithdrawalAmount { get; init; }
    public decimal RentalIncome { get; init; }
}

public sealed record WalletFinancialTotals(decimal PendingWithdrawalAmount, decimal CompletedWithdrawalAmount, decimal RentalIncome);

public record WalletTransactionDto(
    long Id,
    long WalletId,
    string Type,
    decimal Amount,
    decimal BalanceAfter,
    string? Note,
    DateTime CreatedAt,
    long? ReferenceId = null,
    string Status = "Completed"
);

public record WalletTransactionListRequest(
    int Page = 1,
    int PageSize = 10,
    string? Type = null,
    // "credit" = tiền vào (amount > 0), "debit" = tiền ra (amount < 0); null = tất cả.
    string? Direction = null
);

public record AdminWalletListItem(
    long WalletId,
    long UserId,
    string UserFullName,
    string UserEmail,
    decimal Balance,
    decimal TotalEarned,
    decimal TotalSpent,
    DateTime UpdatedAt
);

public record AdminWalletDetail(
    WalletDto Wallet,
    string UserFullName,
    string UserEmail,
    List<WalletTransactionDto> Transactions,
    int TransactionTotalCount
);

public class AdjustBalanceRequest
{
    public decimal Amount { get; set; }
    public string Note { get; set; } = "";
    public string IdempotencyKey { get; set; } = "";
}

