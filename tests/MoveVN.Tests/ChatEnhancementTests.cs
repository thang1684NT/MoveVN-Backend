using FluentAssertions;
using MongoDB.Bson;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Application.Modules.Chats.Interfaces;
using MoveVN.Application.Modules.Chats.Services;
using MoveVN.Domain.Documents;

namespace MoveVN.Tests;

public partial class ChatSendMessageTests
{
    private sealed class FakeImageStorage : IChatImageStorage
    {
        public List<string> Uploaded { get; } = [];
        public List<string> Deleted { get; } = [];
        public int FailAt { get; set; }
        public bool InvalidDimensions { get; set; }
        public int Downloads { get; private set; }
        public Task<ChatImageStored> UploadAsync(ChatImageUpload image, string roomId, CancellationToken ct)
        {
            if (Uploaded.Count + 1 == FailAt) throw new InvalidOperationException("Upload unavailable");
            var id = $"chat/{roomId}/{Uploaded.Count + 1}";
            Uploaded.Add(id);
            return Task.FromResult(new ChatImageStored(id, InvalidDimensions ? 13000 : 640, 480, image.Bytes.Length));
        }
        public Task<byte[]> DownloadAsync(string publicId, CancellationToken ct) { Downloads++; return Task.FromResult(Png().Bytes); }
        public Task DeleteAsync(string publicId, CancellationToken ct) { Deleted.Add(publicId); return Task.CompletedTask; }
    }
    private static ChatImageUpload Png() => new(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+a1WQAAAAASUVORK5CYII="), "photo.png", "image/png");
    private static ChatMessageDocument Historical(string content, string room = "room-1") => new()
    {
        Id = ObjectId.GenerateNewId().ToString(), RoomId = room, SenderId = "2", SenderRole = "Owner", Content = content, SentAt = DateTime.UtcNow.AddDays(-1)
    };

    [Fact]
    public async Task Reply_PreservesOriginalSenderAndContent_InHistoryAndRealtime()
    {
        var fx = new Fixture(); var original = Historical("Nhận xe tại sân bay");
        fx.ChatRepository.Messages.Add(original);
        var reply = await fx.Service.SendMessageAsync("room-1", 1, new() { Content = "Em đồng ý", ReplyToId = original.Id });
        reply.ReplyToId.Should().Be(original.Id);
        reply.ReplyTo!.Content.Should().Be(original.Content);
        reply.ReplyTo.SenderName.Should().Be("Owner Two");
        fx.ChatRepository.Messages.Last().ReplyTo.Should().Be(original.Id);
        fx.Realtime.Calls.Single().Payload.Message.ReplyTo!.Id.Should().Be(original.Id);
    }

    [Theory]
    [InlineData("another-room", false)]
    [InlineData("room-1", true)]
    public async Task Reply_RejectsCrossRoomOrDeletedTarget(string room, bool deleted)
    {
        var fx = new Fixture(); var original = Historical("Private", room); original.IsDeleted = deleted;
        fx.ChatRepository.Messages.Add(original);
        await fx.Service.Invoking(service => service.SendMessageAsync("room-1", 1, new() { Content = "Reply", ReplyToId = original.Id })).Should().ThrowAsync<AppException>();
        fx.ChatRepository.Messages.Should().HaveCount(1);
        fx.Realtime.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task Search_IsRoomScopedSearchesOldHistoryAndSupportsVietnamese()
    {
        var fx = new Fixture();
        fx.ChatRepository.Messages.AddRange([Historical("Nhận xe ở sân bay"), Historical("nhan xe vào buổi sáng"), Historical("Nhận xe bí mật", "another-room")]);
        var result = await fx.Service.SearchMessagesAsync("room-1", 1, "NHAN XE", 1, 1);
        result.TotalCount.Should().Be(2); result.Items.Should().HaveCount(1);
        result.Items.Should().OnlyContain(message => message.RoomId == "room-1");
        var next = await fx.Service.SearchMessagesAsync("room-1", 1, "NHAN XE", 2, 1);
        next.Items.Single().Id.Should().NotBe(result.Items.Single().Id);
    }

    [Fact]
    public void SearchPattern_TreatsRegexMetacharactersAsLiteralText()
    {
        var pattern = ChatMessageRules.SearchPattern(".* [a] (x)");
        System.Text.RegularExpressions.Regex.IsMatch(".* [a] (x)", pattern).Should().BeTrue();
        System.Text.RegularExpressions.Regex.IsMatch("anything a x", pattern).Should().BeFalse();
    }

    [Fact]
    public async Task SearchAndGallery_RejectNonParticipants()
    {
        var fx = new Fixture();
        await fx.Service.Invoking(service => service.SearchMessagesAsync("room-1", 99, "private", 1, 20)).Should().ThrowAsync<AppException>();
        await fx.Service.Invoking(service => service.GetImagesAsync("room-1", 99, 1, 20)).Should().ThrowAsync<AppException>();
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 99, Request(""), [Png()])).Should().ThrowAsync<AppException>();
        fx.Images.Uploaded.Should().BeEmpty();
    }

    [Fact]
    public async Task ImageOnlyMessage_PersistsAndUsesAuthenticatedAttachmentEndpoint()
    {
        var fx = new Fixture();
        var result = await fx.Service.SendImagesAsync("room-1", 1, Request(""), [Png(), Png()]);
        result.MessageType.Should().Be("image"); result.Content.Should().BeEmpty();
        result.Attachments.Should().HaveCount(2);
        result.Attachments.Should().OnlyContain(image => image.Url.StartsWith("/api/chats/rooms/room-1/messages/"));
        fx.ChatRepository.Room!.LastMessage!.Text.Should().Be("Đã gửi 2 ảnh");
        fx.Notifications.Created.Should().OnlyContain(notification => notification.Body.Contains("Đã gửi 2 ảnh"));
        fx.Realtime.Calls.Single().Payload.Message.Attachments.Should().HaveCount(2);
    }

    [Fact]
    public async Task Gallery_ReturnsOnlyImagesInThisRoomAndSkipsDeletedMessages()
    {
        var fx = new Fixture();
        await fx.Service.SendImagesAsync("room-1", 1, Request("Caption"), [Png()]);
        fx.ChatRepository.Messages.Add(Historical("text only"));
        var deleted = Historical("deleted image"); deleted.IsDeleted = true; deleted.Attachments.Add(new() { Type = "image/png" });
        fx.ChatRepository.Messages.Add(deleted);
        var result = await fx.Service.GetImagesAsync("room-1", 2, 1, 20);
        result.TotalCount.Should().Be(1); result.Items.Single().Content.Should().Be("Caption");
    }

    [Fact]
    public async Task ImageDownload_ChecksRoomOwnershipBeforeStorage()
    {
        var fx = new Fixture(); var result = await fx.Service.SendImagesAsync("room-1", 1, Request(""), [Png()]);
        await fx.Service.Invoking(service => service.GetImageAsync("room-1", 99, result.Id, 0)).Should().ThrowAsync<AppException>();
        fx.Images.Downloads.Should().Be(0);
        var file = await fx.Service.GetImageAsync("room-1", 2, result.Id, 0);
        file.ContentType.Should().Be("image/png"); file.Bytes.Should().NotBeEmpty();
        await fx.Service.Invoking(service => service.GetImageAsync("room-1", 2, result.Id, 5)).Should().ThrowAsync<AppException>();
    }

    [Fact]
    public async Task ImageValidation_RejectsSpoofedMimeOversizeAndTooManyImagesBeforeUploading()
    {
        var fx = new Fixture();
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 1, Request(""), [new("<svg>bad</svg>"u8.ToArray(), "fake.png", "image/png")])).Should().ThrowAsync<AppException>();
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 1, Request(""), [new(new byte[ChatMessageRules.MaxImageBytes + 1], "large.png", "image/png")])).Should().ThrowAsync<AppException>();
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 1, Request(""), Enumerable.Repeat(Png(), 5).ToList())).Should().ThrowAsync<AppException>();
        fx.Images.Uploaded.Should().BeEmpty(); fx.ChatRepository.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task PartialImageUploadFailure_DeletesAlreadyUploadedFiles()
    {
        var fx = new Fixture(); fx.Images.FailAt = 2;
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 1, Request(""), [Png(), Png()])).Should().ThrowAsync<InvalidOperationException>();
        fx.Images.Deleted.Should().Equal(fx.Images.Uploaded); fx.ChatRepository.Messages.Should().BeEmpty();
    }

    [Fact]
    public async Task PersistFailure_CleansUpImagesWithoutClearingTheRoomState()
    {
        var fx = new Fixture(); fx.ChatRepository.FailAdd = true;
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 1, Request(""), [Png()])).Should().ThrowAsync<InvalidOperationException>();
        fx.Images.Deleted.Should().Equal(fx.Images.Uploaded); fx.ChatRepository.ReplacedRoom.Should().BeNull();
    }

    [Fact]
    public async Task InvalidDecodedImageDimensions_CleanUpUploadedAsset()
    {
        var fx = new Fixture(); fx.Images.InvalidDimensions = true;
        await fx.Service.Invoking(service => service.SendImagesAsync("room-1", 1, Request(""), [Png()])).Should().ThrowAsync<AppException>();
        fx.Images.Deleted.Should().Equal(fx.Images.Uploaded);
    }

    [Fact]
    public async Task ImageRetry_WithSameClientKey_DoesNotUploadOrNotifyAgain()
    {
        var fx = new Fixture(); var request = Request(""); request.ClientMessageId = Guid.NewGuid().ToString();
        var first = await fx.Service.SendImagesAsync("room-1", 1, request, [Png()]);
        var second = await fx.Service.SendImagesAsync("room-1", 1, request, [Png()]);
        first.Id.Should().Be(second.Id); fx.Images.Uploaded.Should().HaveCount(1);
        fx.ChatRepository.Messages.Should().HaveCount(1); fx.Realtime.Calls.Should().HaveCount(1);
    }

    [Fact]
    public async Task TextRetry_PreservesOneMessageAndOneUnreadIncrement()
    {
        var fx = new Fixture(); var request = Request(); request.ClientMessageId = Guid.NewGuid().ToString();
        await fx.Service.SendMessageAsync("room-1", 1, request); await fx.Service.SendMessageAsync("room-1", 1, request);
        fx.ChatRepository.Messages.Should().HaveCount(1);
        fx.ChatRepository.Room!.UnreadCount["2"].Should().Be(3);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptySearch_ReturnsValidationError(string value)
    {
        var fx = new Fixture();
        await fx.Service.Invoking(service => service.SearchMessagesAsync("room-1", 1, value, 1, 20)).Should().ThrowAsync<AppException>();
    }

    [Fact]
    public void ImageName_RemovesPathAndControlCharacters()
        => ChatMessageRules.ImageName("C:\\private\\photo\n.png").Should().Be("photo.png");
}
