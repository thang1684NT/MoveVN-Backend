using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class AesEncryptionCompatibilityTests
{
    private static AesEncryptionService Create(string key = "test-secret", bool gcm = true) => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ENCRYPTION_KEY"] = key, ["ENCRYPTION_WRITE_GCM"] = gcm ? "true" : "false" }).Build());

    [Fact]
    public void DefaultWriterIsCompatibleWithLegacyReadersAndCanReadGcm()
    {
        var legacyWriter = new AesEncryptionService(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ENCRYPTION_KEY"] = "test-secret" }).Build());
        var ciphertext = legacyWriter.Encrypt("profile")!;
        Assert.StartsWith("mvn1:", ciphertext);
        Assert.Equal("profile", legacyWriter.Decrypt(ciphertext));
        var payload = Convert.FromBase64String(ciphertext[5..]);
        using var aes = Aes.Create();
        aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes("test-secret"));
        aes.IV = payload[..16];
        using var decryptor = aes.CreateDecryptor();
        Assert.Equal("profile", Encoding.UTF8.GetString(decryptor.TransformFinalBlock(payload, 16, payload.Length - 16)));
        Assert.Equal("profile", legacyWriter.Decrypt(Create().Encrypt("profile")));
    }

    [Fact]
    public void GcmRoundTripAndIdempotencePreserveValues()
    {
        var service = Create();
        Assert.Null(service.Encrypt(null));
        Assert.Equal("", service.Encrypt(""));
        Assert.Equal("plain", service.Decrypt("plain"));
        Assert.Equal("\"plain\"", service.Decrypt("\"plain\""));
        var first = service.Encrypt("thông tin giấy tờ")!;
        Assert.StartsWith("mvn2:", first);
        Assert.NotEqual(first, service.Encrypt("thông tin giấy tờ"));
        Assert.Equal(first, service.Encrypt(first));
        Assert.Equal("thông tin giấy tờ", service.Decrypt(first));
        Assert.Equal("thông tin giấy tờ", service.Decrypt(JsonSerializer.Serialize(first)));
    }

    [Fact]
    public void ReadsLegacyCiphertextAndWrappedJson()
    {
        const string secret = "test-secret";
        using var aes = Aes.Create();
        aes.Key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        aes.GenerateIV();
        using var encryptor = aes.CreateEncryptor();
        var bytes = Encoding.UTF8.GetBytes("legacy data");
        var cipher = encryptor.TransformFinalBlock(bytes, 0, bytes.Length);
        var legacy = "mvn1:" + Convert.ToBase64String(aes.IV.Concat(cipher).ToArray());
        var service = Create();
        Assert.Equal("legacy data", service.Decrypt(legacy));
        Assert.Equal("legacy data", service.Decrypt(JsonSerializer.Serialize(legacy)));
        Assert.Equal(legacy, service.Encrypt(legacy));
    }

    [Fact]
    public void ReadsDocumentReferenceCiphertextWithoutReencrypting()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["ENCRYPTION_KEY"] = "test-secret" }).Build();
        var stored = new DocumentReferenceProtector(configuration).Protect("folder/document")!;
        var service = Create();
        Assert.Equal("folder/document", service.Decrypt(stored));
        Assert.Equal("folder/document", service.Decrypt(JsonSerializer.Serialize(stored)));
        Assert.Equal(stored, service.Encrypt(stored));
        Assert.ThrowsAny<CryptographicException>(() => Create("other").Decrypt(stored));
    }

    [Fact]
    public void RejectsWrongKeyAndTamperedGcm()
    {
        var service = Create();
        var encrypted = service.Encrypt("private")!;
        var payload = Convert.FromBase64String(encrypted[5..]);
        payload[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt("mvn2:" + Convert.ToBase64String(payload)));
        Assert.ThrowsAny<CryptographicException>(() => Create("other").Decrypt(encrypted));
        Assert.ThrowsAny<CryptographicException>(() => service.Decrypt("mvn1:" + Convert.ToBase64String(new byte[16])));
    }
}
