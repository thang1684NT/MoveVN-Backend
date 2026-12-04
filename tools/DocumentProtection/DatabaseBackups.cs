using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using MongoDB.Bson;
using MongoDB.Driver;
using Npgsql;

namespace DocumentProtection;

// Binary dump streams never pass through PowerShell text pipelines or plaintext files.
public static class DatabaseBackups
{
    public static async Task BackupAsync(Options options, CancellationToken ct)
    {
        await DumpAsync(PgProcess("pg_dump", options.Postgres, ["--format=custom", "--no-password"]), "postgres", options, ct);
        var mongo = Process("mongodump", ["--uri", options.Mongo, "--db", options.MongoDatabase, "--archive"]);
        await DumpAsync(mongo, "mongo", options, ct);
    }

    public static async Task VerifyAsync(Options options, CancellationToken ct)
    {
        foreach (var name in new[] { "postgres", "mongo" })
        {
            await using var file = File.OpenRead(Path.Combine(options.StateDirectory, name + ".archive"));
            await EncryptedArchive.DecryptAsync(file, Stream.Null, options.BackupKey, ct);
        }
    }

    public static async Task RestoreTestAsync(Options options, CancellationToken ct)
    {
        string Required(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } value ? value : throw new InvalidOperationException("Restore test target required.");
        if (Required("MIGRATION_RESTORE_ENVIRONMENT") != "isolated-test") throw new InvalidOperationException("An isolated test destination is required.");
        var pgTarget = Required("MIGRATION_RESTORE_POSTGRES");
        var mongoTarget = Required("MIGRATION_RESTORE_MONGO");
        var mongoDatabase = Required("MIGRATION_RESTORE_MONGO_DATABASE");
        var source = new NpgsqlConnectionStringBuilder(options.Postgres);
        var target = new NpgsqlConnectionStringBuilder(pgTarget);
        if (source.Host == target.Host && source.Port == target.Port && source.Database == target.Database)
            throw new InvalidOperationException("Restore must not target the source database.");
        var sourceMongo = new MongoUrl(options.Mongo); var destinationMongo = new MongoUrl(mongoTarget);
        if (sourceMongo.Servers.SequenceEqual(destinationMongo.Servers) && options.MongoDatabase == mongoDatabase)
            throw new InvalidOperationException("Restore must not target the source Mongo database.");
        await using (var connection = new NpgsqlConnection(pgTarget))
        {
            await connection.OpenAsync(ct);
            await using var command = new NpgsqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema NOT IN ('pg_catalog','information_schema')", connection);
            if (Convert.ToInt64(await command.ExecuteScalarAsync(ct)) != 0) throw new InvalidOperationException("Restore target must be empty.");
        }
        using (var names = await new MongoClient(mongoTarget).GetDatabase(mongoDatabase).ListCollectionNamesAsync(cancellationToken: ct))
            if ((await names.ToListAsync(ct)).Count > 0) throw new InvalidOperationException("Restore Mongo target must be empty.");
        await VerifyAsync(options, ct);
        await RestoreAsync(PgProcess("pg_restore", pgTarget, ["--dbname", target.Database!, "--no-owner", "--no-privileges", "--exit-on-error", "--no-password"]), "postgres", options, ct);
        await RestoreAsync(Process("mongorestore", ["--uri", mongoTarget, "--archive", "--stopOnError", "--nsFrom", options.MongoDatabase + ".*", "--nsTo", mongoDatabase + ".*"]), "mongo", options, ct);
    }

    private static ProcessStartInfo Process(string executable, string[] args)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var arg in args) start.ArgumentList.Add(arg);
        return start;
    }
    private static ProcessStartInfo PgProcess(string executable, string connectionString, string[] args)
    {
        var cs = new NpgsqlConnectionStringBuilder(connectionString);
        var start = Process(executable, args);
        start.Environment["PGHOST"] = cs.Host; start.Environment["PGPORT"] = cs.Port.ToString();
        start.Environment["PGDATABASE"] = cs.Database; start.Environment["PGUSER"] = cs.Username;
        start.Environment["PGPASSWORD"] = cs.Password; start.Environment["PGSSLMODE"] = cs.SslMode.ToString().ToLowerInvariant().Replace("verifyfull", "verify-full").Replace("verifyca", "verify-ca");
        return start;
    }
    private static async Task DumpAsync(ProcessStartInfo start, string name, Options options, CancellationToken ct)
    {
        var path = Path.Combine(options.StateDirectory, name + ".archive");
        if (File.Exists(path)) return;
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Cannot start backup utility.");
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
        try
        {
            process.StandardInput.Close();
            await using (var output = new FileStream(path + ".pending", FileMode.Create, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            {
                await EncryptedArchive.EncryptAsync(process.StandardOutput.BaseStream, output, options.BackupKey, ct);
                await errors; await process.WaitForExitAsync(ct);
                if (process.ExitCode != 0) throw new InvalidOperationException("Database backup utility failed.");
                output.Flush(true);
            }
            File.Move(path + ".pending", path);
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }
    private static async Task RestoreAsync(ProcessStartInfo start, string name, Options options, CancellationToken ct)
    {
        using var process = System.Diagnostics.Process.Start(start) ?? throw new InvalidOperationException("Cannot start restore utility.");
        var stdout = process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, ct);
        var stderr = process.StandardError.BaseStream.CopyToAsync(Stream.Null, ct);
        try
        {
            await using var archive = File.OpenRead(Path.Combine(options.StateDirectory, name + ".archive"));
            await EncryptedArchive.DecryptAsync(archive, process.StandardInput.BaseStream, options.BackupKey, ct);
            process.StandardInput.Close();
            await Task.WhenAll(stdout, stderr); await process.WaitForExitAsync(ct);
            if (process.ExitCode != 0) throw new InvalidOperationException("Isolated restore failed; inspect target without modifying source.");
        }
        finally { if (!process.HasExited) process.Kill(entireProcessTree: true); }
    }
}

public static class EncryptedArchive
{
    private const int ChunkSize = 1024 * 1024;
    private static byte[] Key(string secret) => HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), "MoveVN/full-backup/v1"u8.ToArray());
    public static async Task EncryptAsync(Stream input, Stream output, string secret, CancellationToken ct)
    {
        var identity = RandomNumberGenerator.GetBytes(16);
        await output.WriteAsync("MVNBKP1!"u8.ToArray(), ct); await output.WriteAsync(identity, ct);
        using var aes = new AesGcm(Key(secret), 16);
        var buffer = new byte[ChunkSize]; long index = 0;
        while (true)
        {
            var count = await input.ReadAsync(buffer, ct);
            var nonce = RandomNumberGenerator.GetBytes(12); var tag = new byte[16]; var cipher = new byte[count];
            var aad = new byte[28]; identity.CopyTo(aad, 0); BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(16), index++);
            BinaryPrimitives.WriteInt32BigEndian(aad.AsSpan(24), count);
            aes.Encrypt(nonce, buffer.AsSpan(0, count), cipher, tag, aad);
            await output.WriteAsync(aad.AsMemory(24, 4), ct); await output.WriteAsync(nonce, ct);
            await output.WriteAsync(tag, ct); await output.WriteAsync(cipher, ct);
            if (count == 0) break; // Authenticated end marker detects truncation.
        }
    }
    public static async Task DecryptAsync(Stream input, Stream output, string secret, CancellationToken ct)
    {
        var header = new byte[24]; await input.ReadExactlyAsync(header, ct);
        if (!header.AsSpan(0, 8).SequenceEqual("MVNBKP1!"u8)) throw new InvalidDataException("Invalid backup header.");
        using var aes = new AesGcm(Key(secret), 16); long index = 0;
        while (true)
        {
            var frame = new byte[32]; await input.ReadExactlyAsync(frame, ct);
            var count = BinaryPrimitives.ReadInt32BigEndian(frame.AsSpan(0, 4));
            if (count is < 0 or > ChunkSize) throw new InvalidDataException("Invalid backup frame.");
            var cipher = new byte[count]; await input.ReadExactlyAsync(cipher, ct); var plain = new byte[count];
            var aad = new byte[28]; header.AsSpan(8).CopyTo(aad); BinaryPrimitives.WriteInt64BigEndian(aad.AsSpan(16), index++);
            BinaryPrimitives.WriteInt32BigEndian(aad.AsSpan(24), count);
            aes.Decrypt(frame.AsSpan(4, 12), cipher, frame.AsSpan(16, 16), plain, aad);
            if (count == 0)
            {
                if (await input.ReadAsync(new byte[1], ct) != 0) throw new InvalidDataException("Trailing backup bytes.");
                break;
            }
            await output.WriteAsync(plain, ct);
        }
    }
}
