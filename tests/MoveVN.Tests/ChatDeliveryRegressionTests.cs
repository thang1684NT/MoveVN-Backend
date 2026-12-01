using FluentAssertions;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Domain.Documents;

namespace MoveVN.Tests;

public partial class ChatSendMessageTests
{
    [Fact]
    public async Task Concurrent_detached_room_reads_do_not_lose_unread_increments()
    {
        var fx = new Fixture();
        fx.ChatRepository.DetachedReads = true;
        fx.ChatRepository.WaitForReaders = 2;
        var initialUnread = fx.ChatRepository.Room!.UnreadCount["2"];
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await Task.WhenAll(fx.Service.SendMessageAsync("room-1", 1, Request("First"), timeout.Token),
            fx.Service.SendMessageAsync("room-1", 1, Request("Second"), timeout.Token));
        fx.ChatRepository.Messages.Should().HaveCount(2);
        fx.ChatRepository.Room.UnreadCount["2"].Should().Be(initialUnread + 2);
    }

    [Fact]
    public async Task Realtime_failure_does_not_fail_a_saved_message_or_block_recipient_notifications()
    {
        var fx = new Fixture();
        fx.Realtime.Fail = true;
        var response = await fx.Service.SendMessageAsync("room-1", 1, Request("Durable message"));
        response.Content.Should().Be("Durable message");
        fx.ChatRepository.Messages.Should().ContainSingle();
        fx.Notifications.Created.Select(item => item.UserId).Should().BeEquivalentTo([2L, 3L]);
    }

    [Fact]
    public async Task Retry_of_a_saved_message_repairs_notifications_without_inserting_or_incrementing_twice()
    {
        var fx = new Fixture();
        var request = new SendChatMessageRequest { Content = "Retry delivery", ClientMessageId = Guid.NewGuid().ToString() };
        fx.Notifications.Fail = true;
        var first = await fx.Service.SendMessageAsync("room-1", 1, request);
        var unread = fx.ChatRepository.Room!.UnreadCount["2"];
        fx.Notifications.Fail = false;
        var retry = await fx.Service.SendMessageAsync("room-1", 1, request);
        retry.Id.Should().Be(first.Id);
        fx.ChatRepository.Messages.Should().ContainSingle();
        fx.ChatRepository.Room.UnreadCount["2"].Should().Be(unread);
        fx.Notifications.Created.Should().HaveCount(2);
    }

    [Fact]
    public async Task Applying_older_message_activity_preserves_latest_preview_and_activity_time()
    {
        var fx = new Fixture();
        var newer = DateTime.UtcNow;
        fx.ChatRepository.Room!.LastMessage = new() { Text = "Newer", SenderId = "1", SentAt = newer };
        fx.ChatRepository.Room.UpdatedAt = newer;
        var room = await fx.ChatRepository.ApplyMessageActivityAsync(new ChatMessageDocument { RoomId = "room-1", SenderId = "1", Content = "Older", SentAt = newer.AddSeconds(-1) }, ["2"]);
        room.LastMessage!.Text.Should().Be("Newer");
        room.UpdatedAt.Should().Be(newer);
    }
}
