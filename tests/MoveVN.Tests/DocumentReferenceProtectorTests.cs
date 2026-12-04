using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class DocumentReferenceProtectorTests
{
    [Fact]
    public void WriteAlwaysProtectsAndDoesNotChangeExistingCiphertext()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ENCRYPTION_KEY"] = "test-secret"
        }).Build();
        var legacyFlagOff = new DocumentReferenceProtector(configuration);
        var legacyCipher = legacyFlagOff.ProtectForWrite("private/id")!;
        Assert.StartsWith("docgcm1:", legacyCipher);
        Assert.Equal("private/id", legacyFlagOff.Unprotect(legacyCipher));
        Assert.Equal(legacyCipher, legacyFlagOff.ProtectForWrite(legacyCipher));

        configuration["ENCRYPTION_WRITE_GCM"] = "true";
        var enabled = new DocumentReferenceProtector(configuration);
        var stored = enabled.ProtectForWrite("private/id")!;
        Assert.StartsWith("docgcm1:", stored);
        Assert.Equal("private/id", enabled.Unprotect(stored));
        Assert.Equal(stored, enabled.ProtectForWrite(stored));
        Assert.Null(enabled.ProtectForWrite(null));
        Assert.Equal("", enabled.ProtectForWrite(""));
    }

    private static DocumentReferenceProtector Create(string key = "test-secret") => new(
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ENCRYPTION_KEY"] = key }).Build());

    [Fact]
    public void RoundTrip_UsesRandomNonce_AndAvoidsDoubleEncryption()
    {
        var protector = Create();
        const string reference = "movevn/private/identity/46/front";
        var first = protector.Protect(reference)!;
        var second = protector.Protect(reference)!;
        Assert.DoesNotContain(reference, first);
        Assert.NotEqual(first, second);
        Assert.Equal(reference, protector.Unprotect(first));
        Assert.Equal(first, protector.Protect(first));
    }

    [Fact]
    public void RejectsTamperingAndWrongKey()
    {
        var protector = Create();
        var encrypted = protector.Protect("private/id")!;
        var bytes = Convert.FromBase64String(encrypted[8..]);
        bytes[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => protector.Unprotect("docgcm1:" + Convert.ToBase64String(bytes)));
        Assert.ThrowsAny<CryptographicException>(() => Create("other-secret").Unprotect(encrypted));
        Assert.Throws<CryptographicException>(() => protector.Unprotect("private/id"));
    }

    [Fact]
    public void RequiresEncryptionKey()
    {
        Assert.Throws<InvalidOperationException>(() => Create(""));
    }
}
