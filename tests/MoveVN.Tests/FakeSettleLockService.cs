using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Tests;

/// <summary>
/// Lock service giả cho test: luôn acquire thành công. Dùng chung cho mọi test chạm
/// đường hủy/quyết toán booking (API + job nền) để không cần Upstash Redis thật.
/// </summary>
internal sealed class FakeSettleLockService : IRedisLockService
{
    public Task<RedisLock?> AcquireLockAsync(string lockKey, TimeSpan expiry, CancellationToken cancellationToken = default)
        => Task.FromResult<RedisLock?>(new RedisLock(lockKey, "test", DateTime.UtcNow));

    public Task ReleaseLockAsync(RedisLock lockObj, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
