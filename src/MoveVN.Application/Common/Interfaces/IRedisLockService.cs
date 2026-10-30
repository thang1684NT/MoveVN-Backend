namespace MoveVN.Application.Common.Interfaces;

public interface IRedisLockService
{
    Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default);
    Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default);
}

/// <summary>
/// <c>IsNoOp = true</c> khi lock được cấp ở chế độ fail-open (Redis chưa cấu hình
/// hoặc đang sập): nghiệp vụ vẫn chạy nhưng không có khoá phân tán, release bỏ qua.
/// </summary>
public record RedisLock(string Key, string Value, DateTime AcquiredAt, bool IsNoOp = false);
