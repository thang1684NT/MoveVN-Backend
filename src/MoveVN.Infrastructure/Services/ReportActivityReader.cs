using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MongoDB.Driver;
using MoveVN.Application.Modules.Reporting.DTOs;
using MoveVN.Application.Modules.Reporting.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public sealed class ReportActivityReader(IServiceProvider services, ILogger<ReportActivityReader> logger) : IReportActivityReader
{
    public async Task<AccountActivityReport> ReadAsync(ReportPeriod p, CancellationToken ct = default)
    {
        var mongo = services.GetService<MongoDbContext>();
        if (mongo is null) return new(false, null, null, [], []);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            // No IP addresses, devices, session IDs or arbitrary properties leave the aggregation.
            var match = new BsonDocument { { "Timestamp", new BsonDocument { { "$gte", p.StartUtc }, { "$lt", p.EndUtc } } },
                { "UserId", new BsonDocument { { "$type", "string" }, { "$nin", new BsonArray { "", "0" } } } } };
            var bucket = new BsonDocument { { "$dateTrunc", new BsonDocument { { "date", "$Timestamp" }, { "unit", p.Granularity },
                { "timezone", "+07:00" }, { "startOfWeek", "monday" } } } };
            BsonDocument Group(string id) => new("$group", new BsonDocument { { "_id", id }, { "count", new BsonDocument("$sum", 1) } });
            var pipeline = new[] { new BsonDocument("$match", match), new BsonDocument("$facet", new BsonDocument {
                { "users", new BsonArray { Group("$UserId"), new BsonDocument("$count", "count") } },
                { "types", new BsonArray { Group("$Event"), new BsonDocument("$sort", new BsonDocument { { "count", -1 }, { "_id", 1 } }) } },
                { "trend", new BsonArray { new BsonDocument("$group", new BsonDocument { { "_id", bucket }, { "count", new BsonDocument("$sum", 1) },
                    { "users", new BsonDocument("$addToSet", "$UserId") } }) } }
            }) };
            using var cursor = await mongo.UserActivityLogs.AggregateAsync<BsonDocument>(pipeline,
                new AggregateOptions { MaxTime = TimeSpan.FromSeconds(6) }, timeout.Token);
            var result = await cursor.FirstOrDefaultAsync(timeout.Token);
            var types = result!["types"].AsBsonArray.Select(x => new ActivityEventCount(x["_id"].IsString ? x["_id"].AsString : "Unknown", x["count"].ToInt64())).ToList();
            var trends = result["trend"].AsBsonArray.ToDictionary(x => DateOnly.FromDateTime(x["_id"].ToUniversalTime().AddHours(7)),
                x => new AccountActivityPoint(DateOnly.FromDateTime(x["_id"].ToUniversalTime().AddHours(7)).ToString("yyyy-MM-dd"), x["count"].ToInt64(), x["users"].AsBsonArray.Count));
            var trend = Enumerable.Range(0, p.Days).Select(i => p.Bucket(p.FromDate.AddDays(i))).Distinct()
                .Select(date => trends.GetValueOrDefault(date, new(date.ToString("yyyy-MM-dd"), 0, 0))).ToList();
            var users = result["users"].AsBsonArray;
            return new(true, types.Sum(x => x.Count), users.Count == 0 ? 0 : users[0]["count"].ToInt32(), trend, types);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is MongoException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning(ex, "Account activity source unavailable for reporting");
            return new(false, null, null, [], []);
        }
    }
}
