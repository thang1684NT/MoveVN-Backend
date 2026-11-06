using System.Collections;
using System.Linq.Expressions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MoveVN.Api.Services;
using MoveVN.Application.Modules.SystemConfigs.DTOs;
using MoveVN.Application.Modules.SystemConfigs.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;

namespace MoveVN.Tests;

public class BackgroundServiceShutdownTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Shutdown_during_initial_batch_completes_normally(bool email, bool cancelStartToken)
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<int> InitialWork(CancellationToken cancellationToken)
        {
            entered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        var logs = new CapturedLogs();
        using var provider = Services(InitialWork).BuildServiceProvider();
        using var worker = Worker(email, provider, logs);
        using var startup = new CancellationTokenSource();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await worker.StartAsync(startup.Token);
        await entered.Task.WaitAsync(timeout.Token);
        if (cancelStartToken) startup.Cancel();
        else await worker.StopAsync(timeout.Token);
        await worker.ExecuteTask!.WaitAsync(timeout.Token);

        worker.ExecuteTask.IsCompletedSuccessfully.Should().BeTrue();
        logs.Entries.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Unexpected_initial_failure_is_logged_and_worker_stays_alive(bool email, bool unrelatedCancellation)
    {
        Exception failure = unrelatedCancellation
            ? new OperationCanceledException("A different operation was cancelled.", new CancellationToken(true))
            : new InvalidOperationException("Isolated batch failure.");
        var logs = new CapturedLogs();
        using var provider = Services(_ => Task.FromException<int>(failure)).BuildServiceProvider();
        using var worker = Worker(email, provider, logs);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await worker.StartAsync(default);
        await logs.Observed.Task.WaitAsync(timeout.Token);
        worker.ExecuteTask!.IsCompleted.Should().BeFalse();
        await worker.StopAsync(timeout.Token);
        await worker.ExecuteTask.WaitAsync(timeout.Token);

        worker.ExecuteTask.IsCompletedSuccessfully.Should().BeTrue();
        logs.Entries.Should().ContainSingle().Which.Should().Be((email ? LogLevel.Error : LogLevel.Warning, failure));
    }

    private static ServiceCollection Services(Func<CancellationToken, Task<int>> work)
    {
        var services = new ServiceCollection();
        services.AddSingleton<ISystemConfigService>(new WaitingConfig(work));
        services.AddScoped<AppDbContext>(_ => new WaitingEmailContext(work));
        return services;
    }

    private static BackgroundService Worker(bool email, ServiceProvider provider, CapturedLogs logs)
        => email
            ? new EmailDeliveryBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), new CapturingLogger<EmailDeliveryBackgroundService>(logs))
            : new BookingReminderBackgroundService(provider.GetRequiredService<IServiceScopeFactory>(), new CapturingLogger<BookingReminderBackgroundService>(logs));

    private sealed class WaitingConfig(Func<CancellationToken, Task<int>> work) : ISystemConfigService
    {
        public async Task<bool> GetBoolAsync(string key, bool fallback, CancellationToken cancellationToken = default)
            => await work(cancellationToken) > 0;
        public Task<int> GetIntAsync(string key, int fallback, CancellationToken cancellationToken = default) => Task.FromResult(fallback);
        public Task<string> GetStringAsync(string key, string fallback, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<decimal> GetDecimalAsync(string key, decimal fallback, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> GetAllAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SystemConfigResponse>> UpdateAsync(UpdateSystemConfigRequest request, long? updatedBy, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    // ExecuteUpdate reaches only this async provider. No provider connection, SQL or SMTP is used.
    private sealed class WaitingEmailContext(Func<CancellationToken, Task<int>> work)
        : AppDbContext(new DbContextOptionsBuilder<AppDbContext>().Options)
    {
        public override DbSet<TEntity> Set<TEntity>() => typeof(TEntity) == typeof(EmailLog)
            ? (DbSet<TEntity>)(object)new WaitingSet<EmailLog>(new WaitingQueryProvider(work))
            : throw new NotSupportedException();
    }

    private sealed class WaitingSet<TEntity>(IQueryProvider provider) : DbSet<TEntity>, IQueryable<TEntity> where TEntity : class
    {
        public override IEntityType EntityType => throw new NotSupportedException();
        Type IQueryable.ElementType => typeof(TEntity);
        Expression IQueryable.Expression => Expression.Constant(this);
        IQueryProvider IQueryable.Provider => provider;
        IEnumerator<TEntity> IEnumerable<TEntity>.GetEnumerator() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => throw new NotSupportedException();
    }

    private sealed class WaitingQuery<TEntity>(Expression expression, IQueryProvider provider) : IQueryable<TEntity>
    {
        public Type ElementType => typeof(TEntity);
        public Expression Expression => expression;
        public IQueryProvider Provider => provider;
        public IEnumerator<TEntity> GetEnumerator() => throw new NotSupportedException();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class WaitingQueryProvider(Func<CancellationToken, Task<int>> work) : IAsyncQueryProvider
    {
        public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new WaitingQuery<TElement>(expression, this);
        public TResult ExecuteAsync<TResult>(Expression expression, CancellationToken cancellationToken = default)
            => (TResult)(object)work(cancellationToken);
        public IQueryable CreateQuery(Expression expression) => throw new NotSupportedException();
        public object? Execute(Expression expression) => throw new NotSupportedException();
        public TResult Execute<TResult>(Expression expression) => throw new NotSupportedException();
    }

    private sealed class CapturedLogs
    {
        public List<(LogLevel Level, Exception? Exception)> Entries { get; } = [];
        public TaskCompletionSource Observed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class CapturingLogger<T>(CapturedLogs logs) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            logs.Entries.Add((logLevel, exception));
            logs.Observed.TrySetResult();
        }
    }
}
