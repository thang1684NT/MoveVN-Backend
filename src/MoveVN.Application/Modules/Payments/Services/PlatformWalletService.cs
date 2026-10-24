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
/// Thứ tự đọc cấu hình: biến môi trường PLATFORM_WALLET_USER_ID trước, bảng SystemConfig sau.
/// </summary>
public interface IPlatformWalletService
{
    Task<long> GetPlatformWalletUserIdAsync(CancellationToken ct = default);
    Task<Wallet> GetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default);
    Task<long?> TryGetPlatformWalletUserIdAsync(CancellationToken ct = default);
    Task<Wallet?> TryGetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default);
}

public sealed class PlatformWalletService : IPlatformWalletService
{
    public const string PlatformWalletUserIdEnvironmentVariable = "PLATFORM_WALLET_USER_ID";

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
        var (userId, error) = await ResolvePlatformWalletUserIdAsync(ct);
        if (userId is null)
            throw new ValidationException([error ?? "Chưa cấu hình chủ sở hữu ví nền tảng."]);
        return userId.Value;
    }

    public async Task<long?> TryGetPlatformWalletUserIdAsync(CancellationToken ct = default)
    {
        var (userId, error) = await ResolvePlatformWalletUserIdAsync(ct);
        if (userId is null)
        {
            _logger.LogWarning("Không thể xác định ví nền tảng: {Error}", error);
            return null;
        }
        return userId;
    }

    public async Task<Wallet> GetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default)
    {
        var platformUserId = await GetPlatformWalletUserIdAsync(ct);
        return await GetOrCreateWalletForUserAsync(platformUserId, now, ct);
    }

    public async Task<Wallet?> TryGetOrCreatePlatformWalletAsync(DateTime now, CancellationToken ct = default)
    {
        var platformUserId = await TryGetPlatformWalletUserIdAsync(ct);
        return platformUserId is null
            ? null
            : await GetOrCreateWalletForUserAsync(platformUserId.Value, now, ct);
    }

    /// <summary>
    /// Trả về (UserId, null) nếu cấu hình hợp lệ; ngược lại (null, lý do rõ ràng).
    /// Lý do nằm trong Error để caller log được câu chữ thật, không phải
    /// "One or more validation failures have occurred" chung chung.
    /// </summary>
    private async Task<(long? UserId, string? Error)> ResolvePlatformWalletUserIdAsync(CancellationToken ct)
    {
        var adminIds = await _disputeRepository.GetAdminUserIdsAsync(ct);

        // Ưu tiên biến môi trường: sửa cấu hình không cần đụng database,
        // và không bị ảnh hưởng khi bản ghi SystemConfig bị xóa/sửa sai.
        var envValue = Environment.GetEnvironmentVariable(PlatformWalletUserIdEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(envValue))
        {
            if (!long.TryParse(envValue.Trim(), out var envUserId) || envUserId <= 0)
                return (null, $"Biến môi trường {PlatformWalletUserIdEnvironmentVariable}='{envValue}' không hợp lệ (cần số nguyên dương).");
            if (!adminIds.Contains(envUserId))
                return (null, $"{PlatformWalletUserIdEnvironmentVariable} trỏ tới user #{envUserId} nhưng tài khoản này không có vai trò Admin.");
            return (envUserId, null);
        }

        var configuredId = _systemConfig is null ? 0
            : await _systemConfig.GetIntAsync(SystemConfigKeys.PlatformWalletUserId, 0, ct);
        if (configuredId > 0)
        {
            if (!adminIds.Contains(configuredId))
                return (null, $"Cấu hình {SystemConfigKeys.PlatformWalletUserId} trỏ tới user #{configuredId} nhưng tài khoản này không có vai trò Admin.");
            return (configuredId, null);
        }

        if (adminIds.Count == 1)
        {
            _logger.LogWarning("{ConfigKey} chưa được cấu hình; tạm dùng Admin duy nhất {AdminId}.",
                SystemConfigKeys.PlatformWalletUserId, adminIds[0]);
            return (adminIds[0], null);
        }

        return (null, adminIds.Count == 0
            ? "Chưa có tài khoản Admin nào để làm chủ sở hữu ví nền tảng."
            : $"Có nhiều tài khoản Admin. Hãy cấu hình {SystemConfigKeys.PlatformWalletUserId} (hoặc biến môi trường {PlatformWalletUserIdEnvironmentVariable}).");
    }

    private async Task<Wallet> GetOrCreateWalletForUserAsync(long platformUserId, DateTime now, CancellationToken ct)
    {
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
