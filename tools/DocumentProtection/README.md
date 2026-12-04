# Document protection migration

This tool inventories and migrates **document references only**:

- `VerificationRequests` (CCCD/GPLX verification)
- `CustomerDriverLicenses` (GPLX)
- `VehicleDocuments` (cà vẹt)
- `CustomerProfiles.NationalId`, `VerifiedFullName`, `Address`
- MongoDB verification logs (`FilePublicId`, `Request`, `Response`, `Message`,
  `ErrorMessage`, `DeletionReason`)

Banking fields, `DateOfBirth`, contracts and unrelated modules are intentionally
outside this scanner. They are left untouched.

## Safety model

- Default mode is `dry-run`; no row or asset is changed.
- `apply`, `resume`, `rollback` require `--confirm <MIGRATION_ENVIRONMENT>` and
  `--compatible-writers`, plus a completed inventory, verified backup and an
  isolated restore test.
- Every run is journaled in an authenticated, encrypted state directory.
- Cloudinary assets are renamed with `to_type=authenticated`, keeping the same
  public id. Assets are never overwritten or made public again.
- Row changes are compare-and-swapped against the exact inventoried values.
- Public-id-without-URL rows are reported (`records.publicIdOnlyNeedsMetadata`)
  and refused rather than guessed.
- A non-empty plaintext field or unresolved asset makes `verify` exit non-zero.

## Required environment

```
MIGRATION_ENVIRONMENT
MIGRATION_POSTGRES
MIGRATION_MONGO
MIGRATION_MONGO_DATABASE
MIGRATION_ENCRYPTION_KEY
MIGRATION_CLOUD_NAME
MIGRATION_CLOUD_API_KEY
MIGRATION_CLOUD_API_SECRET
MIGRATION_BACKUP_KEY
```

For `restore-test`, also:

```
MIGRATION_RESTORE_ENVIRONMENT=isolated-test
MIGRATION_RESTORE_POSTGRES
MIGRATION_RESTORE_MONGO
MIGRATION_RESTORE_MONGO_DATABASE
```

## Sequence

```powershell
dotnet run --project tools/DocumentProtection -- inventory --state <dir>
dotnet run --project tools/DocumentProtection -- dry-run  --state <dir>
dotnet run --project tools/DocumentProtection -- backup   --state <dir>
dotnet run --project tools/DocumentProtection -- restore-check --state <dir>
dotnet run --project tools/DocumentProtection -- restore-test  --state <dir>
dotnet run --project tools/DocumentProtection -- apply --state <dir> --confirm <env> --compatible-writers
dotnet run --project tools/DocumentProtection -- verify --state <dir>
```

Do not run `apply` against production until the database migration
`20261204000100_AddProtectedDocumentStorage` and the compatible application
version have been deployed, and the backup/restore drills have been approved.
