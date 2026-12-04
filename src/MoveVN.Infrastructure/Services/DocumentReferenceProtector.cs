using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;

namespace MoveVN.Infrastructure.Services;

// A separate, versioned format keeps document references distinct from legacy CBC fields.
internal sealed class DocumentReferenceProtector
{
    private const string Prefix = "docgcm1:";
    private static readonly byte[] Context = Encoding.UTF8.GetBytes("MoveVN/document-reference/v1");
    private readonly IConfiguration _configuration;
    private readonly byte[] _key;

    public DocumentReferenceProtector(IConfiguration configuration)
    {
        _configuration = configuration;
        var secret = configuration["ENCRYPTION_KEY"] ?? Environment.GetEnvironmentVariable("ENCRYPTION_KEY");
        if (string.IsNullOrWhiteSpace(secret))
            throw new InvalidOperationException("ENCRYPTION_KEY is required to protect document references.");
        _key = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Context);
    }

    // Document references are always protected; ENCRYPTION_WRITE_GCM only selects the
    // ordinary field cipher format, never whether a document reference may be plaintext.
    public string? ProtectForWrite(string? value)
    {
        return Protect(value);
    }

    public string? Protect(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;
        if (value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            Unprotect(value); // Do not silently accept malformed or foreign ciphertext.
            return value;
        }

        if (value.StartsWith("mvn1:", StringComparison.Ordinal) || value.StartsWith("mvn2:", StringComparison.Ordinal))
        {
            new AesEncryptionService(_configuration).Decrypt(value);
            return value;
        }
        var plain = Encoding.UTF8.GetBytes(value);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, tag.Length);
        aes.Encrypt(nonce, plain, cipher, tag, Context);
        var payload = new byte[nonce.Length + tag.Length + cipher.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, nonce.Length);
        cipher.CopyTo(payload, nonce.Length + tag.Length);
        return Prefix + Convert.ToBase64String(payload);
    }

    public string Unprotect(string value)
    {
        if (!value.StartsWith(Prefix, StringComparison.Ordinal))
            throw new CryptographicException("Document reference is not encrypted.");
        var payload = Convert.FromBase64String(value[Prefix.Length..]);
        if (payload.Length < 28) throw new CryptographicException("Invalid document reference.");
        var plain = new byte[payload.Length - 28];
        using var aes = new AesGcm(_key, 16);
        aes.Decrypt(payload.AsSpan(0, 12), payload.AsSpan(28), payload.AsSpan(12, 16), plain, Context);
        return Encoding.UTF8.GetString(plain);
    }
}
