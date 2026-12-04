using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

public class AesEncryptionService : IEncryptionService
{
    private const string LegacyPrefix = "mvn1:";
    private const string GcmPrefix = "mvn2:";
    private static readonly byte[] GcmContext = Encoding.UTF8.GetBytes("MoveVN/field-encryption/v2");

    private readonly byte[] _key;
    private readonly byte[] _gcmKey;
    private readonly bool _writeGcm;
    private readonly string _cloudName;
    private readonly DocumentReferenceProtector _documentReferences;

    public AesEncryptionService(IConfiguration configuration)
    {
        var secret = configuration["ENCRYPTION_KEY"]
            ?? Environment.GetEnvironmentVariable("ENCRYPTION_KEY");
        if (string.IsNullOrWhiteSpace(secret))
        {
            throw new InvalidOperationException(
                "ENCRYPTION_KEY is not configured. Add it to the backend .env file before storing OCR data.");
        }

        _key = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        _gcmKey = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), GcmContext);
        _writeGcm = string.Equals(configuration["ENCRYPTION_WRITE_GCM"], "true", StringComparison.OrdinalIgnoreCase);
        _documentReferences = new DocumentReferenceProtector(configuration);
        _cloudName = configuration["CLOUDINARY_CLOUD_NAME"] ?? "";
    }

    public string? ProtectDocument(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value;

        // Existing ciphertext is authenticated and returned untouched. This keeps repeated
        // saves (and retried backfills) from re-wrapping values or downgrading them.
        if (value.StartsWith(GcmPrefix, StringComparison.Ordinal))
        {
            Decrypt(value);
            return value;
        }
        if (value.StartsWith("docgcm1:", StringComparison.Ordinal))
        {
            _documentReferences.Unprotect(value);
            return value;
        }
        if (value.StartsWith(LegacyPrefix, StringComparison.Ordinal))
        {
            Decrypt(value);
            return value;
        }

        // Cloudinary URLs and relative versioned paths are normalized so provider host,
        // account, delivery signature and pre-version transformation segment never reach storage.
        if (value.StartsWith(CloudinaryDocumentReference.Prefix, StringComparison.Ordinal)
            || value.StartsWith("http://res.cloudinary.com/", StringComparison.Ordinal)
            || value.StartsWith("https://res.cloudinary.com/", StringComparison.Ordinal)
            || Regex.IsMatch(value, @"^v\d+/"))
        {
            try
            {
                return Encrypt(CloudinaryDocumentReference.Parse(value, _cloudName).Encode());
            }
            catch (FormatException) when (!value.StartsWith(CloudinaryDocumentReference.Prefix, StringComparison.Ordinal))
            {
                // A non-Cloudinary or legacy URL is still sensitive and is encrypted verbatim.
            }
        }

        return Encrypt(value);
    }

    public string? Encrypt(string? plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return plainText;
        }

        if (plainText.StartsWith(GcmPrefix, StringComparison.Ordinal))
        {
            Decrypt(plainText); // Authenticate before treating a value as already encrypted.
            return plainText;
        }
        if (plainText.StartsWith("docgcm1:", StringComparison.Ordinal))
        {
            _documentReferences.Unprotect(plainText);
            return plainText;
        }
        if (plainText.StartsWith(LegacyPrefix, StringComparison.Ordinal))
        {
            // Preserve already encrypted legacy fields instead of wrapping them twice.
            Decrypt(plainText);
            return plainText;
        }

        if (!_writeGcm)
        {
            using var legacy = Aes.Create();
            legacy.Key = _key;
            legacy.Mode = CipherMode.CBC;
            legacy.Padding = PaddingMode.PKCS7;
            legacy.GenerateIV();
            using var encryptor = legacy.CreateEncryptor();
            var bytes = Encoding.UTF8.GetBytes(plainText);
            var cipher = encryptor.TransformFinalBlock(bytes, 0, bytes.Length);
            var result = new byte[legacy.IV.Length + cipher.Length];
            legacy.IV.CopyTo(result, 0);
            cipher.CopyTo(result, legacy.IV.Length);
            return LegacyPrefix + Convert.ToBase64String(result);
        }

        var nonce = RandomNumberGenerator.GetBytes(12);
        var plainBytes = Encoding.UTF8.GetBytes(plainText);
        var cipherBytes = new byte[plainBytes.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_gcmKey, tag.Length);
        aes.Encrypt(nonce, plainBytes, cipherBytes, tag, GcmContext);
        var payload = new byte[nonce.Length + tag.Length + cipherBytes.Length];
        nonce.CopyTo(payload, 0);
        tag.CopyTo(payload, nonce.Length);
        cipherBytes.CopyTo(payload, nonce.Length + tag.Length);
        return GcmPrefix + Convert.ToBase64String(payload);
    }

    public string? Decrypt(string? cipherTextBase64)
    {
        if (string.IsNullOrEmpty(cipherTextBase64))
        {
            return cipherTextBase64;
        }

        if (cipherTextBase64.StartsWith('"'))
        {
            try
            {
                var unwrapped = JsonSerializer.Deserialize<string>(cipherTextBase64);
                if (unwrapped is not null && (unwrapped.StartsWith(LegacyPrefix, StringComparison.Ordinal)
                    || unwrapped.StartsWith(GcmPrefix, StringComparison.Ordinal)
                    || unwrapped.StartsWith("docgcm1:", StringComparison.Ordinal)))
                    cipherTextBase64 = unwrapped;
            }
            catch (JsonException)
            {
                return cipherTextBase64;
            }
        }

        if (string.IsNullOrEmpty(cipherTextBase64))
        {
            return cipherTextBase64;
        }

        if (cipherTextBase64.StartsWith("docgcm1:", StringComparison.Ordinal))
            return _documentReferences.Unprotect(cipherTextBase64);

        if (cipherTextBase64.StartsWith(GcmPrefix, StringComparison.Ordinal))
        {
            var payload = Convert.FromBase64String(cipherTextBase64[GcmPrefix.Length..]);
            if (payload.Length < 28) throw new CryptographicException("Invalid encrypted field.");
            var plainBytes = new byte[payload.Length - 28];
            using var gcm = new AesGcm(_gcmKey, 16);
            gcm.Decrypt(payload.AsSpan(0, 12), payload.AsSpan(28), payload.AsSpan(12, 16), plainBytes, GcmContext);
            return Encoding.UTF8.GetString(plainBytes);
        }

        if (!cipherTextBase64.StartsWith(LegacyPrefix, StringComparison.Ordinal))
        {
            return cipherTextBase64;
        }

        try
        {
            var payload = Convert.FromBase64String(cipherTextBase64[LegacyPrefix.Length..]);
            if (payload.Length < 17)
            {
                throw new CryptographicException("Invalid legacy encrypted field.");
            }

            var iv = new byte[16];
            Buffer.BlockCopy(payload, 0, iv, 0, iv.Length);

            using var aes = Aes.Create();
            aes.Key = _key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;

            using var decryptor = aes.CreateDecryptor();
            var plainBytes = decryptor.TransformFinalBlock(payload, iv.Length, payload.Length - iv.Length);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new CryptographicException("Unable to decrypt legacy field.", ex);
        }
    }
}
