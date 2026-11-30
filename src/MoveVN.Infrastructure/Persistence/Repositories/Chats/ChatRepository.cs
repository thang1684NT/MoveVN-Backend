using MongoDB.Driver;
using MongoDB.Bson;
using MoveVN.Application.Modules.Chats.Interfaces;
using MoveVN.Application.Modules.Chats.Services;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Persistence.Repositories.Chats;

public class ChatRepository : IChatRepository
{
    private readonly MongoDbContext _context;
    private static readonly SortDefinition<ChatRoomDocument> CanonicalRoomSort =
        Builders<ChatRoomDocument>.Sort
            .Descending("LastMessage.SentAt")
            .Descending(room => room.UpdatedAt)
            .Descending(room => room.CreatedAt);

    public ChatRepository(MongoDbContext context)
    {
        _context = context;
    }

    public async Task<ChatRoomDocument?> GetRoomByIdAsync(string roomId, CancellationToken cancellationToken = default)
        => !ObjectId.TryParse(roomId, out _) ? null : await _context.ChatRooms
            .Find(room => room.Id == roomId && room.IsActive)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<ChatRoomDocument?> GetRoomByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.ChatRooms
            .Find(room => room.BookingId == bookingId.ToString() && room.IsActive)
            .Sort(CanonicalRoomSort)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<ChatRoomDocument>> GetRoomsByBookingIdAsync(long bookingId, CancellationToken cancellationToken = default)
        => await _context.ChatRooms
            .Find(room => room.BookingId == bookingId.ToString() && room.IsActive)
            .Sort(CanonicalRoomSort)
            .ToListAsync(cancellationToken);

    public async Task<List<ChatRoomDocument>> GetRoomsByUserIdAsync(long userId, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var filter = BuildUserRoomFilter(userId);
        return await _context.ChatRooms
            .Find(filter)
            .Sort(CanonicalRoomSort)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ChatRoomDocument>> GetAllRoomsByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        var filter = BuildUserRoomFilter(userId);
        return await _context.ChatRooms
            .Find(filter)
            .Sort(CanonicalRoomSort)
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountRoomsByUserIdAsync(long userId, CancellationToken cancellationToken = default)
    {
        var filter = BuildUserRoomFilter(userId);
        var bookingIds = await _context.ChatRooms
            .Find(filter)
            .Project(room => room.BookingId)
            .ToListAsync(cancellationToken);

        return bookingIds.Distinct(StringComparer.Ordinal).Count();
    }

    public async Task<ChatRoomDocument> GetOrCreateRoomAsync(
        ChatRoomDocument room,
        CancellationToken cancellationToken = default)
    {
        var filter = Builders<ChatRoomDocument>.Filter.And(
            Builders<ChatRoomDocument>.Filter.Eq(existing => existing.BookingId, room.BookingId),
            Builders<ChatRoomDocument>.Filter.Eq(existing => existing.IsActive, true));
        var update = Builders<ChatRoomDocument>.Update
            .SetOnInsert(existing => existing.BookingId, room.BookingId)
            .SetOnInsert(existing => existing.RoomType, room.RoomType)
            .SetOnInsert(existing => existing.Participants, room.Participants)
            .SetOnInsert(existing => existing.LastMessage, room.LastMessage)
            .SetOnInsert(existing => existing.UnreadCount, room.UnreadCount)
            .SetOnInsert(existing => existing.IsActive, true)
            .SetOnInsert(existing => existing.CreatedAt, room.CreatedAt)
            .SetOnInsert(existing => existing.UpdatedAt, room.UpdatedAt);

        return await _context.ChatRooms.FindOneAndUpdateAsync(
            filter,
            update,
            new FindOneAndUpdateOptions<ChatRoomDocument>
            {
                IsUpsert = true,
                ReturnDocument = ReturnDocument.After
            },
            cancellationToken);
    }

    public async Task AddRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default)
        => await _context.ChatRooms.InsertOneAsync(room, cancellationToken: cancellationToken);

    public async Task ReplaceRoomAsync(ChatRoomDocument room, CancellationToken cancellationToken = default)
        => await _context.ChatRooms.ReplaceOneAsync(
            existing => existing.Id == room.Id,
            room,
            cancellationToken: cancellationToken);

    public async Task<ChatRoomDocument> ApplyMessageActivityAsync(ChatMessageDocument message, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken = default)
    {
        var set = new BsonDocument();
        foreach (var id in recipientIds.Distinct())
        {
            if (!long.TryParse(id, out var userId) || userId <= 0) throw new ArgumentException("Invalid chat participant.");
            set[$"UnreadCount.{id}"] = new BsonDocument("$add", new BsonArray {
                new BsonDocument("$ifNull", new BsonArray { $"$UnreadCount.{id}", 0 }), 1 });
        }
        var preview = !string.IsNullOrEmpty(message.Content) ? message.Content : $"Đã gửi {message.Attachments.Count} ảnh";
        var latest = new BsonDocument { { "Text", preview }, { "SenderId", message.SenderId }, { "SentAt", new BsonDateTime(message.SentAt) } };
        set["LastMessage"] = new BsonDocument("$cond", new BsonArray {
            new BsonDocument("$lte", new BsonArray { new BsonDocument("$ifNull", new BsonArray { "$LastMessage.SentAt", new BsonDateTime(DateTime.MinValue) }), new BsonDateTime(message.SentAt) }),
            new BsonDocument("$literal", latest), "$LastMessage" });
        set["UpdatedAt"] = new BsonDocument("$max", new BsonArray { "$UpdatedAt", new BsonDateTime(message.SentAt) });
        var pipeline = PipelineDefinition<ChatRoomDocument, ChatRoomDocument>.Create([new BsonDocument("$set", set)]);
        return await _context.ChatRooms.FindOneAndUpdateAsync(
            Builders<ChatRoomDocument>.Filter.Eq(room => room.Id, message.RoomId), Builders<ChatRoomDocument>.Update.Pipeline(pipeline),
            new FindOneAndUpdateOptions<ChatRoomDocument> { ReturnDocument = ReturnDocument.After }, cancellationToken)
            ?? throw new InvalidOperationException("Chat room disappeared while saving message activity.");
    }

    public async Task AddMessageAsync(ChatMessageDocument message, CancellationToken cancellationToken = default)
        => await _context.ChatMessages.InsertOneAsync(message, cancellationToken: cancellationToken);

    public async Task<List<ChatMessageDocument>> GetMessagesAsync(string roomId, int page, int pageSize, CancellationToken cancellationToken = default)
        => await _context.ChatMessages
            .Find(message => message.RoomId == roomId && !message.IsDeleted)
            .SortByDescending(message => message.SentAt)
            .Skip((page - 1) * pageSize)
            .Limit(pageSize)
            .ToListAsync(cancellationToken);

    public async Task<int> CountMessagesAsync(string roomId, CancellationToken cancellationToken = default)
        => (int)await _context.ChatMessages.CountDocumentsAsync(
            message => message.RoomId == roomId && !message.IsDeleted,
            cancellationToken: cancellationToken);

    public async Task<ChatMessageDocument?> GetMessageAsync(string roomId, string messageId, CancellationToken cancellationToken = default)
        => !ObjectId.TryParse(messageId, out _) ? null : await _context.ChatMessages
            .Find(message => message.RoomId == roomId && message.Id == messageId && !message.IsDeleted).FirstOrDefaultAsync(cancellationToken);

    public async Task<List<ChatMessageDocument>> GetMessagesByIdsAsync(string roomId, IEnumerable<string> ids, CancellationToken cancellationToken = default)
    {
        var valid = ids.Where(id => ObjectId.TryParse(id, out _)).Distinct().ToList();
        if (valid.Count == 0) return [];
        return await _context.ChatMessages.Find(message => message.RoomId == roomId && valid.Contains(message.Id!) && !message.IsDeleted).ToListAsync(cancellationToken);
    }

    public async Task<ChatMessageDocument?> GetMessageByClientIdAsync(string roomId, string senderId, string clientId, CancellationToken cancellationToken = default)
        => await _context.ChatMessages.Find(message => message.RoomId == roomId && message.SenderId == senderId && message.ClientMessageId == clientId && !message.IsDeleted).FirstOrDefaultAsync(cancellationToken);

    public async Task<(List<ChatMessageDocument> Items, int Total)> QueryMessagesAsync(string roomId, string? keyword, bool imagesOnly, int page, int pageSize, CancellationToken cancellationToken = default)
    {
        var builder = Builders<ChatMessageDocument>.Filter;
        var filter = builder.And(builder.Eq(message => message.RoomId, roomId), builder.Eq(message => message.IsDeleted, false));
        if (imagesOnly) filter &= builder.ElemMatch(message => message.Attachments, attachment => attachment.Type == "image/jpeg" || attachment.Type == "image/png" || attachment.Type == "image/webp");
        if (keyword is not null)
        {
            var pattern = new BsonRegularExpression(ChatMessageRules.SearchPattern(keyword), "i");
            filter &= builder.Or(builder.Regex(message => message.Content, pattern), builder.ElemMatch(message => message.Attachments, Builders<MessageAttachmentDocument>.Filter.Regex(attachment => attachment.Name, pattern)));
        }
        var count = (int)await _context.ChatMessages.CountDocumentsAsync(filter, cancellationToken: cancellationToken);
        var items = await _context.ChatMessages.Find(filter).SortByDescending(message => message.SentAt).ThenByDescending(message => message.Id)
            .Skip((page - 1) * pageSize).Limit(pageSize).ToListAsync(cancellationToken);
        return (items, count);
    }

    public async Task<ChatRoomDocument?> MarkRoomReadAsync(string roomId, long readerUserId, DateTime readThrough, CancellationToken cancellationToken = default)
    {
        var builder = Builders<ChatRoomDocument>.Filter;
        var filter = builder.And(
            builder.Eq(room => room.Id, roomId),
            builder.Eq(room => room.IsActive, true),
            builder.Or(builder.Eq(room => room.LastMessage, null), builder.Lte("LastMessage.SentAt", readThrough)));
        var update = Builders<ChatRoomDocument>.Update.Set($"UnreadCount.{readerUserId}", 0);
        var updated = await _context.ChatRooms.FindOneAndUpdateAsync(filter, update,
            new FindOneAndUpdateOptions<ChatRoomDocument> { ReturnDocument = ReturnDocument.After }, cancellationToken);
        // A newer message was received after the read started: preserve its unread count.
        return updated ?? await GetRoomByIdAsync(roomId, cancellationToken);
    }

    public async Task MarkMessagesReadAsync(string roomId, long readerUserId, DateTime readThrough, CancellationToken cancellationToken = default)
    {
        var reader = readerUserId.ToString();
        var builder = Builders<ChatMessageDocument>.Filter;
        var filter = builder.And(
            builder.Eq(message => message.RoomId, roomId),
            builder.Ne(message => message.SenderId, reader),
            builder.Lte(message => message.SentAt, readThrough),
            builder.Eq(message => message.IsDeleted, false),
            builder.Not(builder.ElemMatch(message => message.ReadBy, receipt => receipt.UserId == reader)));

        var update = Builders<ChatMessageDocument>.Update
            .Set(message => message.IsRead, true)
            .Push(message => message.ReadBy, new MessageReadReceiptDocument
            {
                UserId = reader,
                ReadAt = DateTime.UtcNow
            });

        await _context.ChatMessages.UpdateManyAsync(filter, update, cancellationToken: cancellationToken);
    }

    private static FilterDefinition<ChatRoomDocument> BuildUserRoomFilter(long userId)
    {
        var builder = Builders<ChatRoomDocument>.Filter;
        return builder.And(
            builder.Eq(room => room.IsActive, true),
            builder.ElemMatch(room => room.Participants, participant => participant.UserId == userId.ToString()));
    }
}
