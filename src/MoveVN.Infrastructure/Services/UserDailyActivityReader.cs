using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Driver;
using MoveVN.Application.Modules.Admin.DTOs;
using MoveVN.Application.Modules.Admin.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public sealed class UserDailyActivityReader(IServiceProvider services, ILogger<UserDailyActivityReader> logger)
    : IUserDailyActivityReader
{
    public async Task<UserDailyActivitySnapshot> ReadAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var mongo = services.GetService<MongoDbContext>();
        if (mongo is null) return new(false, null, []);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var coverage = await mongo.UserDailyActivityCoverage.Find(x => x.Id == "auth-v1")
                .FirstOrDefaultAsync(timeout.Token);
            if (coverage is null || !DateOnly.TryParseExact(coverage.FromDay, "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var coverageFrom))
                return new(false, null, []);

            var fromKey = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var toKey = to.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var filter = Builders<UserDailyActivityDocument>.Filter.Gte(x => x.Day, fromKey)
                & Builders<UserDailyActivityDocument>.Filter.Lte(x => x.Day, toKey);
            var facts = await mongo.UserDailyActivities.Find(filter)
                .ToListAsync(timeout.Token);
            var parsed = new List<UserDailyActivity>(facts.Count);
            foreach (UserDailyActivityDocument fact in facts)
            {
                if (DateOnly.TryParseExact(fact.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var day))
                    parsed.Add(new(fact.UserId, day));
            }
            return new(true, coverageFrom, parsed);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is MongoException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning(ex, "Daily account activity source unavailable");
            return new(false, null, []);
        }
    }
}
