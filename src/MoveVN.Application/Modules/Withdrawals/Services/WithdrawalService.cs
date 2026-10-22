using System.Globalization;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Helpers;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Application.Modules.Withdrawals.DTOs;
using MoveVN.Application.Modules.Withdrawals.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace MoveVN.Application.Modules.Withdrawals.Services;

public class WithdrawalService : IWithdrawalService
{
    private const int MaxPayoutRefPersistAttempts = 3;

    private static string FormatVndAmount(decimal amount) =>
        amount.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"));

    private static string BuildPayoutReferenceId(long withdrawalId) => $"WD{withdrawalId}";
    private readonly IWithdrawalRepository _withdrawalRepo;
    private readonly IWalletRepository _walletRepo;
    private readonly IUserRepository _userRepo;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IAuditLogService _auditLog;
    private readonly INotificationService _notificationService;
    private readonly IOtpService _otpService;
    private readonly IPayOsService _payOsService;
    private readonly IWithdrawalAuditLogService _withdrawalAuditLog;
    private readonly ISystemConfigService _systemConfigService;
    private readonly ILogger<WithdrawalService> _logger;

    public WithdrawalService(
        IWithdrawalRepository withdrawalRepo,
        IWalletRepository walletRepo,
        IUserRepository userRepo,
        IUnitOfWork unitOfWork,
        IAuditLogService auditLog,
        INotificationService notificationService,
        IOtpService otpService,
        IPayOsService payOsService,
        IWithdrawalAuditLogService withdrawalAuditLog,
        ISystemConfigService systemConfigService,
        ILogger<WithdrawalService> logger)
    {
        _withdrawalRepo = withdrawalRepo;
        _walletRepo = walletRepo;
        _userRepo = userRepo;
        _unitOfWork = unitOfWork;
        _auditLog = auditLog;
        _notificationService = notificationService;
        _otpService = otpService;
        _payOsService = payOsService;
        _withdrawalAuditLog = withdrawalAuditLog;
        _systemConfigService = systemConfigService;
        _logger = logger;
    }

    public async Task<WithdrawalRequestDto> ReconcileAsync(long withdrawalId, long actorId, CancellationToken ct = default, string actorRole = "System")
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct)
            ?? throw new NotFoundException("Yêu cầu rút tiền không tồn tại.");
        if (withdrawal.Status is not ("Approved" or "NeedsManualReview"))
            return MapToDto(withdrawal);

        // Chi trả thủ công: không có kênh PayOS payout để đối soát — admin tự xác nhận.
        if (!_payOsService.IsPayoutConfigured)
            return MapToDto(withdrawal);

        var info = string.IsNullOrWhiteSpace(withdrawal.ExternalTransactionRef)
            ? await _payOsService.FindPayoutByReferenceAsync(BuildPayoutReferenceId(withdrawal.Id))
            : await _payOsService.GetPayoutInfoAsync(withdrawal.ExternalTransactionRef);
        // Absence is not proof that the bank did not receive the instruction.
        if (info is null) return MapToDto(withdrawal);
        EnsureMatchingPayout(withdrawal, info);
        if (string.Equals(info.State, "SUCCEEDED", StringComparison.OrdinalIgnoreCase))
            return await CompleteAsync(withdrawalId, actorId, new ProcessWithdrawalRequest
                { ExternalTransactionRef = info.PayoutId, Note = "Đối soát tự động: ngân hàng xác nhận thành công." }, ct, actorRole);
        if (string.Equals(info.State, "FAILED", StringComparison.OrdinalIgnoreCase))
            return await RejectAsync(withdrawalId, actorId, new RejectWithdrawalRequest
                { Reason = "Đối soát tự động: ngân hàng xác nhận lệnh chuyển thất bại." }, ct, actorRole);

        if (string.IsNullOrWhiteSpace(withdrawal.ExternalTransactionRef))
        {
            withdrawal.ExternalTransactionRef = info.PayoutId;
            _withdrawalRepo.Update(withdrawal);
            await _unitOfWork.SaveChangesAsync(ct);
        }
        return MapToDto(withdrawal);
    }

    private static void EnsureMatchingPayout(WithdrawalRequest withdrawal, PayoutInfo info)
    {
        if (string.IsNullOrWhiteSpace(info.PayoutId)
            || (!string.IsNullOrWhiteSpace(withdrawal.ExternalTransactionRef) && info.PayoutId != withdrawal.ExternalTransactionRef)
            || info.ReferenceId != BuildPayoutReferenceId(withdrawal.Id) || info.Amount != withdrawal.Amount
            || info.ToAccountNumber != withdrawal.BankAccountNumber
            || info.ToBin != ResolveBankBin(withdrawal.BankBin, withdrawal.BankName))
            throw new ValidationException(["Thông tin lệnh PayOS không khớp yêu cầu. Tiền tiếp tục được giữ để đối soát."]);
    }

    private static string ResolveBankBin(string? bankBin, string? bankName)
        => BankBinResolver.Resolve(bankBin, bankName);

    private async Task<(Wallet Wallet, WalletTransaction Transaction)> GetVerifiedReservationAsync(
        WithdrawalRequest withdrawal, CancellationToken ct)
    {
        var wallet = (await _walletRepo.FindAsync(w => w.UserId == withdrawal.UserId, ct)).SingleOrDefault()
            ?? throw new ValidationException(["Không tìm thấy ví của yêu cầu rút tiền; cần đối soát."]);
        var transaction = (await _walletRepo.FindTransactionsAsync(
            t => t.Id == withdrawal.WalletTransactionId, ct)).SingleOrDefault();
        if (transaction is null || transaction.WalletId != wallet.Id
            || transaction.Amount != -withdrawal.Amount || transaction.Status != "Pending"
            || transaction.Type is not (WalletTransactionType.Withdrawal or WalletTransactionType.AutoPayout)
            || wallet.TotalSpent < withdrawal.Amount)
            throw new ValidationException(["Bút toán giữ tiền không khớp yêu cầu rút; không được thay đổi số dư trước khi đối soát."]);
        return (wallet, transaction);
    }

    /// <summary>
    /// Đọc thông tin ngân hàng nhận tiền theo hồ sơ của user. Ưu tiên hồ sơ chủ xe
    /// (luồng cũ), nếu không có thì dùng hồ sơ khách hàng.
    /// </summary>
    private async Task<BankRecord> ResolveBankRecordAsync(long userId, bool requireBankDetails, CancellationToken ct)
    {
        var ownerProfile = await _userRepo.GetOwnerProfileByUserIdAsync(userId, ct);
        if (ownerProfile != null)
        {
            if (requireBankDetails && (string.IsNullOrEmpty(ownerProfile.BankAccountNumber) || string.IsNullOrEmpty(ownerProfile.BankName)))
                throw new ValidationException(new[] { "Bạn chưa cập nhật tài khoản ngân hàng nhận tiền. Vui lòng cập nhật trước khi rút." });
            return new BankRecord(
                ownerProfile.BankAccountNumber, ownerProfile.BankName,
                ownerProfile.BankAccountHolderName, ownerProfile.BankBin, "Owner");
        }

        var customerProfile = await _userRepo.GetCustomerProfileByUserIdAsync(userId, ct);
        if (customerProfile != null)
        {
            if (requireBankDetails && (string.IsNullOrEmpty(customerProfile.BankAccountNumber) || string.IsNullOrEmpty(customerProfile.BankName)))
                throw new ValidationException(new[] { "Bạn chưa cập nhật tài khoản ngân hàng nhận tiền. Vui lòng cập nhật trước khi rút." });
            return new BankRecord(
                customerProfile.BankAccountNumber, customerProfile.BankName,
                customerProfile.BankAccountHolderName, customerProfile.BankBin, "Customer");
        }

        throw new ValidationException(new[] { "Bạn chưa có hồ sơ người dùng hợp lệ để sử dụng ví rút tiền." });
    }

    private sealed record BankRecord(string? AccountNumber, string? BankName, string? HolderName, string? BankBin, string RoleKind);

    // ──────────────────────────────────────────────
    //  USER (Owner/Customer): Tạo yêu cầu rút tiền
    // ──────────────────────────────────────────────
    public async Task<WithdrawalRequestDto> CreateAsync(long userId, CreateWithdrawalRequest request, CancellationToken ct = default)
    {
        if (request.Amount <= 0m || request.Amount != decimal.Truncate(request.Amount) || request.Amount > int.MaxValue)
            throw new ValidationException(["Số tiền rút phải là số nguyên VND hợp lệ."]);
        var minAmount = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.WithdrawalMinAmount, 5000m, ct);
        var maxAmount = await _systemConfigService.GetDecimalAsync(SystemConfigKeys.WithdrawalMaxAmount, 100_000_000m, ct);
        if (request.Amount < minAmount)
            throw new ValidationException(new[] { $"Số tiền rút tối thiểu là {FormatVndAmount(minAmount)}đ." });

        if (request.Amount > maxAmount)
            throw new ValidationException(new[] { $"Số tiền rút tối đa là {FormatVndAmount(maxAmount)}đ." });

        var user = await _userRepo.GetByIdAsync(userId, ct)
            ?? throw new NotFoundException("Người dùng không tồn tại.");

        var bank = await ResolveBankRecordAsync(userId, requireBankDetails: true, ct);

        try
        {
            WithdrawalRequest withdrawal = null!;

            // Freeze amount + create request in a single atomic unit. Một tick chuột đúp
            // không thể tạo 2 yêu cầu: vừa re-check trong transaction, vừa được bảo vệ tuyệt đối
            // bằng partial unique index (user_id) cho mọi trạng thái tiền vẫn bị phong tỏa ở tầng DB.
            await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
            {
                var pendingWithdrawals = await _withdrawalRepo.FindAsync(w => w.UserId == userId
                    && (w.Status == "Pending" || w.Status == "Approved" || w.Status == "NeedsManualReview"), innerCt);
                if (pendingWithdrawals.Any())
                {
                    var ids = string.Join(", ", pendingWithdrawals.Select(w => $"#{w.Id} ({w.Status})"));
                    throw new ValidationException(new[] { $"Bạn đang có yêu cầu rút tiền chưa xử lý: {ids}. Vui lòng chờ hoàn tất hoặc hủy trước khi tạo yêu cầu mới." });
                }

                // Check wallet balance
                var wallets = await _walletRepo.FindAsync(w => w.UserId == userId, innerCt);
                var wallet = wallets.FirstOrDefault()
                    ?? throw new ValidationException(new[] { "Ví của bạn chưa được khởi tạo." });

                if (wallet.Balance < request.Amount)
                    throw new ValidationException(new[] { $"Số dư không đủ. Số dư hiện tại: {wallet.Balance:N0}đ." });

                // Freeze the amount: deduct from wallet
                var tx = new WalletTransaction
                {
                    WalletId = wallet.Id,
                    Type = WalletTransactionType.Withdrawal,
                    Amount = -request.Amount,
                    BalanceAfter = wallet.Balance - request.Amount,
                    IdempotencyKey = $"withdrawal_freeze_{userId}_{DateTime.UtcNow.Ticks}",
                    Note = "Đóng băng tiền cho yêu cầu rút",
                    Status = "Pending"
                };
                await _walletRepo.AddTransactionAsync(tx, innerCt);
                wallet.Balance -= request.Amount;
                wallet.TotalSpent += request.Amount;
                _walletRepo.Update(wallet);

                // Persist the generated transaction id inside the same DB transaction.
                await _unitOfWork.SaveChangesAsync(innerCt);

                withdrawal = new WithdrawalRequest
                {
                    UserId = userId,
                    WalletTransactionId = tx.Id,
                    Amount = request.Amount,
                    BankAccountNumber = bank.AccountNumber!,
                    BankName = bank.BankName!,
                    BankAccountHolderName = bank.HolderName ?? user.FullName,
                    BankBin = ResolveBankBin(bank.BankBin, bank.BankName),
                    Status = "Pending"
                };
                await _withdrawalRepo.AddAsync(withdrawal, innerCt);

                await _unitOfWork.SaveChangesAsync(innerCt);
            }, ct);

            _logger.LogInformation("Withdrawal request #{Id} created by User #{UserId}, Amount={Amount}", withdrawal.Id, userId, request.Amount);

            return MapToDto(withdrawal, user.FullName, user.Email);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(new[] { "Giao dịch ví đang bận, vui lòng thử lại." });
        }
        catch (DbUpdateException ex) when (IsActiveWithdrawalIndexConflict(ex))
        {
            // Vi phạm ĐÚNG index IX_WithdrawalRequests_user_id (đang có yêu cầu Pending/Approved).
            throw new ValidationException(new[] { "Bạn đang có yêu cầu rút tiền chưa xử lý. Vui lòng chờ hoàn tất hoặc hủy trước khi tạo yêu cầu mới." });
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Unexpected DB error while creating withdrawal request for User #{UserId}", userId);
            throw new ValidationException(new[] { "Hệ thống ví đang bận, vui lòng thử lại." });
        }
    }

    private static bool IsActiveWithdrawalIndexConflict(Exception ex)
    {
        // Chỉ coi là "trùng yêu cầu rút đang xử lý" khi vi phạm ĐÚNG index
        // IX_WithdrawalRequests_user_id (filtered Pending/Approved). Mọi DbUpdateException khác
        // (FK, NOT NULL, unique của bảng khác…) sẽ KHÔNG bị báo nhầm thành lỗi này.
        var message = ex.GetBaseException().Message;
        return message.Contains("IX_WithdrawalRequests_user_id", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Lưu ExternalTransactionRef ngay sau khi payout thành công, retry hết mức với backoff.
    /// Trả về true nếu ref đã nằm chắc trong DB (hoặc bên khác đã lưu hộ). Trả về false nếu
    /// vẫn thất bại — caller PHẢI khóa yêu cầu và báo động, không được quy về Approved bình thường.
    /// </summary>
    private async Task<bool> PersistPayoutReferenceAsync(WithdrawalRequest withdrawal, string payoutId, CancellationToken ct)
    {
        for (var attempt = 1; attempt <= MaxPayoutRefPersistAttempts; attempt++)
        {
            try
            {
                withdrawal.ExternalTransactionRef = payoutId;
                _withdrawalRepo.Update(withdrawal);
                await _unitOfWork.SaveChangesAsync(ct);
                _logger.LogInformation("Persisted payout reference {PayoutId} for withdrawal #{WithdrawalId} (attempt {Attempt})", payoutId, withdrawal.Id, attempt);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                // Row bị sửa đồng thời (vd. 2 staff duyệt cùng lúc). Kiểm tra người thắng:
                // nếu ref đã nằm trong DB thì coi như đã lưu; ngược lại thử lại sau.
                var latest = await _withdrawalRepo.GetByIdAsync(withdrawal.Id, ct);
                if (!string.IsNullOrEmpty(latest?.ExternalTransactionRef))
                {
                    withdrawal.ExternalTransactionRef = latest.ExternalTransactionRef;
                    _logger.LogWarning("Payout reference reconcile: someone already persisted ref for withdrawal #{WithdrawalId}", withdrawal.Id);
                    return true;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Chưa lưu được payout reference cho withdrawal #{WithdrawalId} (attempt {Attempt}/{Max})", withdrawal.Id, attempt, MaxPayoutRefPersistAttempts);
            }

            if (attempt < MaxPayoutRefPersistAttempts)
                await Task.Delay(200 * attempt, ct);
        }

        return false;
    }

    /// <summary>
    /// Fail-safe cuối: payout đã được tạo trên PayOS nhưng không lưu được ref dù đã retry hết mức.
    /// Log Critical + khóa cứng yêu cầu sang "NeedsManualReview" (Cancel/Reject tự động bị chặn
    /// vì không còn ở Pending/Approved) + throw để KHÔNG bao giờ lặng lẽ về Approved.
    /// </summary>
    private async Task FailOpenForManualVerificationAsync(WithdrawalRequest withdrawal, string payoutId, CancellationToken ct)
    {
        _logger.LogCritical(
            "PAYOUT_REF_PERSIST_FAILED: payout {PayoutId} cho withdrawal #{WithdrawalId} đã được tạo trên PayOS nhưng không ghi được ExternalTransactionRef sau {Max} lần thử. Khóa yêu cầu sang NeedsManualReview — PHẢI đối chiếu PayOS + DB thủ công.",
            payoutId, withdrawal.Id, MaxPayoutRefPersistAttempts);

        withdrawal.Status = "NeedsManualReview";
        withdrawal.ProcessedAt = DateTime.UtcNow;
        withdrawal.ProcessNote = $"[CẦN XÁC MINH THỦ CÔNG] PayOS đã tạo payout {payoutId} nhưng hệ thống chưa lưu được ExternalTransactionRef. Đối chiếu PayOS & DB, dùng Complete với mã giao dịch để chốt.";
        _withdrawalRepo.Update(withdrawal);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
            _logger.LogCritical("Đã khóa withdrawal #{WithdrawalId} sang NeedsManualReview.", withdrawal.Id);
        }
        catch (Exception lockEx)
        {
            _logger.LogCritical(lockEx, "KHÔNG khóa được withdrawal #{WithdrawalId} sang NeedsManualReview (DB vẫn lỗi). PHẢI xử lý tay trên DB + PayOS trước khi Cancel/Reject/Complete.", withdrawal.Id);
        }

        throw new PayoutOutcomeUnknownException(withdrawal.Id, payoutId);
    }

    // ──────────────────────────────────────────────
    //  USER (Owner/Customer): Hủy yêu cầu rút tiền (chỉ khi Pending)
    // ──────────────────────────────────────────────
    public async Task<WithdrawalRequestDto> CancelAsync(long userId, long withdrawalId, CancellationToken ct = default)
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct)
            ?? throw new NotFoundException("Yêu cầu rút tiền không tồn tại.");

        if (withdrawal.UserId != userId)
            throw new ValidationException(new[] { "Bạn không có quyền hủy yêu cầu này." });

        // Chỉ hủy được khi tiền chưa được chuyển (Pending) hoặc đã duyệt nhưng chưa phát sinh payout.
        if (withdrawal.Status != "Pending" || !string.IsNullOrEmpty(withdrawal.ExternalTransactionRef))
            throw new ValidationException(new[] { "Không thể hủy yêu cầu đã được xử lý chuyển tiền." });

        // Refund the frozen amount back to wallet
        var (wallet, reservedTransaction) = await GetVerifiedReservationAsync(withdrawal, ct);
        var refundTx = new WalletTransaction
        {
            WalletId = wallet.Id,
            Type = WalletTransactionType.PayoutReversal,
            Amount = withdrawal.Amount,
            BalanceAfter = wallet.Balance + withdrawal.Amount,
            // Chung key với Reject (withdrawal_refund_): cùng trạng thái cuối Rejected + cùng số tiền,
            // nên Cancel||Reject song song cũng chỉ hoàn 1 lần (lớp chống trùng độc lập với concurrency token).
            IdempotencyKey = $"withdrawal_refund_{withdrawalId}",
            Note = $"Hoàn tiền do hủy yêu cầu rút tiền #{withdrawalId}",
            Status = "Completed"
        };
        await _walletRepo.AddTransactionAsync(refundTx, ct);
        wallet.Balance += withdrawal.Amount;
        wallet.TotalSpent -= withdrawal.Amount;
        _walletRepo.Update(wallet);
        reservedTransaction.Status = "Reversed";

        withdrawal.Status = "Rejected";
        withdrawal.ProcessNote = "Chủ yêu cầu tự hủy";
        withdrawal.ProcessedAt = DateTime.UtcNow;
        _withdrawalRepo.Update(withdrawal);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(new[] { "Giao dịch ví đang bận, vui lòng thử lại." });
        }

        _logger.LogInformation("Owner #{UserId} cancelled withdrawal #{WithdrawalId}", userId, withdrawalId);

        var user = await _userRepo.GetByIdAsync(userId, ct);
        return MapToDto(withdrawal, user?.FullName, user?.Email);
    }

    // ──────────────────────────────────────────────
    //  USER (Owner/Customer): Xem lịch sử rút tiền
    // ──────────────────────────────────────────────
    public async Task<(List<WithdrawalRequestDto> Items, int TotalCount)> GetMyWithdrawalsAsync(long userId, WithdrawalListRequest request, CancellationToken ct = default)
    {
        var (items, totalCount) = await _withdrawalRepo.GetPagedAsync(request.Page, request.PageSize, request.Status, userId, ct);
        var user = await _userRepo.GetByIdAsync(userId, ct);

        var dtos = items.Select(w => MapToDto(w, user?.FullName, user?.Email)).ToList();
        return (dtos, totalCount);
    }

    // ──────────────────────────────────────────────
    //  STAFF: Xem tất cả yêu cầu rút tiền
    // ──────────────────────────────────────────────
    public async Task<(List<WithdrawalRequestDto> Items, int TotalCount)> GetAllWithdrawalsAsync(WithdrawalListRequest request, CancellationToken ct = default)
    {
        var (items, totalCount) = await _withdrawalRepo.GetPagedAsync(request.Page, request.PageSize, request.Status, null, ct);

        var dtos = new List<WithdrawalRequestDto>();
        foreach (var w in items)
        {
            var user = await _userRepo.GetByIdAsync(w.UserId, ct);
            string? processedByName = null;
            if (w.ProcessedBy.HasValue)
            {
                var processor = await _userRepo.GetByIdAsync(w.ProcessedBy.Value, ct);
                processedByName = processor?.FullName;
            }
            dtos.Add(MapToDto(w, user?.FullName, user?.Email, processedByName));
        }
        return (dtos, totalCount);
    }

    public async Task<WithdrawalRequestDto> GetByIdAsync(long withdrawalId, CancellationToken ct = default)
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct)
            ?? throw new NotFoundException("Yêu cầu rút tiền không tồn tại.");
        var user = await _userRepo.GetByIdAsync(withdrawal.UserId, ct);
        var processor = withdrawal.ProcessedBy.HasValue
            ? await _userRepo.GetByIdAsync(withdrawal.ProcessedBy.Value, ct) : null;
        return MapToDto(withdrawal, user?.FullName, user?.Email, processor?.FullName);
    }

    // ──────────────────────────────────────────────
    //  STAFF: Duyệt yêu cầu rút tiền
    // ──────────────────────────────────────────────
    public async Task<WithdrawalRequestDto> ApproveAsync(long withdrawalId, long staffId, ProcessWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct)
            ?? throw new NotFoundException("Yêu cầu rút tiền không tồn tại.");

        if (withdrawal.Status != "Pending")
            throw new ValidationException(new[] { "Chỉ có thể duyệt yêu cầu đang ở trạng thái Chờ xử lý." });

        if (withdrawal.Amount <= 0m || withdrawal.Amount != decimal.Truncate(withdrawal.Amount)
            || withdrawal.Amount > int.MaxValue)
            throw new ValidationException(["Số tiền chuyển phải là số nguyên VND hợp lệ; cần đối soát yêu cầu."]);

        // ── Chi trả THỦ CÔNG (chưa cấu hình kênh PayOS payout) ──
        // Không gọi PayOS. Admin tự chuyển khoản (quét QR hiển thị ở FE) rồi xác nhận mã giao dịch ở bước Complete.
        if (!_payOsService.IsPayoutConfigured)
        {
            var manualNote = string.IsNullOrWhiteSpace(request.Note)
                ? "Duyệt chi trả thủ công — chờ admin chuyển khoản và xác nhận."
                : request.Note;
            withdrawal.Status = "Approved";
            withdrawal.ProcessedBy = staffId;
            withdrawal.ProcessedAt = DateTime.UtcNow;
            withdrawal.ProcessNote = manualNote;
            _withdrawalRepo.Update(withdrawal);
            try
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ValidationException(new[] { "Yêu cầu đang được xử lý đồng thời, vui lòng thử lại." });
            }

            await LogWithdrawalAuditAsync(withdrawalId, staffId, actorRole, "Approve", "Pending", "Approved", manualNote, ct);

            _logger.LogInformation("Staff #{StaffId} approved withdrawal #{WithdrawalId} (manual payout)", staffId, withdrawalId);

            var manualUser = await _userRepo.GetByIdAsync(withdrawal.UserId, ct);
            return MapToDto(withdrawal, manualUser?.FullName, manualUser?.Email);
        }

        // Reserve the instruction durably before making the external call.
        withdrawal.Status = "NeedsManualReview";
        withdrawal.ProcessedBy = staffId;
        withdrawal.ProcessedAt = DateTime.UtcNow;
        withdrawal.ProcessNote = $"Payout {BuildPayoutReferenceId(withdrawal.Id)} awaiting confirmation. {request.Note}";
        _withdrawalRepo.Update(withdrawal);
        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(["Yêu cầu đang được xử lý đồng thời. Vui lòng tải lại để kiểm tra."]);
        }

        var payosNote = "";

        PayoutResult? payoutResult = null;
        try
        {
            var payoutInput = new CreatePayoutInput
            {
                ReferenceId = BuildPayoutReferenceId(withdrawal.Id),
                Amount = (int)withdrawal.Amount,
                Description = $"WITHDRAW {withdrawal.Id}",
                ToBin = ResolveBankBin(withdrawal.BankBin, withdrawal.BankName),
                ToAccountNumber = withdrawal.BankAccountNumber
            };

            payoutResult = await _payOsService.CreatePayoutAsync(payoutInput);
            if (payoutResult is null || string.IsNullOrWhiteSpace(payoutResult.PayoutId))
                throw new InvalidOperationException("PayOS returned no payout identifier.");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Payout outcome unknown for withdrawal {WithdrawalId}; funds remain reserved", withdrawalId);
            // A timeout is not evidence of failure. Do not create a second transfer.
            throw new PayoutOutcomeUnknownException(withdrawal.Id, BuildPayoutReferenceId(withdrawal.Id));
        }

        if (payoutResult != null)
        {
            withdrawal.ExternalTransactionRef = payoutResult.PayoutId;

            // Ghi ref xuống DB ngay khi payout thành công. Nếu không lưu được dù đã retry hết mức,
            // khóa cứng yêu cầu sang NeedsManualReview + log Critical + throw (KHÔNG âm thầm về Approved).
            if (!await PersistPayoutReferenceAsync(withdrawal, payoutResult.PayoutId, ct))
                await FailOpenForManualVerificationAsync(withdrawal, payoutResult.PayoutId, ct);

            payosNote = $"PayOS auto-payout: ID={payoutResult.PayoutId}, State={payoutResult.State}. ";
        }

        withdrawal.Status = "Approved";
        withdrawal.ProcessedBy = staffId;
        withdrawal.ProcessedAt = DateTime.UtcNow;
        withdrawal.ProcessNote = $"{payosNote}{request.Note}";
        _withdrawalRepo.Update(withdrawal);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(new[] { "Yêu cầu đang được xử lý đồng thời, vui lòng thử lại." });
        }

        await LogWithdrawalAuditAsync(withdrawalId, staffId, actorRole, "Approve", "Pending", "Approved", request.Note, ct);

        _logger.LogInformation("Staff #{StaffId} approved withdrawal #{WithdrawalId}", staffId, withdrawalId);

        var user = await _userRepo.GetByIdAsync(withdrawal.UserId, ct);
        return MapToDto(withdrawal, user?.FullName, user?.Email);
    }

    // ──────────────────────────────────────────────
    //  STAFF: Xác nhận đã chuyển khoản xong
    // ──────────────────────────────────────────────
    public async Task<WithdrawalRequestDto> CompleteAsync(long withdrawalId, long staffId, ProcessWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct)
            ?? throw new NotFoundException("Yêu cầu rút tiền không tồn tại.");

        if (withdrawal.Status != "Approved" && withdrawal.Status != "NeedsManualReview")
            throw new ValidationException(new[] { "Chỉ có thể hoàn tất yêu cầu đã được duyệt hoặc đang chờ xác minh thủ công." });

        // ── Hoàn tất THỦ CÔNG (admin đã chuyển khoản và nhập mã giao dịch) ──
        if (!_payOsService.IsPayoutConfigured)
        {
            var manualRef = withdrawal.ExternalTransactionRef;
            if (string.IsNullOrWhiteSpace(manualRef))
                manualRef = request.ExternalTransactionRef?.Trim();
            if (string.IsNullOrWhiteSpace(manualRef))
                throw new ValidationException(["Vui lòng nhập mã giao dịch ngân hàng để xác nhận đã chuyển tiền."]);

            var (_, manualReserved) = await GetVerifiedReservationAsync(withdrawal, ct);
            manualReserved.Status = "Completed";
            manualReserved.ExternalReference = manualRef;

            var manualPreviousStatus = withdrawal.Status;
            withdrawal.ExternalTransactionRef = manualRef;
            withdrawal.Status = "Completed";
            withdrawal.ProcessedBy = staffId;
            withdrawal.ProcessNote = string.IsNullOrWhiteSpace(request.Note)
                ? $"Chi trả thủ công: {manualRef}"
                : request.Note;
            withdrawal.ProcessedAt = DateTime.UtcNow;
            _withdrawalRepo.Update(withdrawal);

            try
            {
                await _unitOfWork.SaveChangesAsync(ct);
            }
            catch (DbUpdateConcurrencyException)
            {
                throw new ValidationException(new[] { "Yêu cầu đang được xử lý đồng thời, vui lòng thử lại." });
            }

            await LogWithdrawalAuditAsync(withdrawalId, staffId, actorRole, "Complete", manualPreviousStatus, "Completed", request.Note, ct);

            await _notificationService.CreateAsync(new CreateNotificationRequest
            {
                UserId = withdrawal.UserId,
                Type = "System",
                Title = "Rút tiền thành công",
                Body = $"Yêu cầu rút {withdrawal.Amount:N0}đ đã được xử lý. Tiền đã chuyển vào tài khoản {withdrawal.BankAccountNumber} ({withdrawal.BankName}).",
                DataJson = "{}",
                Channel = "InApp"
            }, ct);

            _logger.LogInformation("Staff #{StaffId} completed withdrawal #{WithdrawalId} (manual), Ref={Ref}", staffId, withdrawalId, manualRef);

            var manualCompleteUser = await _userRepo.GetByIdAsync(withdrawal.UserId, ct);
            return MapToDto(withdrawal, manualCompleteUser?.FullName, manualCompleteUser?.Email);
        }

        // Reconcile an existing instruction; completion never creates a new payout.
        var payoutId = withdrawal.ExternalTransactionRef;
        if (string.IsNullOrWhiteSpace(payoutId))
            payoutId = request.ExternalTransactionRef?.Trim();
        else if (!string.IsNullOrWhiteSpace(request.ExternalTransactionRef)
            && request.ExternalTransactionRef.Trim() != payoutId)
            throw new ValidationException(["Không được thay thế mã payout đã lưu."]);
        var info = string.IsNullOrWhiteSpace(payoutId)
            ? await _payOsService.FindPayoutByReferenceAsync(BuildPayoutReferenceId(withdrawal.Id))
            : await _payOsService.GetPayoutInfoAsync(payoutId);
        if (info is null)
            throw new ValidationException(["Chưa tìm thấy lệnh chuyển tiền. Tiền tiếp tục được giữ để đối soát."]);
        if (string.IsNullOrWhiteSpace(payoutId))
            payoutId = info.PayoutId;
        EnsureMatchingPayout(withdrawal, info);
        if (info.PayoutId != payoutId || info.ReferenceId != BuildPayoutReferenceId(withdrawal.Id)
            || info.Amount != withdrawal.Amount || info.ToAccountNumber != withdrawal.BankAccountNumber
            || info.ToBin != ResolveBankBin(withdrawal.BankBin, withdrawal.BankName))
            throw new ValidationException(["Thông tin lệnh PayOS không khớp yêu cầu. Tiền tiếp tục được giữ để đối soát."]);
        if (string.IsNullOrWhiteSpace(withdrawal.ExternalTransactionRef))
        {
            withdrawal.ExternalTransactionRef = payoutId;
            _withdrawalRepo.Update(withdrawal);
            await _unitOfWork.SaveChangesAsync(ct);
        }
        if (!string.Equals(info.State, "SUCCEEDED", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException(["Lệnh chuyển tiền chưa thành công; tiền tiếp tục được giữ để đối soát."]);
        withdrawal.ExternalTransactionRef = payoutId;
        var payosNote = $"PayOS verified: {payoutId}. ";
        var (_, reservedTransaction) = await GetVerifiedReservationAsync(withdrawal, ct);
        reservedTransaction.Status = "Completed";
        reservedTransaction.ExternalReference = payoutId;

        var previousStatus = withdrawal.Status;
        withdrawal.Status = "Completed";
        withdrawal.ProcessedBy = staffId;

        withdrawal.ProcessNote = $"{payosNote}{request.Note}";
        withdrawal.ProcessedAt = DateTime.UtcNow;
        _withdrawalRepo.Update(withdrawal);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(new[] { "Yêu cầu đang được xử lý đồng thời, vui lòng thử lại." });
        }

        await LogWithdrawalAuditAsync(withdrawalId, staffId, actorRole, "Complete", previousStatus, "Completed", request.Note, ct);

        // Notify user
        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = withdrawal.UserId,
            Type = "System",
            Title = "Rút tiền thành công",
            Body = $"Yêu cầu rút {withdrawal.Amount:N0}đ đã được xử lý. Tiền đã chuyển vào tài khoản {withdrawal.BankAccountNumber} ({withdrawal.BankName}).",
            DataJson = "{}",
            Channel = "InApp"
        }, ct);

        _logger.LogInformation("Staff #{StaffId} completed withdrawal #{WithdrawalId}, ExternalRef={Ref}", staffId, withdrawalId, request.ExternalTransactionRef);

        var user = await _userRepo.GetByIdAsync(withdrawal.UserId, ct);
        return MapToDto(withdrawal, user?.FullName, user?.Email);
    }

    // ──────────────────────────────────────────────
    //  STAFF: Từ chối yêu cầu + hoàn tiền
    // ──────────────────────────────────────────────
    public async Task<WithdrawalRequestDto> RejectAsync(long withdrawalId, long staffId, RejectWithdrawalRequest request, CancellationToken ct = default, string actorRole = "Staff")
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct)
            ?? throw new NotFoundException("Yêu cầu rút tiền không tồn tại.");

        if (!_payOsService.IsPayoutConfigured)
        {
            // Chi trả thủ công: chưa từng gửi lệnh qua ngân hàng/PayOS nên hoàn ví trực tiếp,
            // không cần tra cứu trạng thái PayOS.
            if (withdrawal.Status is not ("Pending" or "Approved" or "NeedsManualReview"))
                throw new ValidationException(["Không thể hoàn tiền cho yêu cầu ở trạng thái hiện tại."]);
        }
        else if (withdrawal.Status != "Pending" || !string.IsNullOrEmpty(withdrawal.ExternalTransactionRef))
        {
            if (withdrawal.Status is not ("Approved" or "NeedsManualReview"))
                throw new ValidationException(["Không thể hoàn tiền cho yêu cầu ở trạng thái hiện tại."]);
            var info = string.IsNullOrWhiteSpace(withdrawal.ExternalTransactionRef)
                ? await _payOsService.FindPayoutByReferenceAsync(BuildPayoutReferenceId(withdrawal.Id))
                : await _payOsService.GetPayoutInfoAsync(withdrawal.ExternalTransactionRef);
            if (info is null || !string.Equals(info.State, "FAILED", StringComparison.OrdinalIgnoreCase)
                || info.ReferenceId != BuildPayoutReferenceId(withdrawal.Id) || info.Amount != withdrawal.Amount
                || info.ToAccountNumber != withdrawal.BankAccountNumber
                || info.ToBin != ResolveBankBin(withdrawal.BankBin, withdrawal.BankName))
                throw new ValidationException(["Chỉ hoàn tiền khi ngân hàng xác nhận đúng lệnh đã thất bại. Tiền tiếp tục được giữ để đối soát."]);
            EnsureMatchingPayout(withdrawal, info);
            withdrawal.ExternalTransactionRef = info.PayoutId;
        }

        var oldStatus = withdrawal.Status;

        // Refund the frozen amount back to wallet
        var (wallet, reservedTransaction) = await GetVerifiedReservationAsync(withdrawal, ct);
        var refundTx = new WalletTransaction
        {
            WalletId = wallet.Id,
            Type = WalletTransactionType.PayoutReversal,
            Amount = withdrawal.Amount,
            BalanceAfter = wallet.Balance + withdrawal.Amount,
            IdempotencyKey = $"withdrawal_refund_{withdrawalId}",
            Note = $"Hoàn tiền do yêu cầu rút bị từ chối: {request.Reason}",
            Status = "Completed"
        };
        await _walletRepo.AddTransactionAsync(refundTx, ct);
        wallet.Balance += withdrawal.Amount;
        wallet.TotalSpent -= withdrawal.Amount;
        _walletRepo.Update(wallet);
        reservedTransaction.Status = "Reversed";
        reservedTransaction.ExternalReference = withdrawal.ExternalTransactionRef;

        withdrawal.Status = "Rejected";
        withdrawal.ProcessedBy = staffId;
        withdrawal.ProcessNote = request.Reason;
        withdrawal.ProcessedAt = DateTime.UtcNow;
        _withdrawalRepo.Update(withdrawal);

        try
        {
            await _unitOfWork.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ValidationException(new[] { "Giao dịch ví đang bận, vui lòng thử lại." });
        }

        await LogWithdrawalAuditAsync(withdrawalId, staffId, actorRole, "Reject", oldStatus, "Rejected", request.Reason, ct);

        // Notify user
        await _notificationService.CreateAsync(new CreateNotificationRequest
        {
            UserId = withdrawal.UserId,
            Type = "System",
            Title = "Yêu cầu rút tiền bị từ chối",
            Body = $"Yêu cầu rút {withdrawal.Amount:N0}đ đã bị từ chối. Lý do: {request.Reason}. Tiền đã được hoàn lại vào ví.",
            DataJson = "{}",
            Channel = "InApp"
        }, ct);

        _logger.LogInformation("Staff #{StaffId} rejected withdrawal #{WithdrawalId}, Reason={Reason}", staffId, withdrawalId, request.Reason);

        var user = await _userRepo.GetByIdAsync(withdrawal.UserId, ct);
        return MapToDto(withdrawal, user?.FullName, user?.Email);
    }

    // ──────────────────────────────────────────────
    //  USER (Owner/Customer): Lấy thông tin tài khoản ngân hàng hiện tại
    // ──────────────────────────────────────────────
    public async Task<OwnerBankDetailsDto> GetBankAccountAsync(long userId, CancellationToken ct = default)
    {
        var bank = await ResolveBankRecordAsync(userId, requireBankDetails: false, ct);
        return new OwnerBankDetailsDto(bank.AccountNumber, bank.BankName, bank.HolderName, bank.BankBin);
    }

    // ──────────────────────────────────────────────
    //  USER (Owner/Customer): Gửi OTP để xác thực tài khoản NH
    // ──────────────────────────────────────────────
    public async Task RequestBankAccountOtpAsync(long userId, CancellationToken ct = default)
    {
        var user = await _userRepo.GetByIdAsync(userId, ct)
            ?? throw new NotFoundException("Người dùng không tồn tại.");

        await _otpService.CreateOtpAsync(user.Email, OtpPurpose.BankAccountUpdate, userId, null, ct);
    }

    // ──────────────────────────────────────────────
    //  USER (Owner/Customer): Xác thực OTP + lưu thông tin NH
    // ──────────────────────────────────────────────
    public async Task VerifyBankAccountOtpAsync(long userId, VerifyBankAccountOtpRequest request, CancellationToken ct = default)
    {
        var user = await _userRepo.GetByIdAsync(userId, ct)
            ?? throw new NotFoundException("Người dùng không tồn tại.");

        // Verify OTP
        await _otpService.VerifyOtpAsync(user.Email, request.Otp, OtpPurpose.BankAccountUpdate, ct);

        if (string.IsNullOrWhiteSpace(request.BankAccountNumber)
            || string.IsNullOrWhiteSpace(request.BankName)
            || string.IsNullOrWhiteSpace(request.BankAccountHolderName))
            throw new ValidationException(new[] { "Vui lòng nhập đầy đủ số tài khoản, tên ngân hàng và tên chủ tài khoản." });

        var newBank = new
        {
            request.BankAccountNumber,
            request.BankName,
            request.BankAccountHolderName,
            request.BankBin
        };

        // Ưu tiên hồ sơ chủ xe (luồng cũ), nếu không có thì cập nhật hồ sơ khách hàng.
        var ownerProfile = await _userRepo.GetOwnerProfileByUserIdAsync(userId, ct);
        if (ownerProfile != null)
        {
            var oldBank = new
            {
                ownerProfile.BankAccountNumber,
                ownerProfile.BankName,
                ownerProfile.BankAccountHolderName,
                ownerProfile.BankBin
            };

            ownerProfile.BankAccountNumber = request.BankAccountNumber;
            ownerProfile.BankName = request.BankName;
            ownerProfile.BankAccountHolderName = request.BankAccountHolderName;
            ownerProfile.BankBin = request.BankBin;

            _userRepo.UpdateOwnerProfile(ownerProfile);
            await _unitOfWork.SaveChangesAsync(ct);

            await _auditLog.LogAsync(userId, "Owner", "BankAccount.Update", "OwnerProfile", ownerProfile.Id, oldBank, newBank, ct: ct);

            _logger.LogInformation("User #{UserId} updated owner bank account to {Bank} {Account}", userId, request.BankName, request.BankAccountNumber);
            return;
        }

        var customerProfile = await _userRepo.GetCustomerProfileByUserIdAsync(userId, ct)
            ?? throw new ValidationException(new[] { "Bạn chưa có hồ sơ khách hàng." });

        var oldCustomerBank = new
        {
            customerProfile.BankAccountNumber,
            customerProfile.BankName,
            customerProfile.BankAccountHolderName,
            customerProfile.BankBin
        };

        customerProfile.BankAccountNumber = request.BankAccountNumber;
        customerProfile.BankName = request.BankName;
        customerProfile.BankAccountHolderName = request.BankAccountHolderName;
        customerProfile.BankBin = request.BankBin;

        _userRepo.UpdateCustomerProfile(customerProfile);
        await _unitOfWork.SaveChangesAsync(ct);

        await _auditLog.LogAsync(userId, "Customer", "BankAccount.Update", "CustomerProfile", customerProfile.Id, oldCustomerBank, newBank, ct: ct);

        _logger.LogInformation("User #{UserId} updated customer bank account to {Bank} {Account}", userId, request.BankName, request.BankAccountNumber);
    }

    // ──────────────────────────────────────────────
    //  STAFF: Lấy số dư PayOS payout (debug)
    // ──────────────────────────────────────────────
    public async Task<decimal> GetPayOsBalanceAsync(CancellationToken ct = default)
    {
        return await _payOsService.GetPayoutBalanceAsync();
    }

    // ──────────────────────────────────────────────
    //  Helper: Map entity → DTO
    // ──────────────────────────────────────────────
    private async Task LogWithdrawalAuditAsync(
        long withdrawalId, long staffId, string actorRole,
        string action, string? oldStatus, string newStatus, string? note, CancellationToken ct)
    {
        var withdrawal = await _withdrawalRepo.GetByIdAsync(withdrawalId, ct);
        await _auditLog.LogAsync(staffId, actorRole, $"Withdrawal.{action}", "WithdrawalRequest", withdrawalId,
            new { Status = oldStatus }, new { Status = newStatus, Note = note, withdrawal?.Amount, withdrawal?.UserId,
                withdrawal?.WalletTransactionId, withdrawal?.ExternalTransactionRef }, ct: ct);
    }
    private WithdrawalRequestDto MapToDto(WithdrawalRequest w, string? userFullName = null, string? userEmail = null, string? processedByName = null)
    {
        return new WithdrawalRequestDto(
            w.Id, w.UserId, userFullName, userEmail,
            w.Amount, w.BankAccountNumber, w.BankName, w.BankAccountHolderName, w.BankBin,
            w.Status, w.ProcessedBy, processedByName, w.ProcessNote, w.ExternalTransactionRef,
            w.ProcessedAt, w.CreatedAt, _payOsService.IsPayoutConfigured
        );
    }
}
