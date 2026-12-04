using System.Text.Json;
using MongoDB.Bson;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

public static class VerificationLogPayloadProtector
{
    private const string Envelope = "_mvnEncryptedJson";

    public static BsonDocument? Store(object? value, IEncryptionService encryption)
    {
        if (value is null) return null;
        var json = JsonSerializer.Serialize(value);
        var stored = encryption.ProtectDocument(json);
        if (stored != json) return new BsonDocument(Envelope, stored);
        return BsonDocument.Parse(json);
    }

    public static string? ReadJson(BsonDocument? value, IEncryptionService encryption)
    {
        if (value is null) return null;
        if (value.ElementCount == 1 && value.TryGetValue(Envelope, out var encrypted) && encrypted.IsString)
            return encryption.Decrypt(encrypted.AsString);
        return value.ToJson();
    }

    // Free-text log fields may quote OCR output, so they follow the same write flag as documents.
    public static string? StoreField(string? value, IEncryptionService encryption)
        => encryption.ProtectDocument(value);

    public static string? ReadField(string? value, IEncryptionService encryption)
        => encryption.Decrypt(value);
}
