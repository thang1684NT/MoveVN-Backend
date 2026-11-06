using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MoveVN.Api.Services;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AvailabilityAlerts.DTOs;
using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Infrastructure.Services.Assistant;

namespace MoveVN.Tests;

public sealed class BackgroundShutdownWaitTests
{
    [Theory]
    [InlineData("contract", false)]
    [InlineData("contract", true)]
    [InlineData("availability", false)]
    [InlineData("availability", true)]
    [InlineData("assistant", false)]
    [InlineData("assistant", true)]
    public async Task Cancellation_during_first_operation_completes_execution_normally(string kind, bool cancelStartup)
    {
        var entered = Signal();
        async Task Work(CancellationToken ct)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
        }
        var logs = new CapturedLogs();
        using var provider = Services(Work).BuildServiceProvider();
        using var worker = Worker(kind, provider, logs);
        using var startup = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await worker.StartAsync(startup.Token);
        await entered.Task.WaitAsync(timeout.Token);
        if (cancelStartup) startup.Cancel();
        else await worker.StopAsync(timeout.Token);
        await worker.ExecuteTask!.WaitAsync(timeout.Token);

        worker.ExecuteTask.IsCompletedSuccessfully.Should().BeTrue();
        logs.Entries.Should().BeEmpty();
    }

    [Theory]
    [InlineData("contract")]
    [InlineData("availability")]
    [InlineData("assistant")]
    [InlineData("payout")]
    public async Task Stop_while_idle_completes_timer_or_channel_wait_normally(string kind)
    {
        var calls = 0;
        var logs = new CapturedLogs();
        using var provider = Services(_ => { Interlocked.Increment(ref calls); return Task.CompletedTask; }).BuildServiceProvider();
        using var worker = Worker(kind, provider, logs);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        // The first operation completes synchronously, so StartAsync reaches the actual idle wait.
        await worker.StartAsync(default);
        worker.ExecuteTask!.IsCompleted.Should().BeFalse();
        if (kind == "payout") provider.GetRequiredService<ProbePayOs>().Probes.Should().Be(1);
        else calls.Should().Be(1);
        await worker.StopAsync(timeout.Token);
        await worker.ExecuteTask.WaitAsync(timeout.Token);

        worker.ExecuteTask.IsCompletedSuccessfully.Should().BeTrue();
        logs.Entries.Should().BeEmpty();
    }

    [Theory]
    [InlineData("contract", false)]
    [InlineData("contract", true)]
    [InlineData("availability", false)]
    [InlineData("availability", true)]
    [InlineData("assistant", false)]
    [InlineData("assistant", true)]
    public async Task Unrelated_failure_retains_warning_and_retry_behavior(string kind, bool unrelatedCancellation)
    {
        Exception failure = unrelatedCancellation
            ? new OperationCanceledException("A separate operation was cancelled.", new CancellationToken(true))
            : new InvalidOperationException("Isolated worker failure.");
        var logs = new CapturedLogs();
        using var provider = Services(_ => Task.FromException(failure)).BuildServiceProvider();
        using var worker = Worker(kind, provider, logs);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await worker.StartAsync(default);
        await logs.Observed.Task.WaitAsync(timeout.Token);
        worker.ExecuteTask!.IsCompleted.Should().BeFalse();
        await worker.StopAsync(timeout.Token);
        await worker.ExecuteTask.WaitAsync(timeout.Token);

        worker.ExecuteTask.IsCompletedSuccessfully.Should().BeTrue();
        var entry = logs.Entries.Should().ContainSingle().Which;
        entry.Level.Should().Be(LogLevel.Warning);
        if (kind == "assistant") entry.Message.Should().Contain(failure.GetType().Name);
        else entry.Exception.Should().BeSameAs(failure);
    }

    [Fact]
    public async Task Unexpected_payout_startup_failure_still_faults_execution()
    {
        var failure = new InvalidOperationException("Unexpected payout configuration failure.");
        using var provider = new ServiceCollection().AddSingleton<IPayOsService>(_ => throw failure).BuildServiceProvider();
        using var worker = Worker("payout", provider, new CapturedLogs());

        Func<Task> start = () => worker.StartAsync(default);

        (await start.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(failure);
        worker.ExecuteTask!.IsFaulted.Should().BeTrue();
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private static ServiceCollection Services(Func<CancellationToken, Task> work)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISystemConfigService>(new WorkConfig(work));
        services.AddSingleton<IVehicleAvailabilityAlertService>(new WorkAvailability(work));
        services.AddSingleton<IAssistantSchemaReadiness>(new WorkReadiness(work));
        services.AddSingleton<ProbePayOs>();
        services.AddSingleton<IPayOsService>(sp => sp.GetRequiredService<ProbePayOs>());
        // No database, processor, Redis, SMTP, or external provider is registered.
        return services;
    }

    private static BackgroundService Worker(string kind, ServiceProvider provider, CapturedLogs logs)
    {
        var scopes = provider.GetRequiredService<IServiceScopeFactory>();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            { ["Payout:EnableReconciliation"] = "true" }).Build();
        return kind switch
        {
            "contract" => new ContractLifecycleBackgroundService(scopes, new CapturingLogger<ContractLifecycleBackgroundService>(logs)),
            "availability" => new VehicleAvailabilityAlertBackgroundService(scopes, new CapturingLogger<VehicleAvailabilityAlertBackgroundService>(logs)),
            "assistant" => new AssistantWorker(new AssistantScheduler(), scopes, new CapturingLogger<AssistantWorker>(logs), configuration),
            "payout" => new BookingPayoutBackgroundService(scopes, new CapturingLogger<BookingPayoutBackgroundService>(logs), configuration),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
    }

    private sealed class WorkConfig(Func<CancellationToken, Task> work) : ISystemConfigService
    {
        public async Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
        { await work(cancellationToken); return false; }
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default) => Task.FromResult(fallback);
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class WorkAvailability(Func<CancellationToken, Task> work) : IVehicleAvailabilityAlertService
    {
        public Task ScanAsync(CancellationToken ct) => work(ct);
        public Task<PagedResult<AvailabilityAlertResponse>> ListAsync(long userId, long? vehicleId, int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<AvailabilityAlertRegistrationResponse> RegisterAsync(long userId, long vehicleId, DateTime start, DateTime end, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> CancelAsync(long userId, long id, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class WorkReadiness(Func<CancellationToken, Task> work) : IAssistantSchemaReadiness
    {
        public async Task<AssistantSchemaState> CheckAsync(CancellationToken ct)
        { await work(ct); return AssistantSchemaState.MigrationRequired; }
    }

    private sealed class ProbePayOs : IPayOsService
    {
        public int Probes { get; private set; }
        public bool IsPayoutConfigured { get { Probes++; return true; } }
        public Task<PaymentLinkResult> CreatePaymentLinkAsync(CreatePaymentLinkInput input) => throw new NotSupportedException();
        public Task<PaymentLinkInfo> GetPaymentLinkInfoAsync(long orderCode) => throw new NotSupportedException();
        public Task CancelPaymentLinkAsync(long orderCode, string reason) => throw new NotSupportedException();
        public Task<PayoutResult> CreatePayoutAsync(CreatePayoutInput input) => throw new NotSupportedException();
        public Task<PayoutInfo> GetPayoutInfoAsync(string payoutId) => throw new NotSupportedException();
        public Task<decimal> GetPayoutBalanceAsync() => throw new NotSupportedException();
        public bool VerifyWebhookSignature(string rawBody, string signature) => throw new NotSupportedException();
    }

    private sealed record CapturedEntry(LogLevel Level, Exception? Exception, string Message);

    private sealed class CapturedLogs
    {
        public ConcurrentQueue<CapturedEntry> Entries { get; } = new();
        public TaskCompletionSource Observed { get; } = Signal();
    }

    private sealed class CapturingLogger<T>(CapturedLogs logs) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            logs.Entries.Enqueue(new CapturedEntry(level, exception, formatter(state, exception)));
            logs.Observed.TrySetResult();
        }
    }
}
