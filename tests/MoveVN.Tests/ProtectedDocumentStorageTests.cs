using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using MoveVN.Domain.Entities;
using MoveVN.Infrastructure.Persistence;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class ProtectedDocumentStorageTests
{
    internal static IConfiguration Configuration(bool enabled = true) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "synthetic-local-test-only-key",
            ["ENCRYPTION_WRITE_GCM"] = enabled ? "true" : "false",
            ["CLOUDINARY_CLOUD_NAME"] = "test-cloud",
            ["CLOUDINARY_API_KEY"] = "synthetic",
            ["CLOUDINARY_API_SECRET"] = "synthetic"
        }).Build();

    [Theory]
    [InlineData("image/upload/v123/folder/front.jpg", "image", "upload", "folder/front", "jpg", null)]
    [InlineData("image/authenticated/s--abcdef--/c_limit,w_800/v123/folder/front.png", "image", "authenticated", "folder/front", "png", "c_limit,w_800")]
    [InlineData("raw/authenticated/v123/folder/file.pdf", "raw", "authenticated", "folder/file.pdf", null, null)]
    public void ParsesVersionFormatResourceAndDelivery(string path, string resource, string delivery, string id, string? format, string? transformation)
    {
        var parsed = CloudinaryDocumentReference.Parse("https://res.cloudinary.com/test-cloud/" + path, "test-cloud");
        Assert.Equal(resource, parsed.ResourceType); Assert.Equal(delivery, parsed.DeliveryType);
        Assert.Equal(id, parsed.PublicId); Assert.Equal(format, parsed.Format);
        Assert.Equal("123", parsed.Version); Assert.Equal(transformation, parsed.Transformation);
        Assert.DoesNotContain("test-cloud", parsed.Encode()); Assert.DoesNotContain("https", parsed.Encode());
        Assert.Equal(parsed, CloudinaryDocumentReference.Parse(parsed.Encode(), "test-cloud", id));
    }

    [Theory]
    [InlineData("https://res.cloudinary.com/wrong/image/upload/v123/a.jpg")]
    [InlineData("https://example.com/test-cloud/image/upload/v123/a.jpg")]
    [InlineData("/api/documents/verifications/1/front")]
    [InlineData("https://res.cloudinary.com/test-cloud/image/upload/c_limit,w_100/a.jpg")]
    [InlineData("https://res.cloudinary.com/test-cloud/image/upload/v123/a.jpg?token=secret")]
    public void RejectsAmbiguousOrUntrustedReferences(string value)
        => Assert.Throws<FormatException>(() => CloudinaryDocumentReference.Parse(value, "test-cloud"));

    [Fact]
    public void ReferenceEncryptionIsNormalizedAuthenticatedAndIdempotent()
    {
        var encryption = new AesEncryptionService(Configuration());
        var cipher = encryption.ProtectDocument("https://res.cloudinary.com/test-cloud/image/authenticated/v123/folder/front.jpg")!;
        Assert.StartsWith("mvn2:", cipher);
        var plain = encryption.Decrypt(cipher)!;
        Assert.DoesNotContain("res.cloudinary.com", plain); Assert.DoesNotContain("test-cloud", plain);
        Assert.Equal("v123/folder/front.jpg", CloudinaryDocumentReference.Parse(plain, "test-cloud").RelativePath);
        Assert.Equal(cipher, encryption.ProtectDocument(cipher));
        var bytes = Convert.FromBase64String(cipher[5..]); bytes[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => encryption.Decrypt("mvn2:" + Convert.ToBase64String(bytes)));
    }

    [Fact]
    public void SignedDeliveryUsesStoredMetadataAndNeverStoresSignature()
    {
        var service = new CloudinaryService(Configuration());
        var reference = new CloudinaryDocumentReference("image", "authenticated", "folder/front", "123", "png");
        var signed = service.BuildDocumentUrl(reference);
        Assert.Contains("/image/authenticated/s--", signed);
        Assert.EndsWith("/v123/folder/front.png", signed);
        Assert.DoesNotContain("s--", reference.Encode());
    }

    [Fact]
    public async Task RelationalWritesEncryptCopiesAndFinancialReadsReturnExactUnicode()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:"); await connection.OpenAsync();
        var configuration = Configuration(); var encryption = new AesEncryptionService(configuration);
        await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            encryption: encryption);
        await db.Database.EnsureCreatedAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys=OFF");
        var profile = new CustomerProfile { UserId = 123, NationalId = "012345678901", NationalIdHash = "unchanged-hash",
            NationalIdMasked = "********8901", VerifiedFullName = "Nguyễn Thị Ánh", Address = "Đà Nẵng",
            DateOfBirth = new DateOnly(1995, 2, 3), BankAccountNumber = "001234567890", BankAccountHolderName = "NGUYEN THI ANH" };
        db.CustomerProfiles.Add(profile);
        db.CustomerDriverLicenses.Add(new CustomerDriverLicense { UserId = 123, VehicleType = "Car", LicenseNumber = "0123456789",
            FrontImageUrl = "https://res.cloudinary.com/test-cloud/image/authenticated/v123/folder/front.jpg", FrontImagePublicId = "folder/front" });
        await db.SaveChangesAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT bank_account_number, date_of_birth FROM CustomerProfiles";
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync()); Assert.StartsWith("mvn2:", reader.GetString(0));
            Assert.Equal("1995-02-03", reader.GetString(1));
        }
        command.CommandText = "SELECT front_image_url, front_image_public_id FROM CustomerDriverLicenses";
        await using (var reader = await command.ExecuteReaderAsync())
        {
            Assert.True(await reader.ReadAsync()); Assert.StartsWith("mvn2:", reader.GetString(0)); Assert.StartsWith("mvn2:", reader.GetString(1));
            Assert.DoesNotContain("https", encryption.Decrypt(reader.GetString(0))!);
        }
        db.ChangeTracker.Clear();
        var read = await db.CustomerProfiles.SingleAsync();
        Assert.Equal(new DateOnly(1995, 2, 3), read.DateOfBirth); Assert.Equal("Nguyễn Thị Ánh", read.VerifiedFullName);
        Assert.Equal("001234567890", await db.CustomerProfiles.Select(x => x.BankAccountNumber).SingleAsync());
        Assert.Equal("unchanged-hash", read.NationalIdHash); Assert.Equal("********8901", read.NationalIdMasked);
    }

    [Fact]
    public void DocumentReferencesAreProtectedEvenWhenGcmWritersAreDisabled()
    {
        var encryption = new AesEncryptionService(Configuration(false));

        var cipher = encryption.ProtectDocument(
            "https://res.cloudinary.com/test-cloud/image/upload/s--signature--/c_limit,w_800/v123/folder/front.jpg")!;

        Assert.StartsWith("mvn1:", cipher);
        var plain = encryption.Decrypt(cipher)!;
        Assert.DoesNotContain("res.cloudinary.com", plain);
        Assert.DoesNotContain("signature", plain);
        var normalized = CloudinaryDocumentReference.Parse(plain, "test-cloud");
        Assert.Equal("v123/folder/front.jpg", normalized.RelativePath);
        // The display transformation is not a secret and is kept so the same asset renders
        // identically; only the provider host/account and delivery signature are removed.
        Assert.Equal("c_limit,w_800", normalized.Transformation);
        // Re-saving a loaded value must not wrap or downgrade it.
        Assert.Equal(cipher, encryption.ProtectDocument(cipher));
    }

    [Fact]
    public void DocumentReferenceCiphertextIsNeverWrappedInAnOrdinaryField()
    {
        var configuration = Configuration();
        var reference = new DocumentReferenceProtector(configuration).Protect("movevn/private/identity/1/front")!;
        var encryption = new AesEncryptionService(configuration);

        Assert.Equal(reference, encryption.ProtectDocument(reference));
        Assert.Equal("movevn/private/identity/1/front", encryption.Decrypt(reference));
    }

    [Fact]
    public void SharedAssetKeyIgnoresDisplayTransformationButKeepsDeliveryType()
    {
        var original = new CloudinaryDocumentReference("image", "upload", "movevn/private/vehicle/7/front", "123", "jpg");
        var transformed = original with { Transformation = "c_limit,w_800" };
        var authenticated = original with { DeliveryType = "authenticated" };

        Assert.Equal(original.Key, transformed.Key);
        Assert.NotEqual(original.Key, authenticated.Key);
    }

    [Fact]
    public void SensitiveStorePreservesExistingCiphertextAndJsonEnvelope()
    {
        var configuration = Configuration();
        var encryption = new AesEncryptionService(configuration);
        var existing = encryption.Encrypt("https://res.cloudinary.com/test-cloud/image/upload/v123/folder/front.jpg")!;
        var json = System.Text.Json.JsonSerializer.Serialize(existing);

        Assert.Equal(existing, SensitiveFieldMapping.Store(existing, encryption, json: false));
        Assert.Equal(json, SensitiveFieldMapping.Store(json, encryption, json: true));
        Assert.Equal("folder/front", encryption.Decrypt(
            SensitiveFieldMapping.Store("folder/front", encryption, json: false)));
    }

    [Fact]
    public void ReviewerPayloadKeepsOcrFieldsButRemovesStorageReferences()
    {
        var value = MoveVN.Application.Common.Security.DocumentResponseRedactor.Json(
            "{\"fullName\":\"Nguyễn Văn An\",\"filePublicId\":\"folder/front\",\"nested\":{\"url\":\"https://res.cloudinary.com/test-cloud/image/authenticated/s--signature--/v1/a.jpg\"}}");
        var result = System.Text.Json.Nodes.JsonNode.Parse(value!)!;
        Assert.Equal("Nguyễn Văn An", result["fullName"]!.GetValue<string>());
        Assert.Null(result["filePublicId"]);
        Assert.DoesNotContain("cloudinary", value!); Assert.DoesNotContain("signature", value!);
    }
}
