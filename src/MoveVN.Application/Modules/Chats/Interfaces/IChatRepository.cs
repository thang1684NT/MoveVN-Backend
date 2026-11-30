using MoveVN.Domain.Documents;

namespace MoveVN.Application.Modules.Chats.Interfaces;

public interface IChatRepository
{
    Task<ChatRoomDocument?> GetRoomByIdAsync(string roomId, CancellationToken cancellationToken = default);
    Task<ChatRoomDocument?> GetRoomByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<ChatRoomDocument>> GetRoomsByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default);
    Task<List<ChatRoomDocument>> GetRoomsByUserIdAsync(long userId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<List<ChatRoomDocument>> GetAllRoomsByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<int> CountRoomsByUserIdAsync(long userId, CancellationToken cancellationToken = default);
    Task<ChatRoomDocument> GetOrCreateRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default);
    Task AddRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default);
    Task ReplaceRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default);
    Task<ChatRoomDocument> ApplyMessageActivityAsync(ChatMessageDocument message, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken = default);
    Task AddMessageAsync(ChatMessageDocument message, CancellationToken cancellationToken = default);
    Task<List<ChatMessageDocument>> GetMessagesAsync(string roomId, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<int> CountMessagesAsync(string roomId, CancellationToken cancellationToken = default);
    Task<ChatMessageDocument?> GetMessageAsync(string roomId, string messageId, CancellationToken cancellationToken = default);
    Task<List<ChatMessageDocument>> GetMessagesByIdsAsync(string roomId, IEnumerable<string> ids, CancellationToken cancellationToken = default);
    Task<ChatMessageDocument?> GetMessageByClientIdAsync(string roomId, string senderId, string clientId, CancellationToken cancellationToken = default);
    Task<(List<ChatMessageDocument> Items, int Total)> QueryMessagesAsync(string roomId, string? keyword, bool imagesOnly, int page, int pageSize, CancellationToken cancellationToken = default);
    Task MarkMessagesReadAsync(string roomId, long readerUserId, DateTime readThrough, CancellationToken cancellationToken = default);
    Task<ChatRoomDocument?> MarkRoomReadAsync(string roomId, long readerUserId, DateTime readThrough, CancellationToken cancellationToken = default);
}
