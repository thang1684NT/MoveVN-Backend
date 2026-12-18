using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using MongoDB.Bson;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Domain.Documents;
using MoveVN.Infrastructure.Persistence.Mongo;

namespace MoveVN.Infrastructure.Services;

public class DriverLicenseVerificationLogService : IDriverLicenseVerificationLogService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DriverLicenseVerificationLogService> _logger;

    public DriverLicenseVerificationLogService(IServiceProvider serviceProvider, ILogger<DriverLicenseVerificationLogService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    public async Task LogAsync(DriverLicenseVerificationLogEntry entry, CancellationToken cancellationToken = default)
    {
        var context = _serviceProvider.GetService<MongoDbContext>();
        if (context is null)
        {
            return;
        }

        try
        {
            var encryption = _serviceProvider.GetRequiredService<IEncryptionService>();
            await context.DriverLicenseVerificationLogs.InsertOneAsync(new DriverLicenseVerificationLogDocument
            {
                UserId = entry.UserId,
                VerificationRequestId = entry.VerificationRequestId,
                Provider = entry.Provider,
                Action = entry.Action,
                ActorUserId = entry.ActorUserId,
                DocumentType = entry.DocumentType,
                Request = VerificationLogPayloadProtector.Store(entry.Request, encryption),
                Response = VerificationLogPayloadProtector.Store(entry.Response, encryption),
                Recommendation = entry.Recommendation,
                Flags = entry.Flags,
                OcrConfidence = entry.OcrConfidence,
                Message = VerificationLogPayloadProtector.StoreField(entry.Message, encryption),
                ErrorMessage = VerificationLogPayloadProtector.StoreField(entry.ErrorMessage, encryption),
                FilePublicId = new DocumentReferenceProtector(_serviceProvider.GetRequiredService<IConfiguration>()).ProtectForWrite(entry.FilePublicId),
                FileDeletedAt = entry.FileDeletedAt,
                DeletionReason = VerificationLogPayloadProtector.StoreField(entry.DeletionReason, encryption),
                CreatedAt = DateTime.UtcNow
            }, cancellationToken: cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to log driver license verification result to MongoDB for user {UserId}", entry.UserId);
        }
    }

    private static BsonDocument? ToBson(object? value)
    {
        return value is null ? null : BsonDocument.Parse(JsonSerializer.Serialize(value));
    }
}
