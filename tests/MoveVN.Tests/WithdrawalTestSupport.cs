using System.Linq.Expressions;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Owner.DTOs;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Application.Modules.Withdrawals.Services;
using MoveVN.Domain.Common;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Enums;

namespace MoveVN.Tests;

internal sealed class WithdrawalFixture
{
    public FakeWithdrawalRepository Withdrawals { get; } = new();
    public FakeWalletRepository Wallets { get; } = new();
    public FakeWithdrawalUserRepository Users { get; } = new();
    public FakeUnitOfWork UnitOfWork { get; } = new();
    public FakeAuditLogService AuditLogs { get; } = new();
    public CapturingWithdrawalNotificationService Notifications { get; } = new();
    public FakeOtpService Otp { get; } = new();
    public FakePayOsService PayOs { get; } = new();
    public FakeWithdrawalAuditLogService WithdrawalAuditLogs { get; } = new();
    public FakeSystemConfigService SystemConfigs { get; } = new();
    public WithdrawalService Service { get; }

    public WithdrawalFixture()
    {
        Service = new WithdrawalService(
            Withdrawals,
            Wallets,
            Users,
            UnitOfWork,
            AuditLogs,
            Notifications,
            Otp,
            PayOs,
            WithdrawalAuditLogs,
            SystemConfigs,
            NullLogger<WithdrawalService>.Instance);
    }

    public static WithdrawalRequest Withdrawal(string status = "Pending") => new()
    {
        Id = 10,
        UserId = 1,
        WalletTransactionId = 99,
        Amount = 100000m,
        BankAccountNumber = "123456789",
        BankName = "MB Bank",
        BankAccountHolderName = "Owner One",
        BankBin = "970422",
        Status = status,
        CreatedAt = DateTime.UtcNow.AddDays(-1)
    };
}

internal sealed class FakeWithdrawalRepository : IWithdrawalRepository
{
    public List<WithdrawalRequest> Items { get; } = [];
    public WithdrawalRequest? Item { get; set; }
    public WithdrawalRequest? Updated { get; private set; }

    public Task<WithdrawalRequest?> GetByIdAsync(long id, CancellationToken ct = default)
        => Task.FromResult(Item is not null && Item.Id == id ? Item : Items.FirstOrDefault(x => x.Id == id));

    public Task<IReadOnlyList<WithdrawalRequest>> FindAsync(Expression<Func<WithdrawalRequest, bool>> predicate, CancellationToken ct = default)
        => Task.FromResult<IReadOnlyList<WithdrawalRequest>>(Items.AsQueryable().Where(predicate).ToList());

    public Task AddAsync(WithdrawalRequest request, CancellationToken ct = default)
    {
        request.Id = request.Id == 0 ? 100 + Items.Count : request.Id;
        Items.Add(request);
        Item = request;
        return Task.CompletedTask;
    }

    public void Update(WithdrawalRequest request) => Updated = request;

    public Task<(IReadOnlyList<WithdrawalRequest> Items, int TotalCount)> GetPagedAsync(int page, int pageSize, string? status = null, long? userId = null, CancellationToken ct = default)
        => throw new NotImplementedException();
}

internal sealed class FakeWalletRepository : IWalletRepository
{
    public List<Wallet> Wallets { get; } = [new Wallet { Id = 7, UserId = 1, Balance = 200000m, TotalSpent = 100000m }];
    public List<WalletTransaction> Transactions { get; } = [];
    public WalletTransaction ReservedTransaction { get; } = new()
    {
        Id = 99, WalletId = 7, Type = WalletTransactionType.Withdrawal,
        Amount = -100000m, BalanceAfter = 200000m, IdempotencyKey = "withdrawal_freeze_test", Status = "Pending"
    };
    public Wallet? Updated { get; private set; }

    public Task<Wallet?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
        => Task.FromResult(Wallets.FirstOrDefault(x => x.Id == id));

    public Task<IReadOnlyList<Wallet>> FindAsync(Expression<Func<Wallet, bool>> predicate, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<Wallet>>(Wallets.AsQueryable().Where(predicate).ToList());

    public Task<List<WalletTransaction>> FindTransactionsAsync(Expression<Func<WalletTransaction, bool>> predicate, CancellationToken cancellationToken = default)
        => Task.FromResult(Transactions.Append(ReservedTransaction).AsQueryable().Where(predicate).ToList());

    public Task AddAsync(Wallet wallet, CancellationToken cancellationToken = default)
    {
        Wallets.Add(wallet);
        return Task.CompletedTask;
    }

    public void Update(Wallet wallet) => Updated = wallet;

    public Task AddTransactionAsync(WalletTransaction transaction, CancellationToken cancellationToken = default)
    {
        transaction.Id = transaction.Id == 0 ? Transactions.Count + 1 : transaction.Id;
        Transactions.Add(transaction);
        return Task.CompletedTask;
    }

    public Task<bool> TransactionExistsAsync(string idempotencyKey, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<(IReadOnlyList<WalletTransaction> Items, int TotalCount)> GetTransactionsPagedAsync(long walletId, int page, int pageSize, string? type = null, string? direction = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<(IReadOnlyList<(Wallet Wallet, string UserFullName, string UserEmail)> Items, int TotalCount)> GetAllWalletsPagedAsync(int page, int pageSize, string? keyword = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
}

internal sealed class FakeWithdrawalUserRepository : IUserRepository
{
    public User? User { get; set; } = new() { Id = 1, FullName = "Owner One", Email = "owner@test.com" };
    public OwnerProfile? OwnerProfile { get; set; } = new()
    {
        Id = 2,
        UserId = 1,
        BankAccountNumber = "123456789",
        BankName = "MB Bank",
        BankAccountHolderName = "Owner One",
        BankBin = "970422"
    };

    public Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default) => Task.FromResult(User is not null && User.Id == id ? User : null);
    public Task<OwnerProfile?> GetOwnerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult(OwnerProfile is not null && OwnerProfile.UserId == userId ? OwnerProfile : null);
    public void UpdateOwnerProfile(OwnerProfile profile) => OwnerProfile = profile;
    public Task<User?> GetByIdTrackedAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<User?> GetByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<bool> ExistsByEmailAsync(string email, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<bool> ExistsByPhoneAsync(string phone, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task AddAsync(User user, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task AddCustomerProfileAsync(CustomerProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task AddOwnerProfileAsync(OwnerProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task AddStaffProfileAsync(StaffProfile profile, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<StaffProfile?> GetStaffProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public void Update(User user) => throw new NotImplementedException();
    public Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default) => Task.FromResult<CustomerProfile?>(null);
    public Task<CustomerProfile?> GetByNationalIdHashAsync(string hash, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public void UpdateCustomerProfile(CustomerProfile profile) => throw new NotImplementedException();
    public Task AddOwnerApplicationAsync(OwnerApplication application, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<OwnerApplication?> GetLatestOwnerApplicationByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<bool> HasActiveOwnerApplicationAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public void UpdateOwnerApplication(OwnerApplication application) => throw new NotImplementedException();
    public Task AddVerificationRequestAsync(VerificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public void UpdateVerificationRequest(VerificationRequest request) => throw new NotImplementedException();
    public Task<VerificationRequest?> GetVerificationRequestByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<VerificationRequest?> GetLatestNationalIdVerificationByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<List<VerificationRequest>> GetVerificationRequestsByUserIdAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<(List<NationalIdVerificationListItem> Items, int TotalCount)> GetNationalIdVerificationsPagedAsync(string? status, string? keyword, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<NationalIdVerificationDetailDto?> GetNationalIdVerificationDetailAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<(List<AdminUserListItem> Items, int TotalCount)> GetAdminUserListAsync(string? keyword, string? sortBy, string? role, string? status, bool? isOnline, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<OwnerApplication?> GetOwnerApplicationByIdAsync(long id, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<List<StaffOwnerApplicationQueryResult>> GetOwnerApplicationsByFilterAsync(string? status, string? keyword, DateTime? fromDate, DateTime? toDate, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<OwnerApplicationCurrentData?> GetOwnerApplicationCurrentDataAsync(long userId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<List<User>> GetUsersByRoleAsync(IEnumerable<string> roles, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<List<User>> GetAllActiveUsersAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<List<User>> GetUsersByIdsAsync(IEnumerable<long> ids, CancellationToken cancellationToken = default) => throw new NotImplementedException();
}

internal sealed class FakeUnitOfWork : IUnitOfWork
{
    public int SaveChangesCallCount { get; private set; }
    public IGenericRepository<T> Repository<T>() where T : BaseEntity => throw new NotImplementedException();
    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        SaveChangesCallCount++;
        return Task.FromResult(1);
    }
    public Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default) => operation(cancellationToken);
    public void Dispose() { }
}

internal sealed class FakeAuditLogService : IAuditLogService
{
    public List<string> Actions { get; } = [];
    public Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId, object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
    {
        Actions.Add(action);
        return Task.CompletedTask;
    }
        public Task<(List<AuditLogDocument> Items, int TotalCount)> GetPagedAsync(string? entityType, string? action, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
            => Task.FromResult((new List<AuditLogDocument>(), 0));
}

internal sealed class CapturingWithdrawalNotificationService : INotificationService
{
    public List<CreateNotificationRequest> Created { get; } = [];
    public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
    {
        Created.Add(request);
        return Task.FromResult(new NotificationResponse());
    }
    public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotImplementedException();
    public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotImplementedException();
    public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
    public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
}

internal sealed class FakeOtpService : IOtpService
{
    public Task CreateOtpAsync(string email, OtpPurpose purpose, long? userId, string? ipAddress, CancellationToken cancellationToken = default, long? entityId = null) => Task.CompletedTask;
    public Task VerifyOtpAsync(string email, string otp, OtpPurpose purpose, CancellationToken cancellationToken = default, long? entityId = null) => Task.CompletedTask;
    public Task<int> GetResendCountAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(0);
}

internal sealed class FakeWithdrawalAuditLogService : IWithdrawalAuditLogService
{
    public List<WithdrawalAuditLogItem> Entries { get; } = [];

    public Task LogAsync(long withdrawalId, long actorId, string actorName, string actorRole, string action,
        string? oldStatus, string? newStatus, string? note = null, CancellationToken ct = default)
    {
        Entries.Add(new WithdrawalAuditLogItem
        {
            WithdrawalId = withdrawalId, ActorId = actorId, ActorName = actorName, ActorRole = actorRole,
            Action = action, OldStatus = oldStatus, NewStatus = newStatus, Note = note, Timestamp = DateTime.UtcNow
        });
        return Task.CompletedTask;
    }

    public Task<List<WithdrawalAuditLogItem>> GetByWithdrawalIdAsync(long withdrawalId, int limit = 50, CancellationToken ct = default)
        => Task.FromResult(Entries.Where(x => x.WithdrawalId == withdrawalId).Take(limit).ToList());
}

internal sealed class FakeSystemConfigService : ISystemConfigService
{
    public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SystemConfigResponse>>([]);
    public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<SystemConfigResponse>>([]);
    public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
        => Task.FromResult(fallback);
    public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
        => Task.FromResult(fallback);
    public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
        => Task.FromResult(fallback);
    public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
        => Task.FromResult(fallback);
}

internal sealed class FakePayOsService : IPayOsService{
    public bool ThrowOnPayout { get; set; }
    public bool PayoutConfigured { get; set; } = true;
    bool IPayOsService.IsPayoutConfigured => PayoutConfigured;
    public Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input)
        => ThrowOnPayout
            ? throw new InvalidOperationException("payos down")
            : Task.FromResult(new PayoutResult { PayoutId = "po_123", ReferenceId = input.ReferenceId, State = "SUCCEEDED" });
    public Task<decimal> GetPayoutBalanceAsync() => Task.FromResult(0m);
    public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input) => throw new NotImplementedException();
    public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotImplementedException();
    public Task CancelPaymentLinkAsync(long orderCode, string reason) => throw new NotImplementedException();
    public Task<PayoutInfo> GetPayoutInfoAsync(string payoutId) => Task.FromResult(new PayoutInfo
    {
        PayoutId = payoutId,
        ReferenceId = "WD10",
        Amount = 100000,
        ToAccountNumber = "123456789",
        ToBin = "970422",
        State = "SUCCEEDED"
    });
    public Task<bool> VerifyWebhookSignatureAsync(string rawBody) => throw new NotImplementedException();
}
