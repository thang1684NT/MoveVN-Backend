using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.Wallets.DTOs;
using MoveVN.Application.Modules.Wallets.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;

namespace MoveVN.Application.Modules.Wallets.Services;

public class AdminWalletService : IAdminWalletService
{
    private readonly IWalletRepository _walletRepo;
    private readonly IUserRepository _userRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogService _auditLog;

    public AdminWalletService(IWalletRepository walletRepo, IUserRepository userRepo, IUnitOfWork unitOfWork, IAuditLogService auditLog)
    {
        _walletRepo = walletRepo;
        _userRepo = userRepo;
        _unitOfWork = unitOfWork;
        _auditLog = auditLog;
    }

    public async Task<(List<AdminWalletListItem> Items, int TotalCount)> GetAllWalletsAsync(int page, int pageSize, string? keyword, CancellationToken ct = default)
    {
        var (items, totalCount) = await _walletRepo.GetAllWalletsPagedAsync(page, pageSize, keyword, ct);

        var dtos = items.Select(x => new AdminWalletListItem(
            x.Wallet.Id, x.Wallet.UserId, x.UserFullName, x.UserEmail,
            x.Wallet.Balance, x.Wallet.TotalEarned, x.Wallet.TotalSpent, x.Wallet.UpdatedAt
        )).ToList();

        return (dtos, totalCount);
    }

    public async Task<AdminWalletDetail> GetWalletByUserIdAsync(long userId, int txPage, int txPageSize, CancellationToken ct = default)
    {
        var user = await _userRepo.GetByIdAsync(userId, ct)
            ?? throw new NotFoundException("Người dùng không tồn tại.");

        var wallets = await _walletRepo.FindAsync(w => w.UserId == userId, ct);
        var wallet = wallets.FirstOrDefault()
            ?? throw new NotFoundException("Người dùng chưa có ví.");

        var (txItems, txTotalCount) = await _walletRepo.GetTransactionsPagedAsync(wallet.Id, txPage, txPageSize, null, ct);

        var walletDto = new WalletDto(wallet.Id, wallet.UserId, wallet.Balance, wallet.TotalEarned, wallet.TotalSpent, wallet.UpdatedAt);
        var txDtos = txItems.Select(t => new WalletTransactionDto(t.Id, t.WalletId, t.Type, t.Amount, t.BalanceAfter, t.Note, t.CreatedAt, t.ReferenceId, t.Status)).ToList();

        return new AdminWalletDetail(walletDto, user.FullName, user.Email, txDtos, txTotalCount);
    }

    public async Task<WalletDto> AdjustBalanceAsync(long userId, decimal amount, string note, string idempotencyKey, long adminId, CancellationToken ct = default)
    {
        if (amount == 0m || amount != decimal.Truncate(amount) || string.IsNullOrWhiteSpace(note))
            throw new ValidationException(["Điều chỉnh ví cần số tiền nguyên VND khác 0 và lý do đối soát."]);
        if (!Guid.TryParse(idempotencyKey, out var requestId))
            throw new ValidationException(["Thiếu mã chống trùng hợp lệ cho lần điều chỉnh ví."]);
        note = note.Trim();
        var key = $"admin_adjust_{adminId}_{requestId:N}";
        Wallet wallet = null!;
        var oldBalance = 0m;
        var applied = false;
        await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            wallet = (await _walletRepo.FindAsync(w => w.UserId == userId, innerCt)).SingleOrDefault()!;
            if (wallet is null)
            {
                wallet = new Wallet { UserId = userId };
                await _walletRepo.AddAsync(wallet, innerCt);
                await _unitOfWork.SaveChangesAsync(innerCt);
            }
            var existing = (await _walletRepo.FindTransactionsAsync(t => t.IdempotencyKey == key, innerCt)).SingleOrDefault();
            if (existing is not null)
            {
                if (existing.WalletId != wallet.Id || existing.Amount != amount || existing.Note != note)
                    throw new ValidationException(["Mã chống trùng đã được dùng cho nội dung điều chỉnh khác."]);
                return;
            }
            oldBalance = wallet.Balance;
            if (oldBalance + amount < 0m)
                throw new ValidationException(["Không thể điều chỉnh làm số dư ví âm."]);
            await _walletRepo.AddTransactionAsync(new WalletTransaction
            {
                WalletId = wallet.Id, Type = WalletTransactionType.AdminAdjust,
                Amount = amount, BalanceAfter = wallet.Balance + amount,
                IdempotencyKey = key, Note = note, Status = "Completed"
            }, innerCt);
            wallet.Balance += amount;
            if (amount > 0) wallet.TotalEarned += amount;
            else wallet.TotalSpent += Math.Abs(amount);
            _walletRepo.Update(wallet);
            await _unitOfWork.SaveChangesAsync(innerCt);
            applied = true;
        }, ct);

        if (applied)
            await _auditLog.LogAsync(adminId, "Admin", "Wallet.AdminAdjust", "Wallet", wallet.Id,
                new { OldBalance = oldBalance }, new { NewBalance = wallet.Balance, Amount = amount, Note = note, RequestId = requestId }, ct: ct);

        return new WalletDto(wallet.Id, wallet.UserId, wallet.Balance, wallet.TotalEarned, wallet.TotalSpent, wallet.UpdatedAt);
    }
}
