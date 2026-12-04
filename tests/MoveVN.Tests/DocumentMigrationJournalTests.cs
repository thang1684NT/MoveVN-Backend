using DocumentProtection;
using MoveVN.Infrastructure.Services;

namespace MoveVN.Tests;

public class DocumentMigrationJournalTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "movevn-document-tests-" + Guid.NewGuid().ToString("N"));
    private const string BackupKey = "separate-synthetic-backup-key";
    private Options Options => new("dry-run", "synthetic-test", _directory, 10, "Host=localhost;Database=unused", "mongodb://localhost", "unused",
        ProtectedDocumentStorageTests.Configuration(), BackupKey);
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }

    [Fact]
    public void JournalRoundTripPreservesBsonAndUnicodeAndRejectsWrongKey()
    {
        var journal = new Journal(_directory, BackupKey);
        var row = new StoredRecord("mongo", "national_id_verification_logs", "{\"$oid\":\"64c000000000000000000001\"}",
            new() { ["Message"] = "\"Nguyễn Thị Ánh\"", ["Response"] = "{\"x\":null}" });
        journal.Write(row.Key, new RecordChange(row, null, "Inventoried"));
        Assert.DoesNotContain("Nguyễn", File.ReadAllText(Path.Combine(_directory, row.Key + ".sealed")));
        Assert.Equal(row.Values, journal.Read<RecordChange>(row.Key).Before.Values);
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => new Journal(_directory, "wrong-key").Read<RecordChange>(row.Key));
    }

    [Fact]
    public void BackfillPreservesUnmodifiedJsonBytesAndDoesNotDoubleEncrypt()
    {
        var runner = new MigrationRunner(Options);
        var encryption = new AesEncryptionService(Options.Configuration);
        const string snapshot = "{ \"name\": \"Nguyễn Văn An\", \"empty\": \"\", \"missing\": null }";
        var before = new StoredRecord("postgres", "Contracts", "1", new() { ["DataSnapshotJson"] = snapshot });
        var after = runner.Transform(before, true);
        Assert.Equal(snapshot, encryption.Decrypt(after.Values["DataSnapshotJson"]));
        Assert.Equal(after.Values, runner.Transform(after, true).Values);
    }

    [Fact]
    public void BackfillWillNotWriteBeforeReferencedAssetIsConfirmed()
    {
        var reference = CloudinaryDocumentReference.Parse("https://res.cloudinary.com/test-cloud/image/upload/v123/folder/front.jpg", "test-cloud");
        var journal = new Journal(_directory, BackupKey);
        journal.Write("asset-" + reference.Key, new AssetChange(reference, null, "test-asset-id", "Prepared"));
        var before = new StoredRecord("postgres", "CustomerDriverLicenses", "1", new()
        { ["FrontImageUrl"] = "https://res.cloudinary.com/test-cloud/image/upload/v123/folder/front.jpg", ["FrontImagePublicId"] = "folder/front" });
        Assert.Throws<InvalidOperationException>(() => new MigrationRunner(Options).Transform(before, true));
        var target = reference with { DeliveryType = "authenticated", Version = "456" };
        journal.Write("asset-" + reference.Key, new AssetChange(reference, target, "test-asset-id", "Complete"));
        var after = new MigrationRunner(Options).Transform(before, true);
        var encryption = new AesEncryptionService(Options.Configuration);
        Assert.Equal(target.Encode(), encryption.Decrypt(after.Values["FrontImageUrl"]));
        Assert.Equal("folder/front", encryption.Decrypt(after.Values["FrontImagePublicId"]));
    }

    [Fact]
    public void SharedAssetWithDifferentTransformationsUsesOneJournalEntry()
    {
        var first = CloudinaryDocumentReference.Parse(
            "https://res.cloudinary.com/test-cloud/image/upload/c_limit,w_800/v123/folder/front.jpg", "test-cloud");
        var second = CloudinaryDocumentReference.Parse(
            "https://res.cloudinary.com/test-cloud/image/upload/c_fill,w_400/v123/folder/front.jpg", "test-cloud");
        Assert.Equal(first.Key, second.Key);

        var source = first with { Transformation = null };
        var target = source with { DeliveryType = "authenticated", Version = "456" };
        new Journal(_directory, BackupKey).Write("asset-" + first.Key, new AssetChange(source, target, "test-asset-id", "Complete"));
        var encryption = new AesEncryptionService(Options.Configuration);

        foreach (var value in new[] { first.Encode(), second.Encode() })
        {
            var before = new StoredRecord("postgres", "VerificationRequests", "1", new() { ["FrontImageUrl"] = value });
            var after = new MigrationRunner(Options).Transform(before, true);
            var actual = CloudinaryDocumentReference.Parse(encryption.Decrypt(after.Values["FrontImageUrl"])!, "test-cloud");
            Assert.Equal("authenticated", actual.DeliveryType);
            Assert.Equal(target.PublicId, actual.PublicId);
            Assert.Equal(target.Version, actual.Version);
            // The asset identity is shared, but each row keeps its own display transformation.
            Assert.Equal(CloudinaryDocumentReference.Parse(value, "test-cloud").Transformation, actual.Transformation);
        }
    }

    [Fact]
    public void BackfillRefusesCorruptCiphertext()
    {
        var runner = new MigrationRunner(Options);
        Assert.ThrowsAny<Exception>(() => runner.Transform(new("postgres", "CustomerProfiles", "1",
            new() { ["Address"] = "mvn2:broken" }), true));
    }

    [Fact]
    public async Task FullBackupStreamDetectsTamperingTruncationAndPreservesBinaryData()
    {
        var bytes = System.Security.Cryptography.RandomNumberGenerator.GetBytes(2 * 1024 * 1024 + 37);
        using var encrypted = new MemoryStream();
        await EncryptedArchive.EncryptAsync(new MemoryStream(bytes), encrypted, BackupKey, default);
        using var plain = new MemoryStream();
        encrypted.Position = 0;
        await EncryptedArchive.DecryptAsync(encrypted, plain, BackupKey, default);
        Assert.Equal(bytes, plain.ToArray());
        var truncated = encrypted.ToArray()[..^32];
        await Assert.ThrowsAsync<EndOfStreamException>(() => EncryptedArchive.DecryptAsync(new MemoryStream(truncated), Stream.Null, BackupKey, default));
        var modified = encrypted.ToArray(); modified[60] ^= 1;
        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() => EncryptedArchive.DecryptAsync(new MemoryStream(modified), Stream.Null, BackupKey, default));
    }
}
