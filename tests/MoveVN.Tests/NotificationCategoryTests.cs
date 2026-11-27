using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public sealed class NotificationCategoryTests
{
    private sealed class Actor : ICurrentUserContext { public long? UserId => 10; }
    private static AppDbContext Database() => new(new DbContextOptionsBuilder<AppDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Theory]
    [InlineData("BookingReminder", "Thông báo", "booking")]
    [InlineData("ContractReminder", "Reminder", "booking")]
    [InlineData("Payment", "Thanh toán", "payment")]
    [InlineData("SupportSla", "Ticket", "support")]
    [InlineData("SupportTicket", "Ticket", "support")]
    [InlineData("ViolationReport", "Report", "dispute")]
    [InlineData("TrafficFine", "Phạt nguội", "dispute")]
    [InlineData("VehicleAvailability", "Có xe trống", "availability")]
    [InlineData("System", "Rút tiền thành công", "payment")]
    [InlineData("System", "Yêu cầu rút tiền bị từ chối", "payment")]
    [InlineData("Broadcast", "Booking payment support", "system")]
    [InlineData("CustomFutureType", "Bản tin", "system")]
    public void CategoryDependsOnTypeAndPreservesLegacyWithdrawalHeadings(string type, string title, string expected)
    {
        var notification = new Notification { Type = type, Title = title };
        Assert.Equal(expected, NotificationCategories.Resolve(notification));
        Assert.True(NotificationCategories.Matches(expected).Compile()(notification));
        Assert.Single(NotificationCategories.Values.Where(category => NotificationCategories.Matches(category).Compile()(notification)));
    }

    [Fact]
    public async Task CategoryIsAppliedBeforeCountingAndPagingAndDoesNotChangeUnreadBadge()
    {
        await using var db = Database();
        var now = DateTime.UtcNow;
        db.Notifications.AddRange(Enumerable.Range(1, 67).Select(id => new Notification
        {
            Id = id, UserId = 10, Type = "Booking", Title = "Booking updated", Channel = "InApp", CreatedAt = now
        }));
        db.Notifications.AddRange(
            new Notification { Id = 68, UserId = 10, Type = "Payment", Title = "Payment complete", Channel = "Both", CreatedAt = now },
            new Notification { Id = 69, UserId = 10, Type = "Payment", Title = "Payment updated", Channel = "InApp", IsRead = true, CreatedAt = now },
            new Notification { Id = 70, UserId = 20, Type = "Payment", Channel = "InApp", CreatedAt = now },
            new Notification { Id = 71, UserId = 10, Type = "Payment", Channel = "Email", CreatedAt = now },
            new Notification { Id = 72, UserId = 10, Type = "SupportTicket", Title = "Help", Channel = "InApp", CreatedAt = now });
        await db.SaveChangesAsync();
        var repository = new NotificationRepository(db);
        var service = new NotificationService(new Actor(), null!, repository, null!, null!, null!, null!, null!);

        var payments = await service.GetMineAsync(null, 1, 15, lang: "en", category: "payment");
        Assert.Equal(2, payments.TotalCount);
        Assert.Equal(new long[] { 69, 68 }, payments.Items.Select(x => x.Id));
        Assert.All(payments.Items, x => Assert.Equal("payment", x.Category));
        var unpaid = await service.GetMineAsync(true, 1, 15, lang: "vi", category: " PAYMENT ");
        Assert.Equal(68, Assert.Single(unpaid.Items).Id);
        Assert.Equal(1, unpaid.TotalCount);
        Assert.Equal(69, (await service.GetUnreadCountAsync()).UnreadCount);
        Assert.False((await db.Notifications.FindAsync(68L))!.IsRead);
        var bookingPage = await service.GetMineAsync(null, 2, 50, category: "booking");
        Assert.Equal(67, bookingPage.TotalCount);
        Assert.Equal(17, bookingPage.Items.Count);
        Assert.Equal(17, bookingPage.Items.First().Id);
        Assert.Equal(70, (await service.GetMineAsync(null, 1, 15)).TotalCount);
        Assert.Empty((await service.GetMineAsync(true, 1, 15, category: "availability")).Items);
        await Assert.ThrowsAsync<AppException>(() => service.GetMineAsync(null, 1, 15, category: "unsupported"));
    }

    [Theory]
    [InlineData("booking")]
    [InlineData("payment")]
    [InlineData("support")]
    [InlineData("dispute")]
    [InlineData("availability")]
    [InlineData("system")]
    public void FiltersTranslateToPostgresWithoutConnecting(string category)
    {
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=offline;Username=test;Password=test").Options);
        var sql = db.Notifications.Where(x => x.UserId == 10 && !x.IsRead)
            .Where(NotificationCategories.Matches(category)).OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip(15).Take(15).ToQueryString();
        Assert.Contains("CASE", sql);
        Assert.Contains("WHERE", sql);
        Assert.Contains("LIMIT", sql);
    }
}
