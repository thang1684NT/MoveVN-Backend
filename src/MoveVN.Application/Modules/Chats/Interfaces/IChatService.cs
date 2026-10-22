using MoveVN.Application.Common.Models;
using MoveVN.Application.Modules.Chats.DTOs;

namespace MoveVN.Application.Modules.Chats.Interfaces;

public interface IChatService
{
    Task<PagedResult<ChatRoomResponse>> GetRoomsAsync(long userId, ChatRoomListRequest request, CancellationToken cancellationToken = default);
    Task<ChatRoomResponse> GetOrCreateRoomByBookingAsync(long bookingId, long userId, CancellationToken cancellationToken = default);
    Task<ChatRoomResponse> GetRoomByIdAsync(string roomId, long userId, CancellationToken cancellationToken = default);
    Task<bool> CanAccessRoomAsync(string roomId, long userId, CancellationToken cancellationToken = default);
    Task<PagedResult<ChatMessageResponse>> GetMessagesAsync(string roomId, long userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<ChatMessageResponse> SendMessageAsync(string roomId, long senderId, SendChatMessageRequest request, CancellationToken cancellationToken = default);
    Task<ChatRoomResponse> MarkRoomAsReadAsync(string roomId, long readerUserId, CancellationToken cancellationToken = default);
    Task<PagedResult<ChatMessageResponse>> SearchMessagesAsync(string roomId, long userId, string keyword, int page, int pageSize, CancellationToken ct = default);
    Task<PagedResult<ChatMessageResponse>> GetImagesAsync(string roomId, long userId, int page, int pageSize, CancellationToken ct = default);
    Task<ChatMessageResponse> GetMessageAsync(string roomId, long userId, string messageId, CancellationToken ct = default);
    Task<ChatMessageResponse> SendImagesAsync(string roomId, long userId, SendChatMessageRequest request, IReadOnlyList<ChatImageUpload> images, CancellationToken ct = default);
    Task<ChatImageFile> GetImageAsync(string roomId, long userId, string messageId, int index, CancellationToken ct = default);
}
