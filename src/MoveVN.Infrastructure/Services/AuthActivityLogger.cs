using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MoveVN.Application.Modules.Auth.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Domain.Enums;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public class AuthActivityLogger : IAuthActivityLogger
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<AuthActivityLogger> _logger;

    public AuthActivityLogger(IServiceProvider serviceProvider, ILogger<AuthActivityLogger> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public Task LogAsync(
        long? userId,
        string? email,
        AuthEventType eventType,
        string? ipAddress,
        string? userAgent,
        string? sessionId = null,
        object? metadata = null,
        CancellationToken cancellationToken = default)
    {
        var context = _serviceProvider.GetService<MongoDbContext>();
        if (context is null)
        {
            return Task.CompletedTask;
        }

        return LogCoreAsync(context, userId, email, eventType, ipAddress, userAgent, sessionId, metadata, cancellationToken);
    }

    private async Task LogCoreAsync(
        MongoDbContext context,
        long? userId,
        string? email,
        AuthEventType eventType,
        string? ipAddress,
        string? userAgent,
        string? sessionId,
        object? metadata,
        CancellationToken cancellationToken)
    {
        var timestamp = DateTime.UtcNow;
        try
        {
            await context.UserActivityLogs.InsertOneAsync(new UserActivityLogDocument
            {
                UserId = userId?.ToString(),
                SessionId = sessionId ?? string.Empty,
                Event = eventType.ToString(),
                IpAddress = ipAddress,
                DeviceType = userAgent,
                Properties = metadata is null
                    ? null
                    : BsonDocument.Parse(JsonSerializer.Serialize(metadata)),
                Timestamp = timestamp
            }, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to log auth activity: {Event}", eventType);
        }

        if (userId is not > 0 || !UserDailyActivityEvents.Includes(eventType)) return;

        try
        {
            var day = DateOnly.FromDateTime(timestamp.AddHours(7)).ToString("yyyy-MM-dd");
            var filter = MongoDB.Driver.Builders<UserDailyActivityDocument>.Filter.Eq(x => x.UserId, userId.Value)
                & MongoDB.Driver.Builders<UserDailyActivityDocument>.Filter.Eq(x => x.Day, day);
            await context.UserDailyActivities.UpdateOneAsync(filter,
                MongoDB.Driver.Builders<UserDailyActivityDocument>.Update.Combine(
                    MongoDB.Driver.Builders<UserDailyActivityDocument>.Update.SetOnInsert(x => x.UserId, userId.Value),
                    MongoDB.Driver.Builders<UserDailyActivityDocument>.Update.SetOnInsert(x => x.Day, day)),
                new MongoDB.Driver.UpdateOptions { IsUpsert = true }, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to record daily account activity for user {UserId}", userId);
        }
    }
}
