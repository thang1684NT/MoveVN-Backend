using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Interfaces;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

internal static class VehicleSubmissionTestData
{
    public static AuditExecutionContext AuditContext(string role = "Owner", long userId = 20) => new(new HttpContextAccessor
    {
        HttpContext = new DefaultHttpContext
        {
            TraceIdentifier = "vehicle-update-test",
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()), new Claim(ClaimTypes.Role, role)
            ], "test"))
        }
    });

    public static void SeedRecipients(AppDbContext db)
    {
        db.Roles.AddRange(new Role { Id = 1, Name = "Admin" }, new Role { Id = 2, Name = "Staff" }, new Role { Id = 3, Name = "Owner" });
        db.Users.AddRange(
            new User { Id = 1, Email = "admin@test.invalid", FullName = "Admin", Status = "Active" },
            new User { Id = 2, Email = "staff@test.invalid", FullName = "Staff", Status = "Active" },
            new User { Id = 3, Email = "both@test.invalid", FullName = "Both roles", Status = "Active" },
            new User { Id = 4, Email = "suspended@test.invalid", Status = "Suspended" },
            new User { Id = 20, Email = "owner@test.invalid", FullName = "Vehicle owner", Status = "Active" });
        db.UserRoles.AddRange(
            new UserRole { UserId = 1, RoleId = 1 }, new UserRole { UserId = 2, RoleId = 2 },
            new UserRole { UserId = 3, RoleId = 1 }, new UserRole { UserId = 3, RoleId = 2 },
            new UserRole { UserId = 4, RoleId = 2 }, new UserRole { UserId = 20, RoleId = 3 });
        db.SaveChanges();
    }
}

internal sealed class VehicleSubmissionNotifications : INotificationService
{
    public List<CreateNotificationRequest> Sent { get; } = [];
    public Action? BeforeSend { get; set; }
    public Task<NotificationResponse> CreateAsync(CreateNotificationRequest request, CancellationToken cancellationToken = default)
    {
        BeforeSend?.Invoke();
        Sent.Add(request);
        return Task.FromResult(new NotificationResponse { Id = Sent.Count });
    }
    public Task<PagedResult<NotificationResponse>> GetMineAsync(bool? unreadOnly, int page, int pageSize, CancellationToken cancellationToken = default, string? lang = null, string? category = null) => throw new NotSupportedException();
    public Task<NotificationUnreadCountResponse> GetUnreadCountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<NotificationResponse> MarkAsReadAsync(long id, CancellationToken cancellationToken = default, string? lang = null) => throw new NotSupportedException();
    public Task<MarkAllNotificationsReadResponse> MarkAllAsReadAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<BroadcastNotificationResponse> BroadcastAsync(BroadcastNotificationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

internal sealed class VehicleSubmissionAudit(MoveVN.Application.Modules.AuditLogs.Interfaces.IAuditLogService inner, bool fail)
    : MoveVN.Application.Modules.AuditLogs.Interfaces.IAuditLogService
{
    public IDisposable? SuppressAutomaticCapture(string entityType, long entityId)
        => inner.SuppressAutomaticCapture(entityType, entityId);

    public async Task LogAsync(long? actorId, string actorRole, string action, string entityType, long? entityId,
        object? oldValue = null, object? newValue = null, string? ipAddress = null, CancellationToken ct = default)
    {
        await inner.LogAsync(actorId, actorRole, action, entityType, entityId, oldValue, newValue, ipAddress, ct);
        if (fail) throw new InvalidOperationException("Audit transaction failure");
    }
    public Task<(List<MoveVN.Domain.Documents.AuditLogDocument> Items, int TotalCount)> GetPagedAsync(
        string? entityType, string? action, DateTime? from, DateTime? to, int page, int pageSize, CancellationToken ct = default)
        => inner.GetPagedAsync(entityType, action, from, to, page, pageSize, ct);
}
