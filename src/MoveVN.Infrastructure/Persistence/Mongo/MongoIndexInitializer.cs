using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Domain.Documents;

namespace MoveVN.Infrastructure.Persistence.Mongo;

public class MongoIndexInitializer
{
    private const string GpsCollectionName = "gps_points";

    private readonly MongoDbContext _context;

    public MongoIndexInitializer(MongoDbContext context)
    {
        _context = context;
    }

    public async Task CreateIndexesAsync(int gpsRetentionDays, CancellationToken cancellationToken = default)
    {
        await _context.PushTokens.Indexes.CreateManyAsync([
            new CreateIndexModel<PushTokenDocument>(Builders<PushTokenDocument>.IndexKeys.Ascending(x => x.UserId).Ascending(x => x.DeviceId)),
            new CreateIndexModel<PushTokenDocument>(Builders<PushTokenDocument>.IndexKeys.Ascending(x => x.FcmToken).Ascending(x => x.IsActive))
        ], cancellationToken);
        await _context.PushDeliveries.Indexes.CreateManyAsync([
            new CreateIndexModel<PushDeliveryDocument>(Builders<PushDeliveryDocument>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextAttemptAt).Ascending(x => x.LeaseUntil)),
            new CreateIndexModel<PushDeliveryDocument>(Builders<PushDeliveryDocument>.IndexKeys.Ascending(x => x.ExpiresAt), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero })
        ], cancellationToken);
        await DisableAuditTtlAsync(cancellationToken);
        await EnsureUniqueActiveBookingRoomIndexAsync(cancellationToken);
        await EnsureGpsPointsCollectionAsync(gpsRetentionDays, cancellationToken);

        await _context.ChatRooms.Indexes.CreateManyAsync([
            new CreateIndexModel<ChatRoomDocument>(Builders<ChatRoomDocument>.IndexKeys.Ascending("participants.userId"))
        ], cancellationToken);

        await _context.ChatMessages.Indexes.CreateManyAsync([
            new CreateIndexModel<ChatMessageDocument>(Builders<ChatMessageDocument>.IndexKeys.Ascending(x => x.RoomId).Ascending(x => x.SenderId).Ascending(x => x.ClientMessageId),
                new CreateIndexOptions<ChatMessageDocument> { Name = "chat_message_client_key", Unique = true, PartialFilterExpression = Builders<ChatMessageDocument>.Filter.Type(x => x.ClientMessageId, MongoDB.Bson.BsonType.String) }),
            new CreateIndexModel<ChatMessageDocument>(Builders<ChatMessageDocument>.IndexKeys.Ascending(x => x.RoomId).Descending(x => x.SentAt)),
            new CreateIndexModel<ChatMessageDocument>(Builders<ChatMessageDocument>.IndexKeys.Ascending(x => x.SentAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(180) })
        ], cancellationToken);

        await _context.NotificationQueue.Indexes.CreateManyAsync([
            new CreateIndexModel<NotificationQueueDocument>(Builders<NotificationQueueDocument>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.ScheduledAt)),
            new CreateIndexModel<NotificationQueueDocument>(Builders<NotificationQueueDocument>.IndexKeys.Ascending(x => x.SentAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(7) })
        ], cancellationToken);

        await _context.PushTokens.Indexes.CreateManyAsync([
            new CreateIndexModel<PushTokenDocument>(Builders<PushTokenDocument>.IndexKeys.Ascending(x => x.UserId).Ascending(x => x.DeviceId), new CreateIndexOptions { Unique = true }),
            new CreateIndexModel<PushTokenDocument>(Builders<PushTokenDocument>.IndexKeys.Ascending(x => x.LastUsedAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(90) })
        ], cancellationToken);

        await _context.PushDeliveries.Indexes.CreateManyAsync([
            new CreateIndexModel<PushDeliveryDocument>(Builders<PushDeliveryDocument>.IndexKeys.Ascending(x => x.Status).Ascending(x => x.NextAttemptAt)),
            new CreateIndexModel<PushDeliveryDocument>(Builders<PushDeliveryDocument>.IndexKeys.Ascending(x => x.ExpiresAt), new CreateIndexOptions { ExpireAfter = TimeSpan.Zero })
        ], cancellationToken);

        await _context.UserActivityLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<UserActivityLogDocument>(Builders<UserActivityLogDocument>.IndexKeys.Ascending(x => x.Timestamp), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(90) }),
            new CreateIndexModel<UserActivityLogDocument>(Builders<UserActivityLogDocument>.IndexKeys.Ascending(x => x.UserId).Ascending(x => x.SessionId).Descending(x => x.Timestamp))
        ], cancellationToken: cancellationToken);

        await _context.UserDailyActivities.Indexes.CreateManyAsync([
            new CreateIndexModel<UserDailyActivityDocument>(Builders<UserDailyActivityDocument>.IndexKeys.Ascending(x => x.UserId).Ascending(x => x.Day), new CreateIndexOptions { Unique = true }),
            new CreateIndexModel<UserDailyActivityDocument>(Builders<UserDailyActivityDocument>.IndexKeys.Ascending(x => x.Day))
        ], cancellationToken: cancellationToken);

        await _context.SearchLogs.Indexes.CreateOneAsync(
            new CreateIndexModel<SearchLogDocument>(Builders<SearchLogDocument>.IndexKeys.Ascending(x => x.Timestamp), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(30) }),
            cancellationToken: cancellationToken);

        await _context.PricingCalculationLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<PricingCalculationLogDocument>(Builders<PricingCalculationLogDocument>.IndexKeys.Ascending(x => x.VehicleId).Ascending(x => x.RentalDate)),
            new CreateIndexModel<PricingCalculationLogDocument>(Builders<PricingCalculationLogDocument>.IndexKeys.Ascending(x => x.QuoteId)),
            new CreateIndexModel<PricingCalculationLogDocument>(Builders<PricingCalculationLogDocument>.IndexKeys.Ascending(x => x.CreatedAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(7) })
        ], cancellationToken: cancellationToken);

        await _context.VehicleVerificationLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<VehicleVerificationLogDocument>(
                Builders<VehicleVerificationLogDocument>.IndexKeys.Ascending(x => x.VehicleId).Descending(x => x.CreatedAt)),
            new CreateIndexModel<VehicleVerificationLogDocument>(
                Builders<VehicleVerificationLogDocument>.IndexKeys.Ascending(x => x.VehicleDocumentId).Descending(x => x.CreatedAt))
        ], cancellationToken);

        await _context.DriverLicenseVerificationLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<DriverLicenseVerificationLogDocument>(
                Builders<DriverLicenseVerificationLogDocument>.IndexKeys.Ascending(x => x.UserId).Descending(x => x.CreatedAt)),
            new CreateIndexModel<DriverLicenseVerificationLogDocument>(
                Builders<DriverLicenseVerificationLogDocument>.IndexKeys.Ascending(x => x.VerificationRequestId).Descending(x => x.CreatedAt))
        ], cancellationToken);

        await _context.NationalIdVerificationLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<NationalIdVerificationLogDocument>(
                Builders<NationalIdVerificationLogDocument>.IndexKeys.Ascending(x => x.UserId).Descending(x => x.CreatedAt)),
            new CreateIndexModel<NationalIdVerificationLogDocument>(
                Builders<NationalIdVerificationLogDocument>.IndexKeys.Ascending(x => x.VerificationRequestId).Descending(x => x.CreatedAt))
        ], cancellationToken);

        await _context.PricingRules.Indexes.CreateOneAsync(
            new CreateIndexModel<PricingRuleDocument>(Builders<PricingRuleDocument>.IndexKeys.Ascending(x => x.RuleCode).Ascending(x => x.IsActive)),
            cancellationToken: cancellationToken);

        await _context.WeatherSnapshots.Indexes.CreateManyAsync([
            new CreateIndexModel<WeatherSnapshotDocument>(Builders<WeatherSnapshotDocument>.IndexKeys.Ascending(x => x.AreaId).Ascending(x => x.Date).Ascending(x => x.Hour)),
            new CreateIndexModel<WeatherSnapshotDocument>(Builders<WeatherSnapshotDocument>.IndexKeys.Ascending(x => x.CreatedAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(30) })
        ], cancellationToken);

        await _context.DemandSnapshots.Indexes.CreateManyAsync([
            new CreateIndexModel<DemandSnapshotDocument>(Builders<DemandSnapshotDocument>.IndexKeys.Ascending(x => x.AreaId).Ascending(x => x.VehicleType).Ascending(x => x.RentalDate)),
            new CreateIndexModel<DemandSnapshotDocument>(Builders<DemandSnapshotDocument>.IndexKeys.Ascending(x => x.CreatedAt), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(90) })
        ], cancellationToken);

        await _context.UserManagementAuditLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<UserManagementAuditLogDocument>(Builders<UserManagementAuditLogDocument>.IndexKeys.Ascending(x => x.TargetUserId).Descending(x => x.Timestamp)),
            new CreateIndexModel<UserManagementAuditLogDocument>(Builders<UserManagementAuditLogDocument>.IndexKeys.Ascending(x => x.ActorId).Descending(x => x.Timestamp)),
            new CreateIndexModel<UserManagementAuditLogDocument>(Builders<UserManagementAuditLogDocument>.IndexKeys.Descending(x => x.Timestamp).Descending(x => x.Id))
        ], cancellationToken);

        await _context.BroadcastNotificationLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<BroadcastNotificationLogDocument>(Builders<BroadcastNotificationLogDocument>.IndexKeys.Ascending(x => x.SenderId).Descending(x => x.Timestamp)),
            new CreateIndexModel<BroadcastNotificationLogDocument>(Builders<BroadcastNotificationLogDocument>.IndexKeys.Ascending(x => x.Timestamp), new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(365) })
        ], cancellationToken);

        await _context.AuditLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<AuditLogDocument>(Builders<AuditLogDocument>.IndexKeys.Ascending(x => x.EntityType).Ascending(x => x.EntityId).Descending(x => x.Timestamp)),
            new CreateIndexModel<AuditLogDocument>(Builders<AuditLogDocument>.IndexKeys.Ascending(x => x.ActorId).Descending(x => x.Timestamp)),
            new CreateIndexModel<AuditLogDocument>(Builders<AuditLogDocument>.IndexKeys.Descending(x => x.Timestamp).Descending(x => x.Id))
        ], cancellationToken);

        await _context.WithdrawalAuditLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<WithdrawalAuditLogDocument>(Builders<WithdrawalAuditLogDocument>.IndexKeys.Ascending(x => x.WithdrawalId).Descending(x => x.Timestamp)),
            new CreateIndexModel<WithdrawalAuditLogDocument>(Builders<WithdrawalAuditLogDocument>.IndexKeys.Ascending(x => x.ActorId).Descending(x => x.Timestamp)),
            new CreateIndexModel<WithdrawalAuditLogDocument>(Builders<WithdrawalAuditLogDocument>.IndexKeys.Descending(x => x.Timestamp).Descending(x => x.Id))
        ], cancellationToken);

        await _context.ContractAuditLogs.Indexes.CreateManyAsync([
            new CreateIndexModel<ContractAuditLogDocument>(Builders<ContractAuditLogDocument>.IndexKeys.Ascending(x => x.ContractId).Descending(x => x.Timestamp)),
            new CreateIndexModel<ContractAuditLogDocument>(Builders<ContractAuditLogDocument>.IndexKeys.Ascending(x => x.ActorId).Descending(x => x.Timestamp)),
            new CreateIndexModel<ContractAuditLogDocument>(Builders<ContractAuditLogDocument>.IndexKeys.Descending(x => x.Timestamp).Descending(x => x.Id))
        ], cancellationToken);
    }

    /// <summary>
    /// "gps_points" là time-series (timeField = Timestamp, metaField = Meta). TTL lấy từ
    /// cấu hình admin (mặc định 60 ngày). Nếu collection đã tồn tại dạng thường (tạo
    /// trước khi có time-series) thì fallback: TTL bằng index Timestamp.
    /// </summary>
    private async Task EnsureGpsPointsCollectionAsync(int retentionDays, CancellationToken cancellationToken)
    {
        var days = Math.Clamp(retentionDays, 1, 3650);
        var names = await _context.Database.ListCollectionNamesAsync(
            new ListCollectionNamesOptions { Filter = new BsonDocument("name", GpsCollectionName) }, cancellationToken);
        var exists = (await names.ToListAsync(cancellationToken)).Count > 0;

        if (!exists)
        {
            try
            {
                // Tạo time-series bằng lệnh create trực tiếp (TTL áp ngay từ lúc tạo).
                await _context.Database.RunCommandAsync(
                    new BsonDocumentCommand<BsonDocument>(new BsonDocument
                    {
                        { "create", GpsCollectionName },
                        { "timeseries", new BsonDocument
                            {
                                { "timeField", nameof(GpsPointDocument.Timestamp) },
                                { "metaField", nameof(GpsPointDocument.Meta) },
                                { "granularity", "seconds" },
                            }
                        },
                        { "expireAfterSeconds", (long)TimeSpan.FromDays(days).TotalSeconds },
                    }), cancellationToken: cancellationToken);
            }
            catch (MongoCommandException exception) when (exception.Code == 48)
            {
                // NamespaceExists: đã có collection thường.
            }
        }

        // Collection do phiên bản cũ tạo có thể còn TTL 90 ngày → áp lại theo cấu hình.
        await ApplyGpsRetentionAsync(days, cancellationToken);

        await _context.GpsPoints.Indexes.CreateOneAsync(
            new CreateIndexModel<GpsPointDocument>(
                Builders<GpsPointDocument>.IndexKeys.Ascending("Meta.BookingId").Ascending(point => point.Timestamp)),
            cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Áp TTL mới cho collection gps_points. Time-series đổi TTL bằng collMod (không xoá
    /// dữ liệu); collection thường thì drop + tạo lại TTL index. Chỉ chạy lệnh khi giá trị
    /// khác hiện tại nên gọi định kỳ không tốn tài nguyên.
    /// </summary>
    public async Task ApplyGpsRetentionAsync(int retentionDays, CancellationToken cancellationToken = default)
    {
        var days = Math.Clamp(retentionDays, 1, 3650);
        var expireAfterSeconds = (long)TimeSpan.FromDays(days).TotalSeconds;

        using var collectionsCursor = await _context.Database.ListCollectionsAsync(
            new ListCollectionsOptions { Filter = new BsonDocument("name", GpsCollectionName) }, cancellationToken);
        var collections = await collectionsCursor.ToListAsync(cancellationToken);
        var collection = collections.FirstOrDefault();
        if (collection is null)
        {
            return; // chưa có collection: lần khởi động sau sẽ tạo với TTL đúng
        }

        if (collection.TryGetValue("options", out var optionsValue)
            && optionsValue is BsonDocument options
            && options.TryGetValue("timeseries", out var timeSeriesOptions)
            && timeSeriesOptions is BsonDocument)
        {
            var currentSeconds = options.TryGetValue("expireAfterSeconds", out var current) ? current.ToInt64() : -1L;
            if (currentSeconds == expireAfterSeconds)
            {
                return;
            }

            await _context.Database.RunCommandAsync(
                new BsonDocumentCommand<BsonDocument>(new BsonDocument
                {
                    { "collMod", GpsCollectionName },
                    { "expireAfterSeconds", expireAfterSeconds },
                }), cancellationToken: cancellationToken);
            return;
        }

        using var indexesCursor = await _context.GpsPoints.Indexes.ListAsync(cancellationToken);
        var indexes = await indexesCursor.ToListAsync(cancellationToken);
        var ttlIndex = indexes.FirstOrDefault(index =>
            index.TryGetValue("expireAfterSeconds", out _)
            && index.TryGetValue("key", out var key)
            && key is BsonDocument keyDocument
            && keyDocument.Names.Any(name => name.Equals(nameof(GpsPointDocument.Timestamp), StringComparison.OrdinalIgnoreCase)));
        if (ttlIndex is not null)
        {
            if (ttlIndex["expireAfterSeconds"].ToInt64() == expireAfterSeconds)
            {
                return;
            }

            await _context.GpsPoints.Indexes.DropOneAsync(ttlIndex["name"].AsString, cancellationToken);
        }

        await _context.GpsPoints.Indexes.CreateOneAsync(
            new CreateIndexModel<GpsPointDocument>(
                Builders<GpsPointDocument>.IndexKeys.Ascending(point => point.Timestamp),
                new CreateIndexOptions { ExpireAfter = TimeSpan.FromDays(days) }),
            cancellationToken: cancellationToken);
    }

    private async Task DisableAuditTtlAsync(CancellationToken ct)
    {
        foreach (var name in new[] { "audit_logs", "user_management_audit_logs", "contract_audit_logs", "withdrawal_audit_logs" })
        {
            var collection = _context.Database.GetCollection<MongoDB.Bson.BsonDocument>(name);
            try
            {
                using var cursor = await collection.Indexes.ListAsync(ct);
                foreach (var index in await cursor.ToListAsync(ct))
                    if (index.Contains("expireAfterSeconds") && index["key"].AsBsonDocument.Names.Any(k => k.Equals("Timestamp", StringComparison.OrdinalIgnoreCase)))
                        try { await collection.Indexes.DropOneAsync(index["name"].AsString, ct); }
                        catch (MongoCommandException ex) when (ex.Code == 27) { }
            }
            catch (MongoCommandException ex) when (ex.Code == 26) { }
        }
    }

    private async Task EnsureUniqueActiveBookingRoomIndexAsync(CancellationToken cancellationToken)
    {
        var activeRooms = await _context.ChatRooms
            .Find(room => room.IsActive && room.BookingId != string.Empty)
            .ToListAsync(cancellationToken);

        foreach (var duplicateGroup in activeRooms
                     .GroupBy(room => room.BookingId, StringComparer.Ordinal)
                     .Where(group => group.Count() > 1))
        {
            var canonical = duplicateGroup
                .OrderByDescending(room => room.LastMessage?.SentAt ?? room.UpdatedAt)
                .ThenByDescending(room => room.UpdatedAt)
                .First();
            var duplicateIds = duplicateGroup
                .Where(room => room.Id != canonical.Id)
                .Select(room => room.Id)
                .Where(id => id is not null)
                .ToList();

            if (duplicateIds.Count == 0)
            {
                continue;
            }

            await _context.ChatMessages.UpdateManyAsync(
                Builders<ChatMessageDocument>.Filter.In(message => message.RoomId, duplicateIds!),
                Builders<ChatMessageDocument>.Update.Set(message => message.RoomId, canonical.Id!),
                cancellationToken: cancellationToken);
            await _context.ChatRooms.UpdateManyAsync(
                Builders<ChatRoomDocument>.Filter.In(room => room.Id, duplicateIds),
                Builders<ChatRoomDocument>.Update
                    .Set(room => room.IsActive, false)
                    .Set(room => room.UpdatedAt, DateTime.UtcNow),
                cancellationToken: cancellationToken);
        }

        using var indexes = await _context.ChatRooms.Indexes.ListAsync(cancellationToken);
        var existingIndexes = await indexes.ToListAsync(cancellationToken);
        foreach (var index in existingIndexes)
        {
            var indexName = index["name"].AsString;
            if (indexName is "_id_" or "ux_chat_rooms_active_booking")
            {
                continue;
            }

            var key = index["key"].AsBsonDocument;
            if (key.ElementCount == 1 && key.Contains(nameof(ChatRoomDocument.BookingId)))
            {
                await _context.ChatRooms.Indexes.DropOneAsync(indexName, cancellationToken);
            }
        }

        await _context.ChatRooms.Indexes.CreateOneAsync(
            new CreateIndexModel<ChatRoomDocument>(
                Builders<ChatRoomDocument>.IndexKeys.Ascending(room => room.BookingId),
                new CreateIndexOptions<ChatRoomDocument>
                {
                    Name = "ux_chat_rooms_active_booking",
                    Unique = true,
                    PartialFilterExpression = Builders<ChatRoomDocument>.Filter.And(
                        Builders<ChatRoomDocument>.Filter.Eq(room => room.IsActive, true),
                        Builders<ChatRoomDocument>.Filter.Gt(room => room.BookingId, string.Empty))
                }),
            cancellationToken: cancellationToken);
    }
}
