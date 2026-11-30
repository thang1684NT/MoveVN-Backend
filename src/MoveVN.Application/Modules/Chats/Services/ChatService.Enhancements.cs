using MoveVN.Application.Common.Errors;
using MoveVN.Application.Common.Exceptions;
using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Chats.DTOs;
using MoveVN.Domain.Documents;

namespace MoveVN.Application.Modules.Chats.Services;

public partial class ChatService
{
    public async Task<PagedResult<ChatMessageResponse>> SearchMessagesAsync(string roomId, long userId, string keyword, int page, int pageSize, CancellationToken ct = default)
    {
        var room = await GetAccessibleRoomAsync(roomId, userId, ct);
        keyword = (keyword ?? "").Trim();
        if (keyword.Length is < 1 or > 120) throw ChatMessageRules.Invalid("Từ khóa phải có từ 1 đến 120 ký tự.");
        return await QueryAsync(room, keyword, false, page, pageSize, ct);
    }

    public async Task<PagedResult<ChatMessageResponse>> GetImagesAsync(string roomId, long userId, int page, int pageSize, CancellationToken ct = default)
        => await QueryAsync(await GetAccessibleRoomAsync(roomId, userId, ct), null, true, page, pageSize, ct);

    private async Task<PagedResult<ChatMessageResponse>> QueryAsync(ChatRoomDocument room, string? keyword, bool imagesOnly, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 50);
        var result = await _chatRepository.QueryMessagesAsync(room.Id!, keyword, imagesOnly, page, pageSize, ct);
        var mapped = await MapMessagesAsync(room, result.Items, ct);
        return new() { Items = mapped.OrderByDescending(message => message.SentAt).ThenByDescending(message => message.Id).ToList(), TotalCount = result.Total, Page = page, PageSize = pageSize };
    }

    public async Task<ChatMessageResponse> GetMessageAsync(string roomId, long userId, string messageId, CancellationToken ct = default)
    {
        var room = await GetAccessibleRoomAsync(roomId, userId, ct);
        var message = await _chatRepository.GetMessageAsync(room.Id!, messageId, ct) ?? throw new AppException(ErrorCode.NOT_FOUND, ["Tin nhắn không còn khả dụng."]);
        return (await MapMessagesAsync(room, [message], ct)).Single();
    }

    private async Task ValidateReplyAsync(string roomId, string? replyTo, CancellationToken ct)
    {
        if (replyTo is null) return;
        if (!MongoDB.Bson.ObjectId.TryParse(replyTo, out _) || await _chatRepository.GetMessageAsync(roomId, replyTo, ct) is null)
            throw ChatMessageRules.Invalid("Tin nhắn được trả lời không thuộc cuộc trò chuyện này hoặc không còn khả dụng.");
    }

    private static List<ChatAttachmentResponse> MapAttachments(ChatMessageDocument message)
        => message.Attachments.Select((attachment, index) => new ChatAttachmentResponse
        {
            Url = $"/api/chats/rooms/{message.RoomId}/messages/{message.Id}/attachments/{index}",
            Name = attachment.Name, ContentType = attachment.Type, Size = attachment.Size,
            Width = attachment.Width, Height = attachment.Height
        }).ToList();

    public async Task<ChatMessageResponse> SendImagesAsync(string roomId, long userId, SendChatMessageRequest request, IReadOnlyList<ChatImageUpload> images, CancellationToken ct = default)
    {
        var room = await GetAccessibleRoomAsync(roomId, userId, ct);
        var key = ChatMessageRules.ClientKey(request.ClientMessageId);
        var previous = key is null ? null : await _chatRepository.GetMessageByClientIdAsync(room.Id!, userId.ToString(), key, ct);
        if (previous is not null) return await DispatchSavedMessageAsync(room, previous, userId, ct, publishRealtime: false);
        if (images.Count is < 1 or > ChatMessageRules.MaxImages) throw ChatMessageRules.Invalid("Mỗi tin nhắn được gửi từ 1 đến 4 ảnh.");
        var content = (request.Content ?? "").Trim();
        if (content.Length > MaxMessageLength) throw ChatMessageRules.Invalid("Nội dung tối đa 2.000 ký tự.");
        await ValidateReplyAsync(room.Id!, request.ReplyToId, ct);
        foreach (var image in images) ChatMessageRules.ValidateImage(image);
        if (_images is null) throw ChatMessageRules.Invalid("Kho ảnh chat chưa sẵn sàng.");
        var uploaded = new List<ChatImageStored>();
        var attachments = new List<MessageAttachmentDocument>();
        var saved = false;
        try
        {
            foreach (var image in images)
            {
                var stored = await _images.UploadAsync(image with { Name = ChatMessageRules.ImageName(image.Name) }, room.Id!, ct);
                uploaded.Add(stored);
                if (stored.Width is < 1 or > 12000 || stored.Height is < 1 or > 12000 || (long)stored.Width * stored.Height > 40_000_000 || stored.Size > ChatMessageRules.MaxImageBytes)
                    throw ChatMessageRules.Invalid("Ảnh không hợp lệ hoặc có kích thước quá lớn.");
                attachments.Add(new() { PublicId = stored.PublicId, Name = ChatMessageRules.ImageName(image.Name), Type = image.ContentType, Size = stored.Size, Width = stored.Width, Height = stored.Height });
            }
            return await SaveMessageAsync(room, userId, content, attachments, request.ReplyToId, key, () => saved = true, ct);
        }
        finally
        {
            if (!saved) foreach (var stored in uploaded)
            {
                try { await _images.DeleteAsync(stored.PublicId, CancellationToken.None); }
                catch (Exception error) { System.Diagnostics.Trace.TraceError("Chat upload cleanup failed for {0}: {1}", stored.PublicId, error.Message); }
            }
        }
    }

    public async Task<ChatImageFile> GetImageAsync(string roomId, long userId, string messageId, int index, CancellationToken ct = default)
    {
        var room = await GetAccessibleRoomAsync(roomId, userId, ct);
        var message = await _chatRepository.GetMessageAsync(room.Id!, messageId, ct) ?? throw new AppException(ErrorCode.NOT_FOUND);
        if (index < 0 || index >= message.Attachments.Count || _images is null) throw new AppException(ErrorCode.NOT_FOUND);
        var attachment = message.Attachments[index];
        if (attachment.PublicId is null) throw new AppException(ErrorCode.NOT_FOUND, ["Ảnh không còn khả dụng."]);
        return new(await _images.DownloadAsync(attachment.PublicId, ct), attachment.Type, attachment.Name);
    }
}
