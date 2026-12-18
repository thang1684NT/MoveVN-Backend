using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using MoveVN.Application.Common.Interfaces;
using MoveVN.Domain.Entities;

namespace MoveVN.Infrastructure.Persistence;

public static class SensitiveFieldMapping
{
    // One allowlist is shared by the EF writer and the operational backfill.
    public static readonly IReadOnlyDictionary<Type, string[]> Fields = new Dictionary<Type, string[]>
    {
        [typeof(VerificationRequest)] = ["FrontImageUrl", "BackImageUrl", "SelfieUrl", "FrontImagePublicId", "BackImagePublicId", "ExternalResultJson", "DecisionReason", "RejectionReason", "RevocationReason"],
        [typeof(CustomerDriverLicense)] = ["FrontImageUrl", "FrontImagePublicId", "LicenseNumber"],
        [typeof(VehicleDocument)] = ["FileUrl", "FilePublicId", "OcrLicensePlate", "OcrEngineNumber", "OcrChassisNumber", "DecisionReason", "DeleteReason"],
        [typeof(CustomerProfile)] = ["NationalId", "VerifiedFullName", "Address", "BankAccountNumber", "BankAccountHolderName"],
        [typeof(Contract)] = ["DataSnapshotJson"],
        [typeof(OwnerApplication)] = ["BankAccountNumber", "BankAccountHolderName"],
        [typeof(OwnerProfile)] = ["BankAccountNumber", "BankAccountHolderName"],
        [typeof(WithdrawalRequest)] = ["BankAccountNumber", "BankAccountHolderName"]
    };

    public static void Configure(ModelBuilder builder, IEncryptionService encryption)
    {
        foreach (var (entity, fields) in Fields)
        foreach (var field in fields)
        {
            var json = field == "ExternalResultJson";
            var converter = new ValueConverter<string, string>(
                value => Store(value, encryption, json), value => encryption.Decrypt(value)!);
            builder.Entity(entity).Property(field).HasConversion(converter);
        }
    }

    public static string Store(string value, IEncryptionService encryption, bool json)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (json)
        {
            // A JSONB cell that already holds a quoted ciphertext must stay byte-identical;
            // wrapping it again would hide the value behind a second layer.
            if (IsJsonWrappedCiphertext(value)) return value;
            return JsonSerializer.Serialize(encryption.ProtectDocument(value)!);
        }
        return encryption.ProtectDocument(value)!;
    }

    private static bool IsJsonWrappedCiphertext(string value)
    {
        if (!value.StartsWith('"')) return false;
        try
        {
            var inner = JsonSerializer.Deserialize<string>(value);
            return inner is not null
                && (inner.StartsWith("mvn1:", StringComparison.Ordinal)
                    || inner.StartsWith("mvn2:", StringComparison.Ordinal)
                    || inner.StartsWith("docgcm1:", StringComparison.Ordinal));
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed class DocumentAssetMigration
{
    public string SourceKey { get; set; } = "";
    public string Reference { get; set; } = "";
    public string AssetId { get; set; } = "";
    public string State { get; set; } = "Prepared";
}
