using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class VerificationLogPayloadProtectorTests
{
    [Fact]
    public void EncryptedPayloadRoundTripsAndLegacyBsonRemainsReadable()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "test-key",
            ["ENCRYPTION_WRITE_GCM"] = "true"
        }).Build();
        var encryption = new AesEncryptionService(config);
        var stored = VerificationLogPayloadProtector.Store(new { NationalId = "012345", Name = "Nguyễn" }, encryption)!;
        Assert.DoesNotContain("012345", stored.ToString());
        using var json = JsonDocument.Parse(VerificationLogPayloadProtector.ReadJson(stored, encryption)!);
        Assert.Equal("012345", json.RootElement.GetProperty("NationalId").GetString());
        Assert.Equal("Nguyễn", json.RootElement.GetProperty("Name").GetString());

        config["ENCRYPTION_WRITE_GCM"] = "false";
        var legacy = new AesEncryptionService(config);
        var plaintext = VerificationLogPayloadProtector.Store(new { NationalId = "old" }, legacy);
        using var oldJson = JsonDocument.Parse(VerificationLogPayloadProtector.ReadJson(plaintext, encryption)!);
        Assert.Equal("old", oldJson.RootElement.GetProperty("NationalId").GetString());
    }
}
