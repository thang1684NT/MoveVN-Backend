using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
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
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Application.Modules.Withdrawals.Services;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;
using Xunit;

namespace MoveVN.Tests;

public class WithdrawalServiceTests
{
    private sealed class FakeUserRepository : IUserRepository
    {
        private readonly AppDbContext _ctx;

        public FakeUserRepository(AppDbContext ctx) => _ctx = ctx;

        public async Task<User?> GetByIdAsync(long id, CancellationToken cancellationToken = default)
            => await _ctx.Users.FindAsync(new object[] { id }, cancellationToken);

        public Task<OwnerProfile?> GetOwnerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default)
            => _ctx.OwnerProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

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
        public Task<CustomerProfile?> GetCustomerProfileByUserIdAsync(long userId, CancellationToken cancellationToken = default)
            => _ctx.CustomerProfiles.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        public Task<CustomerProfile?> GetByNationalIdHashAsync(string hash, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public void UpdateCustomerProfile(CustomerProfile profile) => _ctx.CustomerProfiles.Update(profile);
        public void UpdateOwnerProfile(OwnerProfile profile) => throw new NotImplementedException();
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

    private sealed class FakeAuditLogService : IAuditLogService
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

    private sealed class FakeSystemConfigService : ISystemConfigService
    {
        public decimal MinWithdrawal { get; set; } = 5000m;
        public decimal MaxWithdrawal { get; set; } = 100_000_000m;

        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SystemConfigResponse>>([]);
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<SystemConfigResponse>>([]);
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(key == SystemConfigKeys.WithdrawalMinAmount ? MinWithdrawal
                : key == SystemConfigKeys.WithdrawalMaxAmount ? MaxWithdrawal : fallback);
        public Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => Task.FromResult(fallback);
    }

    private sealed class FakeWithdrawalAuditLogService : IWithdrawalAuditLogService
    {
        public List<WithdrawalAuditLogItem> Entries { get; } = [];
        public Task LogAsync(long withdrawalId, long actorId, string actorName, string actorRole, string action, string? oldStatus, string? newStatus, string? note = null, CancellationToken ct = default)
        {
            Entries.Add(new WithdrawalAuditLogItem
            {
                WithdrawalId = withdrawalId,
                ActorId = actorId,
                ActorName = actorName,
                ActorRole = actorRole,
                Action = action,
                OldStatus = oldStatus,
                NewStatus = newStatus,
                Note = note,
                Timestamp = DateTime.UtcNow,
            });
            return Task.CompletedTask;
        }
        public Task<List<WithdrawalAuditLogItem>> GetByWithdrawalIdAsync(long withdrawalId, int limit = 50, CancellationToken ct = default)
            => Task.FromResult(Entries.Where(e => e.WithdrawalId == withdrawalId).Take(limit).ToList());
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public List<CreateNotificationRequest> Created { get; } = [];
        public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotImplementedException();
        public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => Task.FromResult(new NotificationResponse { Id = id });
        public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
        {
            Created.Add(request);
            return Task.FromResult(new NotificationResponse { Id = 0, Title = request.Title });
        }
        public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }

    private sealed class FakeOtpService : IOtpService
    {
        public Task CreateOtpAsync(string email, OtpPurpose purpose, long? userId, string? ipAddress, CancellationToken cancellationToken = default, long? entityId = null) => Task.CompletedTask;
        public Task VerifyOtpAsync(string email, string otp, OtpPurpose purpose, CancellationToken cancellationToken = default, long? entityId = null) => Task.CompletedTask;
        public Task<int> GetResendCountAsync(string email, CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class FakePayOsService : IPayOsService
    {
        public CreatePayoutInput? LastPayoutInput { get; private set; }
        public int CreateCallCount { get; private set; }
        public Exception? ThrowOnCreate { get; set; }
        public string TransferState { get; set; } = "SUCCEEDED";
        public Func<Task>? DuringCreate { get; set; }

        public async Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input)
        {
            if (DuringCreate is not null) await DuringCreate();
            if (ThrowOnCreate != null)
                throw ThrowOnCreate;

            CreateCallCount++;
            LastPayoutInput = input;
            return new PayoutResult
            {
                PayoutId = $"PO_{input.ReferenceId}",
                ReferenceId = input.ReferenceId,
                State = "PENDING"
            };
        }

        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input) => throw new NotImplementedException();
        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotImplementedException();
        public Task CancelPaymentLinkAsync(long orderCode, string reason) => throw new NotImplementedException();
        public async Task<PayoutInfo?> FindPayoutByReferenceAsync(string referenceId)
            => LastPayoutInput?.ReferenceId == referenceId ? await GetPayoutInfoAsync($"PO_{referenceId}") : null;
        public Task<PayoutInfo> GetPayoutInfoAsync(string payoutId) => Task.FromResult(new PayoutInfo
        {
            PayoutId = payoutId, ReferenceId = LastPayoutInput!.ReferenceId,
            Amount = LastPayoutInput.Amount, ToBin = LastPayoutInput.ToBin,
            ToAccountNumber = LastPayoutInput.ToAccountNumber, State = TransferState
        });
        public Task<decimal> GetPayoutBalanceAsync() => throw new NotImplementedException();
        public bool VerifyWebhookSignature(string rawBody, string signature) => throw new NotImplementedException();
    }

    private static AppDbContext CreateContext(string dbName)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(dbName)
            .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new AppDbContext(options);
    }

    private static (WithdrawalService Service, AppDbContext Ctx, FakeUserRepository Users, FakePayOsService PayOs) CreateService(string dbName)
    {
        var ctx = CreateContext(dbName);
        var users = new FakeUserRepository(ctx);
        var payOs = new FakePayOsService();
        var service = new WithdrawalService(
            new WithdrawalRepository(ctx),
            new WalletRepository(ctx),
            users,
            new UnitOfWork(ctx),
            new FakeAuditLogService(),
            new FakeNotificationService(),
            new FakeOtpService(),
            payOs,
            new FakeWithdrawalAuditLogService(),
            new FakeSystemConfigService(),
            NullLogger<WithdrawalService>.Instance);
        return (service, ctx, users, payOs);
    }

    private static async Task<long> SeedOwnerWithWalletAsync(AppDbContext ctx, decimal balance)
    {
        var user = new User { Email = "owner@test.com", FullName = "Owner Test" };
        await ctx.Users.AddAsync(user);
        await ctx.SaveChangesAsync();

        var profile = new OwnerProfile
        {
            UserId = user.Id,
            BankAccountNumber = "123456789",
            BankName = "VIETCOMBANK",
            BankAccountHolderName = "Owner Test"
        };
        await ctx.OwnerProfiles.AddAsync(profile);
        await ctx.Wallets.AddAsync(new Wallet { UserId = user.Id, Balance = balance });
        await ctx.SaveChangesAsync();
        return user.Id;
    }

    private static async Task<long> SeedCustomerWithWalletAsync(AppDbContext ctx, decimal balance)
    {
        var user = new User { Email = "customer@test.com", FullName = "Customer Test" };
        await ctx.Users.AddAsync(user);
        await ctx.SaveChangesAsync();

        var profile = new CustomerProfile
        {
            UserId = user.Id,
            BankAccountNumber = "987654321",
            BankName = "TPBANK",
            BankAccountHolderName = "Customer Test"
        };
        await ctx.CustomerProfiles.AddAsync(profile);
        await ctx.Wallets.AddAsync(new Wallet { UserId = user.Id, Balance = balance });
        await ctx.SaveChangesAsync();
        return user.Id;
    }

    [Fact]
    public async Task CreateAsync_DeductsBalanceFrozenInSingleTransaction_AndCreatesPendingRequest()
    {
        const string db = "wd-create-ok";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);

        var dto = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        dto.Status.Should().Be("Pending");
        dto.Amount.Should().Be(100_000m);

        var wallet = ctx.Wallets.Single();
        wallet.Balance.Should().Be(900_000m);
        wallet.TotalSpent.Should().Be(100_000m);

        var tx = ctx.WalletTransactions.Single();
        tx.Type.Should().Be(WalletTransactionType.Withdrawal);
        tx.Amount.Should().Be(-100_000m);
        tx.Status.Should().Be("Pending");

        var withdrawal = ctx.WithdrawalRequests.Single();
        withdrawal.WalletTransactionId.Should().Be(tx.Id);
        withdrawal.BankAccountNumber.Should().Be("123456789");
    }

    [Fact]
    public async Task CreateAsync_RejectsBelowMinimum_AndAboveMaximum()
    {
        const string db = "wd-limits";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000_000m);

        var tooSmall = async () => await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 4_000m });
        (await tooSmall.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("tối thiểu"));

        var tooLarge = async () => await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000_001m });
        (await tooLarge.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("tối đa"));

        ctx.Wallets.Single().Balance.Should().Be(1_000_000_000m);
        ctx.WithdrawalRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_RespectsConfiguredMinMax()
    {
        const string db = "wd-limits-config";
        var ctx = CreateContext(db);
        var users = new FakeUserRepository(ctx);
        var config = new FakeSystemConfigService { MinWithdrawal = 50_000m, MaxWithdrawal = 500_000m };
        var service = new WithdrawalService(
            new WithdrawalRepository(ctx),
            new WalletRepository(ctx),
            users,
            new UnitOfWork(ctx),
            new FakeAuditLogService(),
            new FakeNotificationService(),
            new FakeOtpService(),
            new FakePayOsService(),
            new FakeWithdrawalAuditLogService(),
            config,
            NullLogger<WithdrawalService>.Instance);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);

        var tooSmall = async () => await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 10_000m });
        (await tooSmall.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("50.000"));

        var tooLarge = async () => await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 600_000m });
        (await tooLarge.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("500.000"));

        var ok = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        ok.Status.Should().Be("Pending");
    }

    [Fact]
    public async Task CreateAsync_WhenActiveRequestExists_Rejects_WithoutTouchingBalance()
    {
        const string db = "wd-active-exists";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);

        await ctx.WithdrawalRequests.AddAsync(new WithdrawalRequest
        {
            UserId = userId,
            WalletTransactionId = 1,
            Amount = 50_000m,
            BankAccountNumber = "123456789",
            BankName = "VIETCOMBANK",
            Status = "Pending"
        });
        await ctx.SaveChangesAsync();

        var act = async () => await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("đang có yêu cầu"));

        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.WithdrawalRequests.Should().ContainSingle();
    }

    [Fact]
    public async Task CreateAsync_WithInsufficientBalance_Rejects()
    {
        const string db = "wd-insufficient";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 3_000m);

        var act = async () => await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 5_000m });
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("Số dư không đủ"));

        ctx.Wallets.Single().Balance.Should().Be(3_000m);
    }

    [Fact]
    public async Task CreateAsync_WithoutBankAccount_Rejects()
    {
        const string db = "wd-no-bank";
        var (service, ctx, _, _) = CreateService(db);
        var user = new User { Email = "nobank@test.com", FullName = "No Bank" };
        await ctx.Users.AddAsync(user);
        await ctx.SaveChangesAsync();
        await ctx.OwnerProfiles.AddAsync(new OwnerProfile { UserId = user.Id });
        await ctx.Wallets.AddAsync(new Wallet { UserId = user.Id, Balance = 1_000_000m });
        await ctx.SaveChangesAsync();

        var act = async () => await service.CreateAsync(user.Id, new CreateWithdrawalRequest { Amount = 50_000m });
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("tài khoản ngân hàng"));
    }

    [Fact]
    public async Task CreateAsync_Customer_CreatesPendingRequestUsingCustomerBank()
    {
        const string db = "wd-customer-create";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedCustomerWithWalletAsync(ctx, 1_000_000m);

        var dto = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        dto.Status.Should().Be("Pending");
        dto.Amount.Should().Be(100_000m);

        ctx.Wallets.Single().Balance.Should().Be(900_000m);
        var withdrawal = ctx.WithdrawalRequests.Single();
        withdrawal.BankAccountNumber.Should().Be("987654321");
        withdrawal.BankName.Should().Be("TPBANK");
        withdrawal.BankAccountHolderName.Should().Be("Customer Test");
    }

    [Fact]
    public async Task CreateAsync_CustomerWithoutBank_Rejects()
    {
        const string db = "wd-customer-no-bank";
        var (service, ctx, _, _) = CreateService(db);
        var user = new User { Email = "cust-nobank@test.com", FullName = "Customer No Bank" };
        await ctx.Users.AddAsync(user);
        await ctx.SaveChangesAsync();
        await ctx.CustomerProfiles.AddAsync(new CustomerProfile { UserId = user.Id });
        await ctx.Wallets.AddAsync(new Wallet { UserId = user.Id, Balance = 1_000_000m });
        await ctx.SaveChangesAsync();

        var act = async () => await service.CreateAsync(user.Id, new CreateWithdrawalRequest { Amount = 50_000m });
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("tài khoản ngân hàng"));

        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.WithdrawalRequests.Should().BeEmpty();
    }

    [Fact]
    public async Task CreateAsync_WithoutAnyProfile_Rejects()
    {
        const string db = "wd-no-profile";
        var (service, ctx, _, _) = CreateService(db);
        var user = new User { Email = "noprofile@test.com", FullName = "No Profile" };
        await ctx.Users.AddAsync(user);
        await ctx.Wallets.AddAsync(new Wallet { UserId = user.Id, Balance = 1_000_000m });
        await ctx.SaveChangesAsync();

        var act = async () => await service.CreateAsync(user.Id, new CreateWithdrawalRequest { Amount = 50_000m });
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("hồ sơ người dùng"));

        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
    }

    [Fact]
    public async Task VerifyBankAccountOtpAsync_Customer_UpdatesCustomerProfileAndAudits()
    {
        const string db = "wd-customer-bank-otp";
        var (service, ctx, _, _) = CreateService(db);
        var user = new User { Email = "cust-otp@test.com", FullName = "Customer OTP" };
        await ctx.Users.AddAsync(user);
        await ctx.SaveChangesAsync();
        await ctx.CustomerProfiles.AddAsync(new CustomerProfile { UserId = user.Id });
        await ctx.SaveChangesAsync();

        await service.VerifyBankAccountOtpAsync(user.Id, new VerifyBankAccountOtpRequest
        {
            Otp = "123456",
            BankAccountNumber = "123456789",
            BankName = "VIETCOMBANK",
            BankAccountHolderName = "Customer OTP",
            BankBin = "970436"
        });

        var profile = ctx.CustomerProfiles.Single();
        profile.BankAccountNumber.Should().Be("123456789");
        profile.BankName.Should().Be("VIETCOMBANK");
        profile.BankAccountHolderName.Should().Be("Customer OTP");
        profile.BankBin.Should().Be("970436");
    }

    [Fact]
    public async Task CancelAsync_RefundsFrozenAmountAndMarksRejected()
    {
        const string db = "wd-cancel-refund";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        var dto = await service.CancelAsync(userId, created.Id);

        dto.Status.Should().Be("Rejected");
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.Wallets.Single().TotalSpent.Should().Be(0);
        ctx.WalletTransactions.Should().Contain(t => t.Type == WalletTransactionType.PayoutReversal && t.Amount == 100_000m);
    }

    [Fact]
    public async Task CancelAsync_WhenExternalTransactionRefIsSet_IsBlocked()
    {
        const string db = "wd-cancel-blocked";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        await ctx.WithdrawalRequests.AddAsync(new WithdrawalRequest
        {
            UserId = userId,
            WalletTransactionId = 1,
            Amount = 50_000m,
            BankAccountNumber = "123456789",
            BankName = "VIETCOMBANK",
            Status = "Approved",
            ExternalTransactionRef = "PO_external"
        });
        await ctx.SaveChangesAsync();

        var act = async () => await service.CancelAsync(userId, ctx.WithdrawalRequests.Single().Id);
        (await act.Should().ThrowAsync<ValidationException>()).Which.Errors.Should().ContainSingle(e => e.Contains("Không thể hủy"));
    }

    [Fact]
    public async Task RejectAsync_RefundsFrozenAmountAndNotifies()
    {
        const string db = "wd-reject-refund";
        var (service, ctx, _, _) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        var dto = await service.RejectAsync(created.Id, staffId: 99, new RejectWithdrawalRequest { Reason = "Sai thông tin" });

        dto.Status.Should().Be("Rejected");
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.WalletTransactions.Should().Contain(t => t.Type == WalletTransactionType.PayoutReversal && t.Amount == 100_000m);
    }

    [Fact]
    public async Task ApproveAsync_PersistsStableReferenceAndDurableRef_AfterPayout()
    {
        const string db = "wd-approve-payout";
        var (service, ctx, _, payOs) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        var dto = await service.ApproveAsync(created.Id, staffId: 99, new ProcessWithdrawalRequest { Note = "Duyệt" });

        dto.Status.Should().Be("Approved");
        dto.ExternalTransactionRef.Should().Be($"PO_WD{created.Id}");
        payOs.CreateCallCount.Should().Be(1);
        payOs.LastPayoutInput!.ReferenceId.Should().Be($"WD{created.Id}");
        payOs.LastPayoutInput!.Amount.Should().Be(100_000);
        ctx.WithdrawalRequests.Single().ExternalTransactionRef.Should().Be($"PO_WD{created.Id}");
    }

    [Fact]
    public async Task ApproveAsync_WhenPayoutOutcomeUnknown_KeepsFundsReserved()
    {
        const string db = "wd-approve-payout-fail";
        var (service, ctx, _, payOs) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        payOs.ThrowOnCreate = new Exception("PayOS timeout");
        await Assert.ThrowsAsync<PayoutOutcomeUnknownException>(() => service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest()));
        ctx.WithdrawalRequests.Single().Status.Should().Be("NeedsManualReview");
        ctx.Wallets.Single().Balance.Should().Be(900_000m);
        await Assert.ThrowsAsync<ValidationException>(() => service.CancelAsync(userId, created.Id));
        await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(created.Id, 99, new RejectWithdrawalRequest { Reason = "unknown" }));

    }

    [Fact]
    public async Task CompleteAsync_UsesStableReference_WhenNoRefYet_AndMarksCompleted()
    {
        const string db = "wd-complete";
        var (service, ctx, _, payOs) = CreateService(db);
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });

        var approved = await service.ApproveAsync(created.Id, staffId: 99, new ProcessWithdrawalRequest { Note = "Duyệt" });
        approved.Status.Should().Be("Approved");

        var completed = await service.CompleteAsync(created.Id, staffId: 99, new ProcessWithdrawalRequest { Note = "Đã chuyển" });

        completed.Status.Should().Be("Completed");
        completed.ExternalTransactionRef.Should().Be($"PO_WD{created.Id}");
        payOs.LastPayoutInput!.ReferenceId.Should().Be($"WD{created.Id}");
        ctx.WithdrawalRequests.Single().ExternalTransactionRef.Should().Be($"PO_WD{created.Id}");
    }

    [Fact]
    public async Task CompleteAsync_WhenReservationDoesNotMatch_KeepsWithdrawalUnsettled()
    {
        var (service, ctx, _, _) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest());
        var reserved = await ctx.WalletTransactions.SingleAsync();
        reserved.Amount = -50_000m;
        await ctx.SaveChangesAsync();

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CompleteAsync(created.Id, 99, new ProcessWithdrawalRequest()));

        ctx.WithdrawalRequests.Single().Status.Should().Be("Approved");
        ctx.Wallets.Single().Balance.Should().Be(900_000m);
        reserved.Status.Should().Be("Pending");
    }

    [Fact]
    public async Task CompleteAsync_RecoversMissingReference_WithoutCreatingAnotherTransfer()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest());
        var row = await ctx.WithdrawalRequests.SingleAsync();
        row.ExternalTransactionRef = null;
        row.Status = "NeedsManualReview";
        await ctx.SaveChangesAsync();
        var completed = await service.CompleteAsync(created.Id, 99, new ProcessWithdrawalRequest());
        completed.Status.Should().Be("Completed");
        completed.ExternalTransactionRef.Should().Be($"PO_WD{created.Id}");
        payOs.CreateCallCount.Should().Be(1);
        ctx.Wallets.Single().Balance.Should().Be(900_000m);
    }

    [Fact]
    public async Task RejectAsync_OnlyVerifiedFailedTransferReleasesFunds_ExactlyOnce()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest());
        payOs.TransferState = "PROCESSING";
        await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(created.Id, 99, new RejectWithdrawalRequest { Reason = "pending" }));
        ctx.Wallets.Single().Balance.Should().Be(900_000m);
        payOs.TransferState = "FAILED";
        var rejected = await service.RejectAsync(created.Id, 99, new RejectWithdrawalRequest { Reason = "bank failed" });
        rejected.Status.Should().Be("Rejected");
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(created.Id, 99, new RejectWithdrawalRequest { Reason = "retry" }));
        ctx.WalletTransactions.Count(t => t.Type == WalletTransactionType.PayoutReversal).Should().Be(1);
        payOs.CreateCallCount.Should().Be(1);
    }

    [Fact]
    public async Task ReconcileAsync_SucceededTransfer_CompletesWithoutCreatingAnotherPayout()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest());
        payOs.TransferState = "SUCCEEDED";

        var result = await service.ReconcileAsync(created.Id, 99);

        result.Status.Should().Be("Completed");
        ctx.WalletTransactions.Single().Status.Should().Be("Completed");
        payOs.CreateCallCount.Should().Be(1);
    }

    [Fact]
    public async Task ReconcileAsync_FailedTransfer_ReleasesReservedFundsWithoutCreatingAnotherPayout()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest());
        payOs.TransferState = "FAILED";

        var result = await service.ReconcileAsync(created.Id, 99);

        result.Status.Should().Be("Rejected");
        ctx.Wallets.Single().Balance.Should().Be(1_000_000m);
        ctx.WalletTransactions.Count(t => t.Type == WalletTransactionType.PayoutReversal).Should().Be(1);
        payOs.CreateCallCount.Should().Be(1);
    }

    [Fact]
    public async Task ReconcileAsync_ProcessingTransfer_KeepsFundsReserved()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest());
        payOs.TransferState = "PROCESSING";

        var result = await service.ReconcileAsync(created.Id, 99);

        result.Status.Should().Be("Approved");
        ctx.Wallets.Single().Balance.Should().Be(900_000m);
        ctx.WalletTransactions.Single().Status.Should().Be("Pending");
        payOs.CreateCallCount.Should().Be(1);
    }

    [Fact]
    public void Model_EnforcesUniqueActiveWithdrawalPerUser_AndWalletConcurrencyToken()
    {
        using var ctx = CreateContext("wd-model-metadata");

        var withdrawalEntity = ctx.Model.FindEntityType(typeof(WithdrawalRequest));
        withdrawalEntity.Should().NotBeNull();
        var uniqueIndex = withdrawalEntity!.GetIndexes().FirstOrDefault(i => i.IsUnique);
        uniqueIndex.Should().NotBeNull();
        uniqueIndex!.GetFilter().Should().Contain("Pending");

        var walletEntity = ctx.Model.FindEntityType(typeof(Wallet));
        walletEntity!.FindProperty(nameof(Wallet.Version))!.IsConcurrencyToken.Should().BeTrue();
    }

    [Fact]
    public async Task ApprovingWithdrawal_IsNonRefundableBeforeBankCall()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var withdrawal = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        payOs.DuringCreate = async () =>
        {
            Assert.Equal("NeedsManualReview", (await ctx.WithdrawalRequests.AsNoTracking().SingleAsync()).Status);
            await Assert.ThrowsAsync<ValidationException>(() => service.CancelAsync(userId, withdrawal.Id));
            await Assert.ThrowsAsync<ValidationException>(() => service.RejectAsync(withdrawal.Id, 99, new RejectWithdrawalRequest { Reason = "race" }));
        };
        await service.ApproveAsync(withdrawal.Id, 99, new ProcessWithdrawalRequest());
        Assert.Equal(900_000m, ctx.Wallets.Single().Balance);
        Assert.Equal(1, payOs.CreateCallCount);
    }

    [Fact]
    public async Task ProcessingPayout_CannotBeCompletedOrPaidAgain()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var withdrawal = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        await service.ApproveAsync(withdrawal.Id, 99, new ProcessWithdrawalRequest());
        payOs.TransferState = "PROCESSING";
        await Assert.ThrowsAsync<ValidationException>(() => service.CompleteAsync(withdrawal.Id, 99, new ProcessWithdrawalRequest()));
        Assert.Equal("Approved", ctx.WithdrawalRequests.Single().Status);
        Assert.Equal("Pending", ctx.WalletTransactions.Single().Status);
        Assert.Equal(1, payOs.CreateCallCount);
        payOs.TransferState = "SUCCEEDED";
        await service.CompleteAsync(withdrawal.Id, 99, new ProcessWithdrawalRequest());
        Assert.Equal("Completed", ctx.WalletTransactions.Single().Status);
        Assert.Equal(1, payOs.CreateCallCount);
    }

    [Fact]
    public async Task ApproveAsync_InvalidLegacyAmount_CannotBeTruncatedIntoBankTransfer()
    {
        var (service, ctx, _, payOs) = CreateService(Guid.NewGuid().ToString());
        var userId = await SeedOwnerWithWalletAsync(ctx, 1_000_000m);
        var created = await service.CreateAsync(userId, new CreateWithdrawalRequest { Amount = 100_000m });
        var row = await ctx.WithdrawalRequests.SingleAsync();
        row.Amount = 100_000.5m;
        await ctx.SaveChangesAsync();
        await Assert.ThrowsAsync<ValidationException>(() => service.ApproveAsync(created.Id, 99, new ProcessWithdrawalRequest()));
        payOs.CreateCallCount.Should().Be(0);
        row.Status.Should().Be("Pending");
    }

}
