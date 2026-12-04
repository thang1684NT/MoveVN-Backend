using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using MoveVN.Infrastructure.Services;

namespace DocumentProtection;

public sealed class Journal
{
    private readonly string _directory;
    private readonly AesEncryptionService _encryption;
    public Journal(string directory, string backupKey)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
        _encryption = new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ENCRYPTION_KEY"] = backupKey, ["ENCRYPTION_WRITE_GCM"] = "true" }).Build());
    }
    public static string Hash(string input) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input)));
    public bool Exists(string key) => File.Exists(Path.Combine(_directory, key + ".sealed"));
    public IEnumerable<string> Keys(string prefix) => Directory.EnumerateFiles(_directory, prefix + "*.sealed")
        .Select(Path.GetFileNameWithoutExtension).Select(x => x!);
    public T Read<T>(string key) => JsonSerializer.Deserialize<T>(_encryption.Decrypt(File.ReadAllText(Path.Combine(_directory, key + ".sealed")))!)!;
    public void Write<T>(string key, T value)
    {
        var plain = JsonSerializer.Serialize(value);
        var cipher = _encryption.Encrypt(plain)!;
        if (_encryption.Decrypt(cipher) != plain) throw new CryptographicException("Backup verification failed.");
        var path = Path.Combine(_directory, key + ".sealed");
        var temp = path + ".tmp";
        using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough))
        {
            var bytes = Encoding.UTF8.GetBytes(cipher);
            file.Write(bytes); file.Flush(true);
        }
        File.Move(temp, path, true);
    }
    public FileStream Lock() => new(Path.Combine(_directory, "run.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
}

public sealed record StoredRecord(string Store, string Table, string Id, Dictionary<string, string?> Values)
{
    public string Key => "row-" + Journal.Hash(Store + "/" + Table + "/" + Id);
}
public sealed record RecordChange(StoredRecord Before, StoredRecord? After, string State);
public sealed record AssetChange(CloudinaryDocumentReference Source, CloudinaryDocumentReference? Target,
    string AssetId, string State, string? BytesHash = null);
public sealed record RunManifest(string Environment, string Fingerprint, bool InventoryComplete, bool BackupVerified, bool RestoreTested = false);
