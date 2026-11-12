using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Application.Modules.Notifications.DTOs;
using MoveVN.Application.Modules.Notifications.Services;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Persistence.Repositories;

namespace MoveVN.Tests;

public class NotificationVietnameseTextTests
{
    [Fact]
    public void LegacyRejection_AccentsSystemTextButPreservesTheEntireEnteredReason()
    {
        const string reason = "Anh bi mo; ten Nguyen Van A; $1 {0} {1}\nXin kiem tra lai: 43A-12345.";
        var text = NotificationVietnameseText.Present("Booking", "Booking da bi tu choi",
            "BK-2026-42 da bi chu xe tu choi. Ly do: " + reason);

        text.Title.Should().Be("Booking đã bị từ chối");
        text.Body.Should().Be("BK-2026-42 đã bị chủ xe từ chối. Lý do: " + reason);
        NotificationVietnameseText.Present("Booking", text.Title, text.Body).Should().Be(text);
    }

    [Theory]
    [InlineData("Broadcast", "GPLX can bo sung", "Vui long chup lai anh GPLX ro hon de tiep tuc xac minh.")]
    [InlineData("Custom", "Booking da duoc duyet", "BK-1 da duoc chu xe duyet.")]
    [InlineData("OwnerApplication", "Tin nhan cua nhan vien", "Ho so chu xe cua ban bi tu choi. Ly do: abc")]
    public void UserAuthoredOrUnknownMessages_AreNotGuessed(string type, string title, string body)
    {
        NotificationVietnameseText.Present(type, title, body).Should().Be((title, body));
    }

    [Fact]
    public void Verification_ReplacesLegacyHeadingWithoutChangingStaffReason()
    {
        const string reason = "Vui long chup ro hon. Ghi chu: Ho so chu xe bi tu choi.";
        var text = NotificationVietnameseText.Present("DriverLicenseVerification", "GPLX can bo sung", reason);

        text.Title.Should().Be("GPLX cần bổ sung");
        text.Body.Should().Be(reason);
    }

    [Fact]
    public void ContractReminder_PreservesEveryReferenceVersionAndScheduledTime()
    {
        var text = NotificationVietnameseText.Present("ContractReminder", "Hop dong chua duoc ky",
            "HD-{0} (phien ban 2.1): Hop dong tren booking BK-$1 chua duoc ky day du. Vui long ky truoc luc 09:30 22/10/2026.");

        text.Title.Should().Be("Hợp đồng chưa được ký");
        text.Body.Should().Be("HD-{0} (phiên bản 2.1): Hợp đồng trên booking BK-$1 chưa được ký đầy đủ. Vui lòng ký trước lúc 09:30 22/10/2026.");
    }

    [Fact]
    public void Chat_TranslatesOnlySystemPrefixAndKeepsNameAndMessage()
    {
        const string name = "Nguyen Van A · Đạt";
        const string message = "Toi se den luc 9h. Booking da duoc duyet $1 {0}";
        var text = NotificationVietnameseText.Present("Chat", "New message from " + name, message);

        text.Should().Be(("Tin nhắn mới từ " + name, message));
    }

    [Fact]
    public async Task ListAndMarkRead_ReturnAccentedLegacyTextWithoutRewritingStoredHistory()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options);
        await db.Database.EnsureCreatedAsync();
        db.Users.AddRange(new User { Id = 1, FullName = "Khách hàng", Email = "customer@example.invalid" },
            new User { Id = 2, FullName = "Người khác", Email = "other@example.invalid" });
        const string title = "CCCD da duoc xac thuc";
        const string body = "CCCD cua ban da duoc nhan vien xac thuc thanh cong.";
        const string metadata = "{\"verificationRequestId\":42,\"targetPath\":\"/account/verification/cccd\",\"action\":\"NationalIdVerified\"}";
        var sentAt = new DateTime(2026, 10, 20, 3, 0, 0, DateTimeKind.Utc);
        db.Notifications.AddRange(
            new Notification { Id = 1, UserId = 1, Type = "OwnerVerification", Title = title, Body = body,
                DataJson = metadata, Channel = "InApp", DeduplicationKey = "cccd:42:verified", SentAt = sentAt, CreatedAt = sentAt },
            new Notification { Id = 2, UserId = 1, Type = "Broadcast", Title = title, Body = body, Channel = "InApp" },
            new Notification { Id = 3, UserId = 2, Type = "OwnerVerification", Title = title, Body = body, Channel = "InApp" },
            new Notification { Id = 4, UserId = 1, Type = "OwnerVerification", Title = title, Body = body, Channel = "Email" });
        await db.SaveChangesAsync();
        var realtime = new Realtime();
        var service = new NotificationService(new CurrentUser(), null!, new NotificationRepository(db), realtime, null!, null!, null!, null!);

        var page = await service.GetMineAsync(true, 1, 20);
        page.TotalCount.Should().Be(2);
        var legacy = page.Items.Single(n => n.Id == 1);
        legacy.Title.Should().Be("CCCD đã được xác thực");
        legacy.Body.Should().Be("CCCD của bạn đã được nhân viên xác thực thành công.");
        legacy.DataJson.Should().Be(metadata);
        legacy.CreatedAt.Should().Be(sentAt);
        legacy.SentAt.Should().Be(sentAt);
        legacy.IsRead.Should().BeFalse();
        page.Items.Single(n => n.Id == 2).Title.Should().Be(title);
        page.Items.Single(n => n.Id == 2).Body.Should().Be(body);

        var read = await service.MarkAsReadAsync(1);
        read.Title.Should().Be(legacy.Title);
        read.Body.Should().Be(legacy.Body);
        read.DataJson.Should().Be(metadata);
        read.IsRead.Should().BeTrue();
        realtime.UnreadCount.Should().Be(1);
        var stored = await db.Notifications.AsNoTracking().SingleAsync(n => n.Id == 1);
        stored.Title.Should().Be(title);
        stored.Body.Should().Be(body);
        stored.DeduplicationKey.Should().Be("cccd:42:verified");
        (await service.GetMineAsync(true, 1, 20)).Items.Should().ContainSingle().Which.Id.Should().Be(2);
    }

    private sealed class CurrentUser : ICurrentUserContext { public long? UserId => 1; }

    private sealed class Realtime : INotificationRealtimeDispatcher
    {
        public int? UnreadCount { get; private set; }
        public Task SendCreatedAsync(long userId, NotificationResponse notification, int unreadCount, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
        public Task SendUnreadCountAsync(long userId, int unreadCount, CancellationToken cancellationToken = default)
        { UnreadCount = unreadCount; return Task.CompletedTask; }
    }
}
