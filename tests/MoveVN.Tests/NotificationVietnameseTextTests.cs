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
    public void English_PresentsKnownLegacyAndModernTemplates()
    {
        var legacy = NotificationVietnameseText.Present("Booking", "Booking da duoc duyet",
            "BK-1 da duoc chu xe duyet. Vui long xac nhan tien coc.", "en");
        legacy.Should().Be(("Booking approved", "BK-1 has been approved by the car owner. Please confirm your deposit."));

        var modern = NotificationVietnameseText.Present("Booking", "Booking đã được duyệt",
            "BK-1 đã được chủ xe duyệt. Vui lòng xác nhận tiền cọc.", "en");
        modern.Should().Be(("Booking approved", "BK-1 has been approved by the car owner. Please confirm your deposit."));
    }

    [Fact]
    public void English_UnknownOrUnmatchedTemplate_ReturnsOriginalPairWithoutMixingLanguages()
    {
        NotificationVietnameseText.Present("Custom", "Booking da duoc duyet", "BK-1 da duoc chu xe duyet.", "en")
            .Should().Be(("Booking da duoc duyet", "BK-1 da duoc chu xe duyet."));

        const string reason = "Vui long chup ro hon.";
        NotificationVietnameseText.Present("DriverLicenseVerification", "GPLX can bo sung", reason, "en")
            .Should().Be(("GPLX can bo sung", reason));
    }

    [Fact]
    public void English_ChatKeepsOriginalTitleAndMessage()
    {
        NotificationVietnameseText.Present("Chat", "New message from Nguyen Van A", "Hi", "en")
            .Should().Be(("New message from Nguyen Van A", "Hi"));
    }

    [Theory]
    [InlineData("System", "Nạp tiền thành công", "Bạn đã nạp thành công 500000đ vào ví.", "Top-up successful", "You have successfully topped up 500000 VND into your wallet.")]
    [InlineData("DriverLicenseExpiry", "GPLX đã hết hạn", "GPLX của bạn đã hết hạn ngày 08/12/2026. Vui lòng cập nhật GPLX mới trước khi đặt xe cho loại xe tương ứng.", "Driver's license expired", "Your driver's license expired on 08/12/2026. Please update your license before booking the corresponding vehicle type.")]
    [InlineData("DriverLicenseExpiry", "GPLX sắp hết hạn", "GPLX của bạn có giá trị đến 08/01/2027. Vui lòng gia hạn và cập nhật GPLX để tiếp tục đặt xe sau ngày này.", "Driver's license expiring soon", "Your driver's license is valid until 08/01/2027. Please renew and update your license to continue booking after this date.")]
    [InlineData("Payment", "Thanh toán cọc thành công", "BK-1: Bạn đã thanh toán cọc thành công.", "Deposit payment successful", "BK-1: You have successfully paid the deposit.")]
    [InlineData("Contract", "Yêu cầu gia hạn được duyệt", "Chủ xe đã duyệt yêu cầu gia hạn 2 ngày. Hợp đồng phiên bản 3 đang chờ hai bên ký lại.", "Extension request approved", "The owner approved your request to extend by 2 days. Contract version 3 is now waiting for both parties to sign again.")]
    [InlineData("SupportTicket", "Ticket hỗ trợ đã cập nhật", "TK-1 chuyển sang Đang xử lý.", "Support ticket updated", "TK-1 moved to Đang xử lý.")]
    [InlineData("GPS", "GPS đã kết nối lại", "BK-1: Khách thuê đã bật lại chia sẻ vị trí.", "GPS reconnected", "BK-1: The customer has turned location sharing back on.")]
    [InlineData("Dispute", "Tranh chấp đang được xử lý", "Nhân viên đã bắt đầu điều tra tranh chấp.", "Dispute under investigation", "Staff have started investigating the dispute.")]
    [InlineData("TrafficFine", "Khách đã xác nhận trách nhiệm", "Hồ sơ tiếp tục chờ chứng từ thanh toán.", "Customer accepted responsibility", "The case is still awaiting payment documents.")]
    [InlineData("SupportSla", "Ticket hỗ trợ đã quá hạn", "TK-1 · Đợt 2: hạn 24 giờ lúc 09:00 12/11/2026 (giờ Việt Nam).", "Support ticket overdue", "TK-1 · Cycle 2: 24 giờ deadline at 09:00 12/11/2026 (Vietnam time).")]
    [InlineData("ReviewReply", "Có phản hồi mới cho đánh giá của bạn", "Nguyễn Văn A đã phản hồi đánh giá của bạn.", "New reply to your review", "Nguyễn Văn A has replied to your review.")]
    [InlineData("BookingReminder", "Sắp đến giờ nhận xe", "BK-1: Lịch nhận xe lúc 09:00 (giờ Việt Nam). Vui lòng phối hợp kiểm tra tình trạng và bàn giao xe đúng lịch.", "Pickup time approaching", "BK-1: Pickup is scheduled at 09:00 (Vietnam time). Please coordinate the vehicle inspection and handover on schedule.")]
    [InlineData("Booking", "Đã đăng ký chờ xe", "BK-1: Bạn sẽ được tự động bù giờ thuê bằng đúng số giờ trễ nếu chuyến trước trả muộn. Nếu tới giờ nhận xe mà xe vẫn chưa sẵn sàng, bạn có thể hủy miễn phí với hoàn 100% tiền cọc.", "Waiting registered", "BK-1: Your rental hours will be automatically compensated by the exact delay if the previous trip returns late. If the car is still not ready at your pickup time, you can cancel free of charge with a 100% deposit refund.")]
    public void English_PresentsNewlyCoveredTypes(string type, string title, string body, string enTitle, string enBody)
    {
        NotificationVietnameseText.Present(type, title, body, "en").Should().Be((enTitle, enBody));
    }

    [Fact]
    public void English_CatchAllTemplates_PreserveDynamicContent()
    {
        NotificationVietnameseText.Present("Dispute", "Cần bổ sung bằng chứng", "Vui lòng bổ sung ảnh thiệt hại xe.", "en")
            .Should().Be(("More evidence required", "Vui lòng bổ sung ảnh thiệt hại xe."));

        NotificationVietnameseText.Present("Booking", "Booking đã tự động bị hủy", "BK-9: Lý do hệ thống khác.", "en")
            .Should().Be(("Booking automatically cancelled", "BK-9: Lý do hệ thống khác."));
    }

    [Fact]
    public void English_LangOtherThanEn_KeepsVietnameseBehavior()
    {
        var text = NotificationVietnameseText.Present("Booking", "Booking da duoc duyet",
            "BK-1 da duoc chu xe duyet. Vui long xac nhan tien coc.", null);

        text.Should().Be(("Booking đã được duyệt", "BK-1 đã được chủ xe duyệt. Vui lòng xác nhận tiền cọc."));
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
