using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class VerificationLogFieldProtectionTests
{
    private static AesEncryptionService Encryption(bool enabled, string key = "test-secret") => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = key,
            ["ENCRYPTION_WRITE_GCM"] = enabled ? "true" : "false"
        }).Build());

    [Fact]
    public void MessageFieldsAreEncryptedAndRoundTripVietnamese()
    {
        var encryption = Encryption(true);
        const string message = "Ảnh CCCD số 012345678901 bị lóa, không đọc được ngày sinh.";

        var stored = VerificationLogPayloadProtector.StoreField(message, encryption);

        Assert.StartsWith("mvn2:", stored);
        Assert.DoesNotContain("012345678901", stored);
        Assert.Equal(message, VerificationLogPayloadProtector.ReadField(stored, encryption));
        // Already encrypted values must not be wrapped a second time.
        Assert.Equal(stored, VerificationLogPayloadProtector.StoreField(stored, encryption));
    }

    [Fact]
    public void NullAndEmptyFieldsStayNull()
    {
        var encryption = Encryption(true);
        Assert.Null(VerificationLogPayloadProtector.StoreField(null, encryption));
        Assert.Null(VerificationLogPayloadProtector.ReadField(null, encryption));
        Assert.Equal("", VerificationLogPayloadProtector.StoreField("", encryption));
    }

    [Fact]
    public void ExistingPlaintextLogFieldsAreProtectedOnWriteAndStillReadable()
    {
        var encryptedWriter = Encryption(true);
        // Values from older rows are plaintext; the next write encrypts them even when the
        // GCM rollout flag is off (the flag only selects the ordinary cipher format).
        var legacyPlaintext = VerificationLogPayloadProtector.StoreField("Không đọc được cà vẹt", Encryption(false));

        Assert.StartsWith("mvn1:", legacyPlaintext);
        Assert.Equal("Không đọc được cà vẹt", VerificationLogPayloadProtector.ReadField(legacyPlaintext, encryptedWriter));
    }

    [Fact]
    public void LegacyCiphertextLogFieldsRemainReadable()
    {
        // Legacy CBC rows were written by the always-encrypting field protector.
        var legacyCipher = Encryption(false).Encrypt("GPLX hết hạn");

        Assert.StartsWith("mvn1:", legacyCipher);
        Assert.Equal("GPLX hết hạn", VerificationLogPayloadProtector.ReadField(legacyCipher, Encryption(true)));
    }

    [Fact]
    public void FilePublicIdFieldUsesDocumentReferenceProtection()
    {
        const string publicId = "movevn/private/vehicles/7/registration";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "test-secret",
            ["ENCRYPTION_WRITE_GCM"] = "true"
        }).Build();

        var stored = new DocumentReferenceProtector(configuration).ProtectForWrite(publicId)!;

        Assert.StartsWith("docgcm1:", stored);
        Assert.DoesNotContain(publicId, stored);
        Assert.Equal(publicId, Encryption(true).Decrypt(stored));
        // Legacy plaintext references written before the rollout still read unchanged.
        Assert.Equal(publicId, Encryption(true).Decrypt(publicId));
    }

    [Fact]
    public void BackImageAndSelfieReferencesReadBothLegacyAndEncryptedValues()
    {
        var encryption = Encryption(true);
        var encryptedBackImage = encryption.Encrypt("movevn/private/identity/9/back")!;

        Assert.Equal("movevn/private/identity/9/back", encryption.Decrypt(encryptedBackImage));
        // No writer currently encrypts these columns, so plaintext keeps working.
        Assert.Equal("movevn/private/identity/9/selfie", encryption.Decrypt("movevn/private/identity/9/selfie"));
        Assert.Null(encryption.Decrypt(null));
    }
}
