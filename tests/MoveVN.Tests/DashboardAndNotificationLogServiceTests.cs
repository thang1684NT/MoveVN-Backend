using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.AdminDashboard;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Application.Modules.UserSecurity.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class DashboardAndNotificationLogServiceTests
{
    [Fact]
    public async Task NotificationRepositoryFiltersPagesAndHidesEmailContent()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var date = new DateTime(2026, 10, 10, 0, 0, 0, DateTimeKind.Utc);
        db.EmailLogs.AddRange(
            new EmailLog { Id = 1, RecipientEmail = "one@example.com", Subject = "Booking", EmailType = "Otp", Status = "Sent", ContentPreview = "secret", CreatedAt = date },
            new EmailLog { Id = 2, RecipientEmail = "two@example.com", Subject = "Booking", EmailType = "Otp", Status = "Sent", CreatedAt = date.AddDays(1) },
            new EmailLog { Id = 3, RecipientEmail = "three@example.com", Subject = "Other", EmailType = "Other", Status = "Failed", CreatedAt = date });
        await db.SaveChangesAsync();
        var repo = new NotificationLogRepository(db);
        var result = await repo.GetEmailsAsync("booking", "Sent", "Otp", null, date, date.AddDays(2), 2, 1, default);
        Assert.Equal(2, result.TotalCount);
        Assert.Equal(1, result.PageSize);
        Assert.Single(result.Items);
        Assert.Equal(1, result.Items[0].Id);
        Assert.Null((await repo.GetEmailAsync(1, false, default))!.ContentPreview);
        Assert.Equal("secret", (await repo.GetEmailAsync(1, true, default))!.ContentPreview);
        Assert.Null(await repo.GetEmailAsync(99, false, default));
    }

    [Fact]
    public async Task DashboardRepositoryAggregatesFilteredBookingsAndHandlesEmptyData()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new AppDbContext(options);
        var start = new DateTime(2026, 10, 10, 0, 0, 0, DateTimeKind.Utc);
        db.Bookings.AddRange(
            new Booking { Id = 1, Status = "Completed", CreatedAt = start, UpdatedAt = start, CompletedAt = start, PlatformFee = 50, TotalAmount = 500, DepositAmount = 100 },
            new Booking { Id = 2, Status = "Pending", CreatedAt = start, UpdatedAt = start },
            new Booking { Id = 3, Status = "Completed", CreatedAt = start.AddDays(-1), UpdatedAt = start.AddDays(-1), CompletedAt = start.AddDays(-1), PlatformFee = 80, TotalAmount = 800 });
        await db.SaveChangesAsync();
        var repo = new AdminDashboardRepository(db);
        var result = JsonSerializer.SerializeToElement(await repo.GetStatsAsync(DateOnly.FromDateTime(start), DateOnly.FromDateTime(start), false, default));
        Assert.Equal(2, result.GetProperty("TotalBookings").GetInt32());
        Assert.Equal(1, result.GetProperty("PendingBookings").GetInt32());
        Assert.Equal(1, result.GetProperty("TotalCompletedBookings").GetInt32());
        Assert.Equal(50, result.GetProperty("TotalRevenue").GetDecimal());
        Assert.Equal(500, result.GetProperty("TotalBookingValue").GetDecimal());
        Assert.Equal(100, result.GetProperty("TotalDeposit").GetDecimal());
        var empty = JsonSerializer.SerializeToElement(await repo.GetStatsAsync(new DateOnly(2026, 10, 12), new DateOnly(2026, 10, 12), false, default));
        Assert.Equal(0, empty.GetProperty("TotalBookings").GetInt32());
        Assert.Equal(0, empty.GetProperty("TotalRevenue").GetDecimal());
    }

    [Fact]
    public async Task DashboardRejectsInvalidDateRangesBeforeQuerying()
    {
        var repo = new DashboardRepositoryFake();
        var service = new AdminDashboardService(repo);
        var day = new DateOnly(2026, 10, 1);
        Assert.Equal("DASHBOARD_DATE_RANGE_REQUIRED", (await Assert.ThrowsAsync<DashboardValidationException>(() => service.GetStatsAsync(day, null, false, default))).Code);
        Assert.Equal("DASHBOARD_DATE_RANGE_INVALID", (await Assert.ThrowsAsync<DashboardValidationException>(() => service.GetStatsAsync(day, day.AddDays(-1), false, default))).Code);
        Assert.Equal("DASHBOARD_DATE_RANGE_TOO_LARGE", (await Assert.ThrowsAsync<DashboardValidationException>(() => service.GetStatsAsync(day, day.AddDays(62), false, default))).Code);
        Assert.False(repo.Called);
        await service.GetStatsAsync(day, day.AddDays(61), false, default);
        Assert.True(repo.Called);
    }

    [Fact]
    public async Task NotificationRangeUsesVietnamDaysAndUtcExclusiveEnd()
    {
        var repo = new NotificationRepositoryFake();
        var service = CreateService(repo, false);
        await Assert.ThrowsAsync<NotificationLogDateException>(() => service.GetEmailsAsync(null, null, null, null, new DateTime(2026, 11, 2), new DateTime(2026, 11, 1), 1, 10, default));
        Assert.False(repo.Queried);
        await service.GetEmailsAsync(null, null, null, null, new DateTime(2026, 11, 1, 12, 0, 0), new DateTime(2026, 11, 2), 1, 10, default);
        Assert.Equal(new DateTime(2026, 10, 31, 17, 0, 0, DateTimeKind.Utc), repo.Start);
        Assert.Equal(new DateTime(2026, 11, 2, 17, 0, 0, DateTimeKind.Utc), repo.End);
    }

    [Fact]
    public async Task EmailContentRequiresPinBeforeRepositoryAccess()
    {
        var repo = new NotificationRepositoryFake();
        var service = CreateService(repo, true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.RevealEmailAsync(1, "wrong", default));
        Assert.False(repo.Queried);
        var normal = await service.GetEmailAsync(1, default);
        Assert.Null(normal!.ContentPreview);
        Assert.False(repo.IncludeContent);
        var revealed = await CreateService(repo, false).RevealEmailAsync(1, "123456", default);
        Assert.True(repo.IncludeContent);
        Assert.Equal("decrypted", revealed!.ContentPreview);
    }

    private static NotificationLogService CreateService(NotificationRepositoryFake repo, bool rejectPin)
    {
        var pin = DispatchProxy.Create<IPinService, PinProxy>();
        ((PinProxy)(object)pin).Reject = rejectPin;
        return new NotificationLogService(repo, pin, new EncryptionFake());
    }

    public class PinProxy : DispatchProxy
    {
        public bool Reject { get; set; }
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod?.Name != nameof(IPinService.VerifyCurrentUserPinAsync)) throw new NotSupportedException();
            return Reject ? Task.FromException(new InvalidOperationException("Invalid PIN")) : Task.CompletedTask;
        }
    }

    private sealed class EncryptionFake : IEncryptionService
    {
        public string? Encrypt(string? text) => text;
        public string? Decrypt(string? text) => "decrypted";
    }

    private sealed class DashboardRepositoryFake : IAdminDashboardRepository
    {
        public bool Called { get; private set; }
        public Task<DashboardStatsResponse> GetStatsAsync(DateOnly? fromDate, DateOnly? toDate, bool promotionAllTime, CancellationToken ct) { Called = true; return Task.FromResult(new DashboardStatsResponse()); }
    }

    private sealed class NotificationRepositoryFake : INotificationLogRepository
    {
        public bool Queried { get; private set; }
        public bool IncludeContent { get; private set; }
        public DateTime? Start { get; private set; }
        public DateTime? End { get; private set; }
        public Task<PagedResult<EmailLogListItemResponse>> GetEmailsAsync(string? keyword, string? status, string? emailType, long? emailAccountId, DateTime? start, DateTime? endExclusive, int page, int pageSize, CancellationToken ct)
        { Queried = true; Start = start; End = endExclusive; return Task.FromResult(new PagedResult<EmailLogListItemResponse>()); }
        public Task<EmailLogDetailResponse?> GetEmailAsync(long id, bool includeContent, CancellationToken ct)
        { Queried = true; IncludeContent = includeContent; return Task.FromResult<EmailLogDetailResponse?>(new EmailLogDetailResponse { EmailType = "Otp", ContentPreview = includeContent ? "encrypted" : null }); }
        public Task<PagedResult<InAppNotificationLogListItemResponse>> GetInAppAsync(string? keyword, string? type, string? channel, bool? isRead, DateTime? start, DateTime? endExclusive, int page, int pageSize, CancellationToken ct)
            => Task.FromResult(new PagedResult<InAppNotificationLogListItemResponse>());
    }
}
