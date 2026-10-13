using Microsoft.Extensions.Logging;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.AuditLogs.Interfaces;
using MoveVN.Application.Modules.Disputes.Interfaces;
using MoveVN.Application.Modules.Payments.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using System.Text.Json;

namespace MoveVN.Application.Modules.Payments.Services;

/// <summary>
/// Ví nền tảng (platform wallet): nơi giữ phí nền tảng.
/// Trước đây code rải rác gọi GetAdminUserIds().First() nên dễ lệch khi xóa/đổi admin đầu.
/// Service này tập trung 1 chỗ và khóa vào Admin được cấu hình rõ ràng.
/// </summary>
public interface IPlatformWalletService
{
    Task<long> GetPlatformWalletUserIdAsync(CancellationToken ct = default);
    Task<Wallet> GetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default);
}

public sealed class PlatformWalletService : IPlatformWalletService
{
    private readonly IWalletRepository _walletRepo;
    private readonly IDisputeRepository _disputeRepository;
    private readonly ILogger<PlatformWalletService> _logger;
    private readonly IAuditLogService _auditLog;
    private readonly ISystemConfigService? _systemConfig;

    public PlatformWalletService(
        IWalletRepository walletRepo,
        IDisputeRepository disputeRepository,
        ILogger<PlatformWalletService> logger,
        IAuditLogService auditLog,
        ISystemConfigService? systemConfig = null)
    {
        _walletRepo = walletRepo;
        _disputeRepository = disputeRepository;
        _logger = logger;
        _auditLog = auditLog;
        _systemConfig = systemConfig;
    }

    public async Task<long> GetPlatformWalletUserIdAsync(CancellationToken ct = default)
    {
        var adminIds = await _disputeRepository.GetAdminUserIdsAsync(ct);
        var configuredId = _systemConfig is null ? 0
            : await _systemConfig.GetIntAsync(SystemConfigKeys.PlatformWalletUserId, 0, ct);
        if (configuredId > 0)
        {
            if (!adminIds.Contains(configuredId))
                throw new ValidationException([$"Ví nền tảng cấu hình user #{configuredId} nhưng tài khoản này không có vai trò Admin."]);
            return configuredId;
        }

        if (adminIds.Count == 1)
        {
            _logger.LogWarning("platform_wallet_user_id chưa được cấu hình; tạm dùng Admin duy nhất {AdminId}.", adminIds[0]);
            return adminIds[0];
        }

        throw new ValidationException(adminIds.Count == 0
            ? ["Không thể quyết toán phí nền tảng vì chưa có tài khoản Admin."]
            : ["Có nhiều tài khoản Admin. Hãy cấu hình platform_wallet_user_id trước khi quyết toán."]);
    }

    public async Task<Wallet> GetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default)
    {
        var platformUserId = await GetPlatformWalletUserIdAsync(ct);
        var wallet = (await _walletRepo.FindAsync(w => w.UserId == platformUserId, ct)).FirstOrDefault();
        if (wallet is not null)
            return wallet;

        wallet = new Wallet { UserId = platformUserId, UpdatedAt = now };
        await _walletRepo.AddAsync(wallet, ct);
        await _auditLog.LogAsync(null, "System", "Wallet.PlatformWalletCreated", "Wallet", 0,
            null, JsonSerializer.Serialize(new { platformUserId, now }), ct: ct);
        return wallet;
    }
}
