using Microsoft.Extensions.Logging.Abstractions;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Interfaces;
using MoveVN.Application.Modules.AvailabilityAlerts.DTOs;
using MoveVN.Application.Modules.AvailabilityAlerts.Interfaces;
using MoveVN.Application.Modules.AvailabilityAlerts.Services;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Domain.Common;
using MoveVN.Domain.Entities;

namespace MoveVN.Tests;

// Business orchestration tests without EF, a database provider or application startup.
public class VehicleAvailabilityAlertServiceTests
{
    [Fact]
    public async Task Registration_normalizes_vietnam_time_and_enforces_limit_under_the_user_lock()
    {
        var f = new Fixture();
        var local = DateTime.SpecifyKind(f.Start.AddHours(7), DateTimeKind.Unspecified);
        var result = await f.Service.RegisterAsync(1, 10, local, local.AddDays(1), default);
        Assert.Equal(f.Start, result.StartDate);
        Assert.Equal(f.Start.AddDays(1), result.EndDate);
        Assert.Equal(new[] { "begin", "lock", "count", "insert", "commit" }, f.Events);
        Assert.Empty(f.Repository.Notifications);
    }

    [Fact]
    public async Task Duplicate_that_appears_after_lock_is_returned_without_another_insert()
    {
        var f = new Fixture(); f.Repository.DuplicateAfterLock = true;
        var result = await f.Service.RegisterAsync(1, 10, f.Start, f.Start.AddDays(1), default);
        Assert.Equal(42, result.Id);
        Assert.Equal(new[] { "begin", "lock", "commit" }, f.Events);
    }

    [Fact]
    public async Task Active_limit_rejection_does_not_insert_or_commit()
    {
        var f = new Fixture(); f.Repository.ActiveCount = 50;
        await Assert.ThrowsAsync<AppException>(() => f.Service.RegisterAsync(1, 10, f.Start, f.Start.AddDays(1), default));
        Assert.Equal(new[] { "begin", "lock", "count", "rollback" }, f.Events);
    }

    [Fact]
    public async Task Scan_persists_before_commit_and_dispatches_only_after_commit()
    {
        var f = new Fixture(); f.Repository.Unavailable = false;
        await f.Service.ScanAsync(default);
        var saved = f.Events.IndexOf("save"); var committed = f.Events.IndexOf("commit");
        var dispatched = f.Events.IndexOf("realtime");
        Assert.True(saved >= 0 && saved < committed && committed < dispatched);
        Assert.Single(f.Repository.Notifications);
        Assert.Equal(AvailabilityAlertStatus.Notified, f.Repository.Alert.Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Failed_save_or_commit_never_dispatches_a_notification(bool failSave)
    {
        var f = new Fixture(); f.Repository.Unavailable = false;
        f.UnitOfWork.FailSave = failSave; f.UnitOfWork.FailCommit = !failSave;
        await Assert.ThrowsAsync<IOException>(() => f.Service.ScanAsync(default));
        Assert.DoesNotContain("realtime", f.Events);
        Assert.Contains("rollback", f.Events);
    }

    [Fact]
    public async Task Cancelled_scan_does_not_open_a_transaction_or_read_a_batch()
    {
        var f = new Fixture(); using var source = new CancellationTokenSource(); source.Cancel();
        await f.Service.ScanAsync(source.Token);
        Assert.Empty(f.Events);
    }

    private sealed class Fixture
    {
        public List<string> Events { get; } = [];
        public FakeUnitOfWork UnitOfWork { get; }
        public FakeRepository Repository { get; }
        public VehicleAvailabilityAlertService Service { get; }
        public DateTime Start => Repository.Alert.StartDate;
        public Fixture()
        {
            UnitOfWork = new(Events);
            Repository = new(UnitOfWork, Events);
            Service = new(Repository, UnitOfWork, new FakeRealtime(UnitOfWork, Events),
                NullLogger<VehicleAvailabilityAlertService>.Instance);
        }
    }

    private sealed class FakeUnitOfWork(List<string> events) : IUnitOfWork
    {
        public bool InTransaction { get; private set; }
        public bool FailSave { get; set; }
        public bool FailCommit { get; set; }
        public IGenericRepository<T> Repository<T>() where T : BaseEntity => throw new NotSupportedException();
        public Task<int> SaveChangesAsync(CancellationToken ct = default)
        {
            Assert.True(InTransaction); events.Add("save");
            return FailSave ? Task.FromException<int>(new IOException("Save failed")) : Task.FromResult(1);
        }
        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken ct = default)
        {
            events.Add("begin"); InTransaction = true;
            try
            {
                await operation(ct);
                if (FailCommit) throw new IOException("Commit failed");
                events.Add("commit");
            }
            catch { events.Add("rollback"); throw; }
            finally { InTransaction = false; }
        }
        public void Dispose() { }
    }

    private sealed class FakeRepository(FakeUnitOfWork unitOfWork, List<string> events) : IVehicleAvailabilityAlertRepository
    {
        public VehicleAvailabilityAlert Alert { get; } = new() { Id = 42, UserId = 1, VehicleId = 10,
            StartDate = DateTime.UtcNow.Date.AddDays(10), EndDate = DateTime.UtcNow.Date.AddDays(11) };
        public List<Notification> Notifications { get; } = [];
        public int ActiveCount { get; set; }
        public bool Unavailable { get; set; } = true;
        public bool DuplicateAfterLock { get; set; }
        public Task<PagedResult<AvailabilityAlertResponse>> GetPagedAsync(long userId, long? vehicleId, int page, int pageSize, CancellationToken ct) => throw new NotSupportedException();
        public Task<Vehicle?> GetVehicleAsync(long vehicleId, CancellationToken ct) => Task.FromResult<Vehicle?>(new() {
            Id = 10, OwnerId = 2, Status = VehicleStatus.Approved, Brand = new() { Name = "Honda" }, Model = new() { Name = "City" } });
        public Task<bool> IsUserActiveAsync(long userId, CancellationToken ct) => Task.FromResult(true);
        public Task<VehicleAvailabilityAlert?> FindActiveAsync(long userId, long vehicleId, DateTime start, DateTime end, CancellationToken ct) =>
            Task.FromResult(DuplicateAfterLock && unitOfWork.InTransaction ? Alert : null);
        public Task<bool> HasBlockingBookingAsync(long userId, long vehicleId, DateTime start, DateTime end, CancellationToken ct) => Task.FromResult(false);
        public Task<bool> IsVehicleUnavailableAsync(long vehicleId, DateTime start, DateTime end, CancellationToken ct) => Task.FromResult(Unavailable);
        public Task LockUserAsync(long userId, CancellationToken ct)
        { Assert.True(unitOfWork.InTransaction); events.Add("lock"); return Task.CompletedTask; }
        public Task<int> CountActiveAsync(long userId, DateTime now, CancellationToken ct)
        { Assert.True(unitOfWork.InTransaction); events.Add("count"); return Task.FromResult(ActiveCount); }
        public Task<VehicleAvailabilityAlert> InsertActiveAsync(long userId, long vehicleId, DateTime start, DateTime end, DateTime now, CancellationToken ct)
        {
            Assert.True(unitOfWork.InTransaction); events.Add("insert");
            Assert.Equal(Alert.StartDate, start); Assert.Equal(Alert.EndDate, end);
            return Task.FromResult(Alert);
        }
        public Task<bool> CancelOwnedAsync(long userId, long id, DateTime now, CancellationToken ct) => throw new NotSupportedException();
        public Task<List<VehicleAvailabilityAlert>> GetActiveBatchForUpdateAsync(long afterId, int batchSize, CancellationToken ct)
        { Assert.True(unitOfWork.InTransaction); return Task.FromResult<List<VehicleAvailabilityAlert>>(afterId < Alert.Id ? [Alert] : []); }
        public void AddNotification(Notification notification)
        { Assert.True(unitOfWork.InTransaction); Notifications.Add(notification); }
        public Task<int> CountUnreadNotificationsAsync(long userId, CancellationToken ct)
        { Assert.False(unitOfWork.InTransaction); return Task.FromResult(Notifications.Count); }
        public void ClearTracking() { }
    }

    private sealed class FakeRealtime(FakeUnitOfWork unitOfWork, List<string> events) : INotificationRealtimeDispatcher
    {
        public Task SendCreatedAsync(long userId, NotificationResponse item, int unread, CancellationToken ct = default)
        { Assert.False(unitOfWork.InTransaction); events.Add("realtime"); return Task.CompletedTask; }
        public Task SendUnreadCountAsync(long userId, int unread, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
