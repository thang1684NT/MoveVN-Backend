using System.Collections.Concurrent;
using System.Reflection;
using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Api.Services;

namespace MoveVN.Tests;

public class RecurringJobRegistrationTests
{
    [Fact]
    public async Task Locked_job_is_retried_without_preventing_other_jobs_from_registering()
    {
        var manager = DispatchProxy.Create<IRecurringJobManager, ManagerProxy>();
        var proxy = (ManagerProxy)manager;
        var attempts = new ConcurrentDictionary<string, int>();
        proxy.Call = id =>
        {
            var attempt = attempts.AddOrUpdate(id, 1, (_, count) => count + 1);
            if (id == "assistant-pending-work" && attempt == 1)
                throw new PostgreSqlDistributedLockException("Busy");
        };
        using var worker = new RecurringJobRegistrationService(manager,
            NullLogger<RecurringJobRegistrationService>.Instance) { RetryDelay = TimeSpan.FromMilliseconds(1) };

        await worker.StartAsync(default);
        await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(5, attempts.Count);
        Assert.Equal(2, attempts["assistant-pending-work"]);
        Assert.All(attempts.Where(x => x.Key != "assistant-pending-work"), x => Assert.Equal(1, x.Value));
    }

    [Fact]
    public async Task Shutdown_while_waiting_for_lock_completes_normally()
    {
        var manager = DispatchProxy.Create<IRecurringJobManager, ManagerProxy>();
        var attempted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        ((ManagerProxy)manager).Call = _ =>
        {
            attempted.TrySetResult();
            throw new PostgreSqlDistributedLockException("Busy");
        };
        using var worker = new RecurringJobRegistrationService(manager,
            NullLogger<RecurringJobRegistrationService>.Instance) { RetryDelay = TimeSpan.FromHours(1) };

        await worker.StartAsync(default);
        await attempted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await worker.StopAsync(timeout.Token);
        await worker.ExecuteTask!.WaitAsync(timeout.Token);

        Assert.True(worker.ExecuteTask.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task Unexpected_registration_errors_are_not_silently_ignored()
    {
        var manager = DispatchProxy.Create<IRecurringJobManager, ManagerProxy>();
        ((ManagerProxy)manager).Call = _ => throw new InvalidOperationException("Invalid job configuration");
        using var worker = new RecurringJobRegistrationService(manager,
            NullLogger<RecurringJobRegistrationService>.Instance);

        await worker.StartAsync(default);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    public class ManagerProxy : DispatchProxy
    {
        public Action<string> Call { get; set; } = _ => { };

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Call((string)args![0]!);
            return null;
        }
    }
}
