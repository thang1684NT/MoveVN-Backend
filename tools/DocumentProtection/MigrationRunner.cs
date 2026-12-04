using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using MongoDB.Bson;
using MoveVN.Infrastructure.Services;
using Npgsql;

namespace DocumentProtection;

public sealed class MigrationRunner
{
    private readonly Options _options;
    private readonly Journal _journal;
    private readonly AesEncryptionService _encryption;
    private readonly SensitiveValueBackfillPlanner _planner;
    private readonly Dictionary<string, long> _counts = new();
    private string CloudName => _options.Configuration["CLOUDINARY_CLOUD_NAME"]!;
    public MigrationRunner(Options options)
    {
        _options = options; _journal = new(options.StateDirectory, options.BackupKey);
        _encryption = new(options.Configuration); _planner = new(_encryption);
    }
    private void Count(string key) => _counts[key] = _counts.GetValueOrDefault(key) + 1;
    private static string ByteHash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    public async Task RunAsync(CancellationToken ct)
    {
        using var stateLock = _journal.Lock();
        await using var stores = new RecordStores(_options);
        using var cloud = new CloudAssets(_options);
        var pg = new NpgsqlConnectionStringBuilder(_options.Postgres);
        var fingerprint = Journal.Hash(pg.Host + "/" + pg.Port + "/" + pg.Database + "/" + _options.Mongo + "/" + _options.MongoDatabase + "/" + CloudName);
        var manifest = _journal.Exists("manifest") ? _journal.Read<RunManifest>("manifest")
            : new(_options.Environment, fingerprint, false, false);
        if (manifest.Environment != _options.Environment || manifest.Fingerprint != fingerprint)
            throw new InvalidOperationException("Journal belongs to a different environment.");
        _journal.Write("manifest", manifest);
        await stores.OpenAsync(ct);
        if (_options.Mode == "backup") await DatabaseBackups.BackupAsync(_options, ct);
        if (_options.Mode is "inventory" or "dry-run" or "backup")
        {
            if (!manifest.InventoryComplete)
            {
                await foreach (var record in stores.ScanAsync(ct))
                {
                    ct.ThrowIfCancellationRequested();
                    Count(record.Store + ".records");
                    if (!_journal.Exists(record.Key)) _journal.Write(record.Key, new RecordChange(record, null, "Inventoried"));
                    try { InventoryRecord(record); }
                    catch (Exception e) when (e is not OperationCanceledException)
                    { Count("invalid.records"); _journal.Write("error-" + record.Key, e.GetType().Name); }
                }
                manifest = manifest with { InventoryComplete = true }; _journal.Write("manifest", manifest);
            }
            foreach (var key in _journal.Keys("asset-"))
            {
                var item = _journal.Read<AssetChange>(key);
                if (item.State == "Discovered")
                {
                    item = await cloud.InventoryAsync(item.Source, ct);
                    _journal.Write(key, item);
                }
                Count("assets." + item.State);
                if (_options.Mode == "backup" && item.State is "Public" or "Authenticated")
                {
                    var bytes = await cloud.DownloadAsync(item.Source, ct);
                    var hash = ByteHash(bytes);
                    _journal.Write("bytes-" + item.Source.Key, bytes);
                    _journal.Write(key, item with { BytesHash = hash });
                }
            }
            if (_options.Mode == "dry-run")
            {
                foreach (var key in _journal.Keys("row-"))
                {
                    try { Transform(_journal.Read<RecordChange>(key).Before, false); Count("rows.plannable"); }
                    catch { Count("rows.blocked"); }
                }
            }
            var identities = _journal.Keys("asset-").Select(k => _journal.Read<AssetChange>(k)).Where(a => a.AssetId.Length > 0)
                .GroupBy(a => a.AssetId + "/" + a.Source.Version).ToArray();
            _counts["assets.uniqueVerifiedIdentities"] = identities.Length;
            _counts["assets.sharedReferences"] = identities.Count(g => g.Count() > 1);
        }
        else if (_options.Mode == "restore-check")
        {
            if (!manifest.InventoryComplete) throw new InvalidOperationException("Inventory incomplete.");
            await DatabaseBackups.VerifyAsync(_options, ct);
            foreach (var key in _journal.Keys("row-"))
            {
                var row = _journal.Read<RecordChange>(key);
                if (row.Before.Key != key) throw new InvalidDataException("Backup identity mismatch.");
                Count("backup.recordsReadable");
            }
            foreach (var key in _journal.Keys("asset-"))
            {
                var asset = _journal.Read<AssetChange>(key);
                if (asset.State is "Missing" or "AmbiguousVersion") { Count("backup.assetExceptions"); continue; }
                if (asset.BytesHash is null || ByteHash(_journal.Read<byte[]>("bytes-" + asset.Source.Key)) != asset.BytesHash)
                    throw new InvalidDataException("Asset backup missing/corrupt.");
                Count("backup.assetsReadable");
            }
            // This validates exact decryptability; a separate isolated DB restore drill is still required operationally.
            _journal.Write("manifest", manifest with { BackupVerified = true });
        }
        else if (_options.Mode == "restore-test")
        {
            if (!manifest.BackupVerified) throw new InvalidOperationException("Run restore-check first.");
            await DatabaseBackups.RestoreTestAsync(_options, ct);
            _journal.Write("manifest", manifest with { RestoreTested = true });
            Count("backup.isolatedRestoreCompleted");
        }
        else if (_options.Mode is "apply" or "resume")
        {
            RequireBackup(manifest);
            var processed = 0;
            foreach (var key in _journal.Keys("asset-").OrderBy(x => x))
            {
                var item = _journal.Read<AssetChange>(key);
                if (item.State == "Complete") continue;
                if (item.State is "Missing" or "AmbiguousVersion") { Count("assets.blocked"); continue; }
                if (processed >= _options.BatchSize) break;
                try
                {
                    if (item.BytesHash is null || ByteHash(_journal.Read<byte[]>("bytes-" + item.Source.Key)) != item.BytesHash)
                        throw new InvalidDataException("Verified asset backup required.");
                    // Durable mapping exists BEFORE rename; compatible readers can use either delivery type.
                    var fallback = item.Source with { DeliveryType = "authenticated", Version = null };
                    var identityHash = Journal.Hash(CloudName + "/" + item.AssetId);
                    await stores.MapAsync(item.Source.Key, _encryption.Encrypt(fallback.Encode())!, identityHash, "Prepared", ct);
                    _journal.Write(key, item with { State = "Prepared" });
                    var target = await cloud.MigrateAsync(item, ct);
                    item = item with { Target = target, State = "Renamed" }; _journal.Write(key, item);
                    if (ByteHash(await cloud.DownloadAsync(target, ct)) != item.BytesHash)
                        throw new InvalidDataException("Renamed document bytes differ from backup.");
                    await stores.MapAsync(item.Source.Key, _encryption.Encrypt(target.Encode())!, identityHash, "Authenticated", ct);
                    _journal.Write(key, item with { State = "Complete" }); Count("assets.migrated"); processed++;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                { Count("assets.failed"); _journal.Write("error-" + key, e.GetType().Name); }
            }
            processed = 0;
            foreach (var key in _journal.Keys("row-").OrderBy(x => x))
            {
                var change = _journal.Read<RecordChange>(key);
                if (change.State == "Applied") continue;
                if (processed >= _options.BatchSize) break;
                try
                {
                    var after = change.After ?? Transform(change.Before, true);
                    _journal.Write(key, change with { After = after, State = "Applying" });
                    if (!await stores.MatchesAsync(after, ct) && !await stores.CompareExchangeAsync(change.Before, after, ct))
                    { Count("rows.concurrentConflicts"); continue; }
                    _journal.Write(key, change with { After = after, State = "Applied" }); Count("rows.applied"); processed++;
                }
                catch (Exception e) when (e is not OperationCanceledException)
                { Count("rows.failed"); _journal.Write("error-" + key, e.GetType().Name); }
            }
        }
        else if (_options.Mode == "rollback")
        {
            RequireBackup(manifest);
            var processed = 0;
            foreach (var key in _journal.Keys("row-").OrderBy(x => x))
            {
                var change = _journal.Read<RecordChange>(key);
                if (change.After is null || change.State == "RolledBack") continue;
                if (processed >= _options.BatchSize) break;
                // Restore the original scoped values only if our exact update is still present.
                // Cloudinary mapping is retained and no asset is ever made public.
                if (await stores.MatchesAsync(change.Before, ct) || await stores.CompareExchangeAsync(change.After, change.Before, ct))
                { _journal.Write(key, change with { State = "RolledBack" }); Count("rows.rolledBack"); processed++; }
                else Count("rows.rollbackConflicts");
            }
        }
        else if (_options.Mode == "verify")
        {
            foreach (var key in _journal.Keys("row-"))
            {
                var change = _journal.Read<RecordChange>(key);
                Count(change.After is not null && await stores.MatchesAsync(change.After, ct) ? "rows.match" : "rows.pendingOrChanged");
            }
            foreach (var key in _journal.Keys("asset-"))
            {
                var asset = _journal.Read<AssetChange>(key);
                if (asset.Target is null) { Count("assets.unverified"); continue; }
                var current = await cloud.InspectAsync(asset.Target, ct);
                if (current?.AssetId != asset.AssetId || ByteHash(await cloud.DownloadAsync(asset.Target, ct)) != asset.BytesHash)
                { Count("assets.integrityFailure"); continue; }
                var denied = await cloud.IsDeniedAsync(asset.Target, ct);
                if (asset.Source.DeliveryType != "authenticated") denied &= await cloud.IsDeniedAsync(asset.Source, ct);
                if (_journal.Exists("urls-" + asset.Source.Key))
                    foreach (var url in _journal.Read<List<string>>("urls-" + asset.Source.Key))
                        denied &= await cloud.IsUrlDeniedAsync(url, ct);
                Count(denied ? "assets.accessVerified" : "assets.cdnPendingOrPublic");
            }
            // Includes new writes since inventory, without altering the backup manifest.
            await foreach (var record in stores.ScanAsync(ct)) InspectEncryption(record);
        }
        if (_options.Mode == "verify" && _counts.GetValueOrDefault("fields.plaintext") > 0) Count("verification.failedPlaintext");
        Console.WriteLine(JsonSerializer.Serialize(_counts, new JsonSerializerOptions { WriteIndented = true }));
        _journal.Write("last-report-" + _options.Mode, _counts);
        if (_counts.Any(p => p.Value > 0 && (p.Key.Contains("failed") || p.Key.Contains("blocked") || p.Key.Contains("Conflicts")
            || p.Key.Contains("Failure") || p.Key.Contains("Pending") || p.Key.Contains("unverified") || p.Key.Contains("pendingOrChanged") || p.Key.Contains("invalid"))))
            throw new InvalidOperationException("Incomplete migration; inspect encrypted exceptions.");
    }

    private static void RequireBackup(RunManifest manifest)
    { if (!manifest.InventoryComplete || !manifest.BackupVerified || !manifest.RestoreTested) throw new InvalidOperationException("Run backup, restore-check and isolated restore-test first."); }

    private string? Plain(StoredRecord record, string field, string? raw)
    {
        if (raw is null) return null;
        if (record.Store == "postgres") return _encryption.Decrypt(raw);
        var value = RecordStores.ParseValue(raw);
        if (value.IsBsonNull) return null;
        if (value.IsString) return _encryption.Decrypt(value.AsString);
        if (value.IsBsonDocument) return VerificationLogPayloadProtector.ReadJson(value.AsBsonDocument, _encryption);
        return value.ToJson();
    }

    private void InspectEncryption(StoredRecord record)
    {
        Count("live.records");
        foreach (var (field, raw) in record.Values)
        {
            if (raw is null || raw == "null" || raw.Length == 0) continue;
            try
            {
                var plain = Plain(record, field, raw);
                var encrypted = raw.Contains("mvn2:") || raw.Contains("mvn1:") || raw.Contains("docgcm1:");
                Count(encrypted ? "fields.encryptedReadable" : "fields.plaintext");
                if (raw.Contains("mvn1:")) Count("fields.legacyUnauthenticated");
                if (plain is null) Count("fields.null");
            }
            catch { Count("fields.invalidCiphertext"); }
        }
    }

    private void InventoryRecord(StoredRecord record)
    {
        InspectEncryption(record);
        foreach (var (field, raw) in record.Values)
        {
            var plain = Plain(record, field, raw);
            if (string.IsNullOrEmpty(plain)) continue;
            Visit(plain, field, (value, name) =>
            {
                if (!IsReference(value, name)) return value;
                var source = CloudinaryDocumentReference.Parse(value, CloudName);
                var key = "asset-" + source.Key;
                if (!_journal.Exists(key)) _journal.Write(key, new AssetChange(source, null, "", "Discovered"));
                else Count("references.shared");
                if (value.StartsWith("http", StringComparison.Ordinal))
                {
                    var urlKey = "urls-" + source.Key;
                    var urls = _journal.Exists(urlKey) ? _journal.Read<List<string>>(urlKey) : new();
                    if (!urls.Contains(value)) { urls.Add(value); _journal.Write(urlKey, urls); }
                }
                return value;
            });
        }
        if (record.Table is "VerificationRequests" or "CustomerDriverLicenses" or "VehicleDocuments")
        {
            var hasUrl = record.Values.Any(p => p.Key.EndsWith("Url") && !string.IsNullOrEmpty(p.Value));
            var hasId = record.Values.Any(p => p.Key.EndsWith("PublicId") && !string.IsNullOrEmpty(p.Value));
            if (!hasUrl || !hasId) Count("records.missingUrlOrPublicId");
            if (!hasUrl && hasId)
            {
                // A bare public id has no version/delivery/format metadata. Never rename it
                // from a guess; surface it for an operator to reconcile.
                Count("records.publicIdOnlyNeedsMetadata");
                var fields = string.Join(",", record.Values
                    .Where(p => p.Key.EndsWith("PublicId") && !string.IsNullOrEmpty(p.Value)).Select(p => p.Key));
                _journal.Write("review-" + record.Key, fields);
            }
        }
    }

    private static bool IsReference(string value, string field)
    {
        if (value.StartsWith(CloudinaryDocumentReference.Prefix, StringComparison.Ordinal)) return true;
        var key = field.Replace("_", "").ToLowerInvariant();
        var documentField = key is "frontimageurl" or "backimageurl" or "selfieurl" or "fileurl" or "documentfileurl";
        return (documentField || value.Contains("/movevn/private/", StringComparison.Ordinal))
            && (value.StartsWith("http", StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(value, @"^v\d+/"));
    }

    private static bool IsCiphertext(string? value)
        => value is not null && (value.StartsWith("mvn1:", StringComparison.Ordinal)
            || value.StartsWith("mvn2:", StringComparison.Ordinal)
            || value.StartsWith("docgcm1:", StringComparison.Ordinal));

    // Extracts the ciphertext from either a plain column value or the JSONB/Mongo envelope.
    private static string? ExistingCiphertext(StoredRecord record, string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return null;
        if (record.Store == "postgres")
        {
            if (IsCiphertext(raw)) return raw;
            if (!raw.StartsWith('"')) return null;
            try
            {
                var inner = JsonSerializer.Deserialize<string>(raw);
                return IsCiphertext(inner) ? inner : null;
            }
            catch (JsonException) { return null; }
        }
        var value = RecordStores.ParseValue(raw);
        if (value.IsString) return IsCiphertext(value.AsString) ? value.AsString : null;
        if (value.IsBsonDocument && value.AsBsonDocument.ElementCount == 1
            && value.AsBsonDocument.TryGetValue("_mvnEncryptedJson", out var encrypted) && encrypted.IsString)
            return IsCiphertext(encrypted.AsString) ? encrypted.AsString : null;
        return null;
    }

    private static string? PlannerInput(StoredRecord record, string? raw, string? existing)
    {
        if (existing is not null) return existing;
        if (string.IsNullOrEmpty(raw)) return null;
        if (record.Store == "postgres") return raw;
        var value = RecordStores.ParseValue(raw);
        return value.IsString ? value.AsString : null;
    }

    public StoredRecord Transform(StoredRecord before, bool requireMigrated)
    {
        var values = new Dictionary<string, string?>(before.Values);
        if (before.Table is "VerificationRequests" or "CustomerDriverLicenses" or "VehicleDocuments")
        {
            foreach (var (urlField, idField) in new[] { ("FrontImageUrl", "FrontImagePublicId"), ("BackImageUrl", "BackImagePublicId"), ("FileUrl", "FilePublicId") })
            {
                if (!before.Values.ContainsKey(urlField)) continue;
                var url = Plain(before, urlField, before.Values[urlField]);
                var id = Plain(before, idField, before.Values.GetValueOrDefault(idField));
                if (string.IsNullOrEmpty(url))
                {
                    if (!string.IsNullOrEmpty(id) && !id.StartsWith(CloudinaryDocumentReference.Prefix, StringComparison.Ordinal)) throw new InvalidDataException("Public-id-only reference needs verified metadata.");
                    continue;
                }
                CloudinaryDocumentReference.Parse(url, CloudName, id);
            }
        }
        foreach (var (field, raw) in before.Values)
        {
            var plain = Plain(before, field, raw);
            if (string.IsNullOrEmpty(plain)) continue;
            var normalized = Visit(plain, field, (value, name) =>
            {
                if (!IsReference(value, name)) return value;
                var source = CloudinaryDocumentReference.Parse(value, CloudName);
                var item = _journal.Read<AssetChange>("asset-" + source.Key);
                if (requireMigrated && (item.State != "Complete" || item.Target is null))
                    throw new InvalidOperationException("Referenced asset not migrated.");
                // Asset identity is shared across display transformations, but each row keeps
                // its own transformation segment when it is rewritten.
                var migrated = item.Target ?? source with { DeliveryType = "authenticated" };
                return (migrated with { Transformation = source.Transformation }).Encode();
            });
            var existing = ExistingCiphertext(before, raw);
            var plan = _planner.Prepare(PlannerInput(before, raw, existing));
            if (plan.Status == BackfillValueStatus.Failed) throw new CryptographicException("Invalid field.");
            // Unchanged, already-protected values keep their exact bytes. This makes resume and
            // repeated dry runs idempotent and never rewrites legacy CBC without review.
            var cipher = normalized == plain && existing is not null
                && plan.Status is BackfillValueStatus.Skipped or BackfillValueStatus.UnverifiedLegacy
                ? existing : _encryption.Encrypt(normalized)!;
            if (_encryption.Decrypt(cipher) != normalized) throw new CryptographicException("Round trip failed.");
            if (before.Store == "postgres")
                values[field] = field == "ExternalResultJson" ? JsonSerializer.Serialize(cipher) : cipher;
            else
            {
                var original = RecordStores.ParseValue(raw!);
                values[field] = original.IsBsonDocument || original.IsBsonArray
                    ? new BsonDocument("_mvnEncryptedJson", cipher).ToJson() : new BsonString(cipher).ToJson();
            }
        }
        return before with { Values = values };
    }

    private static string Visit(string value, string field, Func<string, string, string> map)
    {
        if (!value.StartsWith('{') && !value.StartsWith('[')) return map(value, field);
        JsonNode? node;
        try { node = JsonNode.Parse(value); } catch (JsonException) { return map(value, field); }
        var changed = false;
        void Walk(JsonNode? current)
        {
            if (current is JsonObject obj)
                foreach (var pair in obj.ToArray())
                {
                    if (pair.Value is JsonValue v && v.TryGetValue<string>(out var text))
                    { var next = map(text, pair.Key); if (next != text) { obj[pair.Key] = next; changed = true; } }
                    else Walk(pair.Value);
                }
            else if (current is JsonArray array)
                for (var i = 0; i < array.Count; i++)
                {
                    if (array[i] is JsonValue v && v.TryGetValue<string>(out var text))
                    { var next = map(text, field); if (next != text) { array[i] = next; changed = true; } }
                    else Walk(array[i]);
                }
        }
        Walk(node);
        return changed ? node!.ToJsonString() : value;
    }
}
