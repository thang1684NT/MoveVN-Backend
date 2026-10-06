using System.Globalization;
using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Domain.Documents;

namespace MoveVN.Infrastructure.Persistence.Mongo.Migrations;

public sealed class UserDailyActivityMigration : IMongoMigration
{
    public string Id => "202610060001_user_daily_activity";
    public string Description => "Backfill daily unique account activity from retained authentication logs.";

    public async Task UpAsync(MongoDbContext context, CancellationToken cancellationToken = default)
    {
        await context.UserDailyActivities.Indexes.CreateManyAsync([
            new CreateIndexModel<UserDailyActivityDocument>(Builders<UserDailyActivityDocument>.IndexKeys.Ascending(x => x.UserId).Ascending(x => x.Day), new CreateIndexOptions { Unique = true }),
            new CreateIndexModel<UserDailyActivityDocument>(Builders<UserDailyActivityDocument>.IndexKeys.Ascending(x => x.Day))
        ], cancellationToken: cancellationToken);

        var now = DateTime.UtcNow;
        var completeFrom = DateOnly.FromDateTime(now.AddHours(7)).AddDays(-89).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var pipeline = new[]
        {
            new BsonDocument("$match", new BsonDocument
            {
                { "Timestamp", new BsonDocument("$gte", now.AddDays(-90)) },
                { "Event", new BsonDocument("$in", new BsonArray(UserDailyActivityEvents.Names)) },
                { "UserId", new BsonDocument("$regex", "^[0-9]+$") }
            }),
            new BsonDocument("$project", new BsonDocument
            {
                { "UserId", 1 },
                { "Day", new BsonDocument("$dateToString", new BsonDocument
                    { { "format", "%Y-%m-%d" }, { "date", "$Timestamp" }, { "timezone", "+07:00" } }) }
            }),
            new BsonDocument("$group", new BsonDocument("_id", new BsonDocument
                { { "UserId", "$UserId" }, { "Day", "$Day" } }))
        };

        using var cursor = await context.UserActivityLogs.AggregateAsync<BsonDocument>(pipeline,
            new AggregateOptions { AllowDiskUse = true, BatchSize = 500 },
            cancellationToken: cancellationToken);
        var writes = new List<WriteModel<UserDailyActivityDocument>>(500);
        while (await cursor.MoveNextAsync(cancellationToken))
        {
            foreach (var row in cursor.Current)
            {
                var key = row["_id"].AsBsonDocument;
                if (!long.TryParse(key["UserId"].AsString, NumberStyles.None, CultureInfo.InvariantCulture, out var userId) || userId <= 0)
                    continue;

                var day = key["Day"].AsString;
                var filter = Builders<UserDailyActivityDocument>.Filter.Eq(x => x.UserId, userId)
                    & Builders<UserDailyActivityDocument>.Filter.Eq(x => x.Day, day);
                writes.Add(new UpdateOneModel<UserDailyActivityDocument>(filter,
                    Builders<UserDailyActivityDocument>.Update.Combine(
                        Builders<UserDailyActivityDocument>.Update.SetOnInsert(x => x.UserId, userId),
                        Builders<UserDailyActivityDocument>.Update.SetOnInsert(x => x.Day, day)))
                { IsUpsert = true });

                if (writes.Count < 500) continue;
                await context.UserDailyActivities.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken);
                writes.Clear();
            }
        }
        if (writes.Count > 0)
            await context.UserDailyActivities.BulkWriteAsync(writes, new BulkWriteOptions { IsOrdered = false }, cancellationToken);

        await context.UserDailyActivityCoverage.ReplaceOneAsync(x => x.Id == "auth-v1",
            new UserDailyActivityCoverageDocument { FromDay = completeFrom, CompletedAt = DateTime.UtcNow },
            new ReplaceOptions { IsUpsert = true }, cancellationToken);
    }
}
