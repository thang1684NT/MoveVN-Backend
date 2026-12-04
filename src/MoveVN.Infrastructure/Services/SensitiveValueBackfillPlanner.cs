using System.Security.Cryptography;
using System.Text.Json;
using MoveVN.Application.Common.Interfaces;

namespace MoveVN.Infrastructure.Services;

// Produces a candidate only. A caller must compare-and-swap the original value in
// its database transaction; this class never writes or logs sensitive values.
public sealed class SensitiveValueBackfillPlanner(IEncryptionService encryption)
{
    public BackfillValueResult Prepare(string? original)
    {
        if (string.IsNullOrEmpty(original)) return new(BackfillValueStatus.Skipped, original);
        try
        {
            var marker = original;
            if (original.StartsWith('"'))
            {
                try { marker = JsonSerializer.Deserialize<string>(original) ?? original; }
                catch (JsonException) { /* It is an ordinary plaintext value. */ }
            }
            if (marker.StartsWith("mvn1:", StringComparison.Ordinal))
            {
                encryption.Decrypt(original);
                // CBC has no tag: successful decryption cannot authenticate the key.
                return new(BackfillValueStatus.UnverifiedLegacy, original);
            }
            if (marker.StartsWith("mvn2:", StringComparison.Ordinal)
                || marker.StartsWith("docgcm1:", StringComparison.Ordinal))
            {
                // A failed decode must never be treated as plaintext or overwritten.
                encryption.Decrypt(original);
                return new(BackfillValueStatus.Skipped, original);
            }

            if (System.Text.RegularExpressions.Regex.IsMatch(marker, @"^(mvn\d+|docgcm\d+):"))
                return new(BackfillValueStatus.Failed, null);
            var candidate = encryption.Encrypt(original);
            // A rollout with GCM writing disabled must not silently generate CBC.
            if (candidate is null || !candidate.StartsWith("mvn2:", StringComparison.Ordinal)
                || !string.Equals(original, encryption.Decrypt(candidate), StringComparison.Ordinal))
                return new(BackfillValueStatus.Failed, null);
            return new(BackfillValueStatus.Ready, candidate);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            return new(BackfillValueStatus.Failed, null);
        }
    }
}

public enum BackfillValueStatus { Ready, Skipped, UnverifiedLegacy, Failed }
public sealed record BackfillValueResult(BackfillValueStatus Status, string? Candidate);
