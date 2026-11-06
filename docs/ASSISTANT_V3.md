# Assistant V3 operations and rollout

This runbook describes the implemented backend contracts. It does not certify model quality or production latency. See [the error matrix](assistant-v3-error-matrix.md) for failure handling and the Python repository's `docs/assistant-v3-python.md` for provider evaluation commands.

## Storage, ordering and truth

MongoDB remains the canonical store for conversations, messages, context, drafts, traces, case references and protected mutation-result documents. PostgreSQL stores business records, confirmation receipts and `assistant_operation_receipts`: IDs, hashes, accepted sequence, deadlines, attempt/revision fences, outcomes and projection references. CMS policy revisions are public business content in SQL, not conversation history.

`AssistantDocumentSession` saves changed Mongo documents into the existing SQL sync outbox in the same transaction as SQL business effects and receipts. The payload is transient but contains full document changes. Production DI protects new payloads with ASP.NET Core Data Protection; it is not a hash-only queue. SQL commits first. Mongo applies each batch atomically with majority write concern, per-document `_syncSequence` deduplication and conversation `AppliedThroughSequence`. Only then is the outbox row removed. A crash between Mongo commit and SQL deletion safely replays the batch. This is commit-and-project, not a distributed transaction.

Every accepted turn receives a server sequence and a 60-second absolute deadline. The deadline includes queue wait; stages and repairs share the remaining monotonic execution budget. At most three unfinished messages are admitted per conversation. Only the FIFO head runs. Small talk and business requests have separate admission estimates; fewer than 30 samples use 3 seconds and 35 seconds respectively. Admission reserves five seconds for completion/projection. There is also the existing 20-writes/minute API limiter.

Before the next head reads state, the session takes the SQL conversation lock, replays committed outbox events and verifies `AppliedThroughSequence` against durable receipt projection references. Recovery is bounded to five seconds with at most three transient apply attempts. A lagging or unavailable projection stops processing; the worker does not fall back to stale drafts/context. Receipt references survive outbox deletion. Snapshot reads use Mongo transaction snapshots. Before writes, the session rechecks the active attempt, head, lease/deadline and state/draft revisions.

Redis is a capacity permit, not permission to write. For multiple replicas the permit expires within 15 seconds and renews every five seconds, with ownership-checked renewal/release. Missing Redis fails capacity acquisition closed. Losing a permit cancels work; SQL attempt and revision fences still decide whether effects can commit.

Keep these states distinct:

| State | Meaning |
| --- | --- |
| Turn `Accepted` / message `Queued` | Durable admission; execution has not completed. |
| `Processing` | A fenced worker attempt is active. |
| SQL receipt `Committed`, API phase `Projecting` where exposed | The outcome committed, but Mongo projection is pending. Do not repeat business effects. |
| `Completed`, `Failed`, `Cancelled` | Terminal conversation outcome after projection. A completed reply can still describe a business operation that is pending. |
| Business `PaymentPending` / `PendingReconciliation` | Separate booking/payment state; never equivalent to successful payment. |

Poll responses include sequence, revisions, server timestamps, phase, projection status and safe diagnostics when available. Poll/reconnect the existing request ID rather than creating a replacement request because progress is slow.

## Configuration and default release state

Use the normal configuration/secret mechanism; never paste service credentials into this document or a test report.

| Key | Default / behavior |
| --- | --- |
| `Assistant:MaxConcurrentConversations` | `2`, clamped to 1–32; process capacity plus distributed slots when replicas exceed one. |
| `Assistant:ReplicaCount` | `1`; set to the actual deployment replica count before scaling. |
| `Assistant:V3:OfflineValidated` | `false`; operator-controlled promotion prerequisite, not set by unit tests in deployment. |
| Feature flag `assistant_v3` | Absent means disabled and 0% rollout. |
| Feature flag `assistant_v3_kill_switch` | Absent means false. Setting true forces the compatible V2 algorithm path. |
| `Assistant:StorageMaintenance` | False unless explicitly enabled; pauses assistant workers/routes and reports degraded health. |
| `Assistant:Mode` | Existing legacy/agent configuration remains available; V3 uses the agent path when its dependencies are present. |
| `Assistant:BaseUrl`, `Assistant:ApiKey` | Internal Python endpoint/auth; existing `AI_SEARCH_*` aliases remain fallbacks. HTTPS is required except loopback HTTP. |
| `UPSTASH_REDIS_REST_URL`, `UPSTASH_REDIS_REST_TOKEN` | Required for distributed capacity when replica count is greater than one. |

Persist and share the Data Protection key ring and application identity across replicas and restarts. Retain keys needed to decrypt outstanding outbox and protected receipts. A different key ring is a recovery incident, not a reason to discard the queue. Keep `DB_AUTO_MIGRATE` disabled during reviewed production rollout; scaffold with the offline factory and apply reviewed SQL separately.

Assistant API admission and the storage health check require migration `20261027052603_AssistantV3DurabilityAndPolicyRevisions` plus its receipt/CMS/confirmation columns and database guards. A missing or partially installed schema returns HTTP 503 `AI_SCHEMA_NOT_READY`, before accepting a message. SQL connection failures return `AI_STORAGE_UNAVAILABLE`. The read-only check is bounded to five seconds and is not positively cached, so a repaired schema becomes available without bypassing durability. Worker and scheduled sweeps skip processing while the schema is unavailable. Health reports Unhealthy rather than a false healthy result. The runtime never applies this migration automatically to repair an API call.

For an existing database at the immediate predecessor, review [the read-only preflight](sql/assistant-v3-preflight.sql) and [the V3-only upgrade](sql/assistant-v3-upgrade.sql). Applying the upgrade requires a controlled maintenance window: it takes an exclusive booking-table lock. Do not use the full historical fresh-database script against an existing deployment to solve this readiness error.

## Input, evidence and business actions

Pure greetings/thanks use the latest normalized user message and deterministic replies, including after a long policy discussion. Mixed greeting plus rental requests continue through understanding. Unicode normalization and control-character filtering happen before processing; provider context is redacted. This is defense in depth, not a guarantee that arbitrary secrets or personal information can always be recognized.

Explicit slot patches replace previous values; omitted fields retain them and explicit clears remove them. Provenance belongs to the latest supporting message, not regenerated history. Seats retain the existing minimum-seat meaning: replacing seven with four means at least four. Ambiguous dates/references require clarification. Explicit filter changes invalidate an unbooked draft's quote/confirmation version.

CMS evidence must be published, active, currently effective and applicable to the scope. Explicit supersession resolves the same policy identity/scope. Conflicting effective revisions or supersession cycles fail closed. Citation IDs/versions remain compatible. Backend checks version, excerpt, metadata/hash and eligibility again before saving. Immutable snapshots preserve previous citation versions; concurrent CMS edits use an optimistic version token. Risky policy prose also passes the bounded verifier; unavailable verification yields verified excerpts/cards rather than unchecked prose.

Send `ClientMessageId` consistently when retrying a message. For draft/prepare/confirm/payment-link HTTP mutations send a nonempty UUID `Idempotency-Key`. Same operation and canonical payload replay the committed result; a changed payload conflicts. Authorization is rechecked before replay. New agent mutations use server-derived stable operation IDs and record the expected draft version as metadata, not the raw request body. Mutation responses live as protected Mongo result documents referenced by SQL receipts. Legacy callers without the new header remain accepted but do not gain its per-mutation replay guarantees.

A Mongo-only mutation receipt stays `Committed` until its protected result and draft changes have projected atomically. It becomes `Completed` only after Mongo apply; SQL commit alone does not make the canonical draft/result complete. Matching retries during that gap receive the state-sync outcome and retain the same operation key.

Booking/cancellation still require explicit customer confirmation. Confirmation tokens are random, hashed in SQL and expire after ten minutes; drafts expire after 24 hours. Prepare and confirm validate current eligibility and re-quote without shared daily/demand price caches. The quote binds money, vehicle, dates and the terms fingerprint. Changed price or terms returns the compatible `PriceChanged` response/new token and requires another confirmation. Pending customer correction turns block an unconsumed old confirmation. A consumed SQL token receipt can replay during a Mongo outage after current account/role and payload checks; replay does not create the booking again.

Quote `ObservedAt` is nullable for legacy data and is not a projection watermark or proof of fresh eligibility. It is DTO/Mongo JSON metadata, not a new SQL column. The current receipt entity properties are represented in the EF model snapshot; new turn coordination fields must continue to enter reviewed migrations rather than being inferred from DTO changes.

The SQL vehicle transaction lock lasts through the actual outer commit. Authoritative availability is rechecked inside it. The DB exclusion backstop protects contracted schedules in `DepositPaid`, `Confirmed`, `InProgress`, `Returning` using `[start_date, end_date + 60 minutes)`. It excludes `Pending` and `Approved`, preserving unpaid-request business rules. Do not pad both ends and accidentally require 120 minutes. Exclusion violation `bookings_committed_no_overlap` maps to `BOOKING_OVERLAP`.

Physical return is separate from contracted scheduling. An overdue active trip without a checkout report blocks new commitments. An authorized checkout report establishes `ActualReturnAt + 60 minutes` readiness even while status remains `Returning`; `ReturnedAt` is customer confirmation time. Legacy active reports without actual time use report creation time; finished legacy trips without actual time retain their existing scheduled-end fallback. Recording a late return never extends the hard scheduling guard into a paid future booking or silently cancels it. Existing delayed-pickup/refund policy remains a separate audited workflow.

For a lost payment-provider response, reuse the same persisted order code. `PendingReconciliation` has no fabricated checkout URL or paid claim. Check the owned booking/payment state; never generate another payment merely to repair the first HTTP response. Confirmed payment projection updates the draft once and advances the matching active turn's draft revision.

## Local development process and shutdown

Run one development API on port 5171. If it already listens, reuse the existing `dotnet watch` terminal and press Ctrl+R to restart it. Starting another API produces `address already in use`; the failed startup then cancels background HTTP/SQL work, which can also surface Windows socket error 995. Stop a helper API/watch process before handing the port back to the developer.

Reminder, email, contract, payout, availability and Assistant workers handle cancellation during their first operation and while waiting for the next cycle. Unexpected failures retain their existing logging/host policy. The optional system-config Redis cache falls back to SQL on internal transport cancellation, while caller cancellation still propagates.

The 2026-10-28 shutdown follow-up passed **40/40 focused tests, zero skipped**, without DB, Redis or SMTP network calls. The report is `tests/MoveVN.Tests/TestResults/background-cancellation-green.trx`. The helper watch process was stopped; verification found one project API process listening on 5171 and `/health/assistant` returned **200 Healthy**.

## Local isolated integration tests

Run from the backend root. These credentials are **local test-only**. The commands do not load the application `.env` and must not target a shared or production database. Use the dedicated Compose project; never use Docker prune or remove unrelated containers.

```powershell
$taskComposeEnv = Join-Path $env:TEMP 'movevn-v3-compose-empty.env'
Set-Content -LiteralPath $taskComposeEnv -Value '' -NoNewline
docker compose --project-name movevn-v3-integration --env-file $taskComposeEnv -f tests/assistant-storage.compose.yml up -d --wait
docker exec movevn-v3-integration-mongo-1 mongosh --quiet --eval "try{rs.status().ok}catch(e){rs.initiate({_id:'rs0',members:[{_id:0,host:'mongo:27017'}]})}"
docker exec movevn-v3-integration-mongo-1 mongosh --quiet --eval 'db.hello().isWritablePrimary'
```

Wait until the last command returns true. The Compose health check alone only proves Mongo responds. The host URI needs `directConnection=true` because the replica member advertises its Docker-internal hostname.

```powershell
$env:ASSISTANT_TEST_DB = 'Host=127.0.0.1;Port=55438;Database=assistant_tests;Username=postgres;Password=assistant_test;Pooling=false'
$env:ASSISTANT_TEST_MONGO = 'mongodb://127.0.0.1:27028/?replicaSet=rs0&directConnection=true'
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --no-restore --filter 'FullyQualifiedName~Assistant' --verbosity quiet --logger 'trx;LogFileName=assistant-v3-integration.trx'
```

Do not run concurrent .NET builds into the same output directories on Windows. After one build, independent `--no-build --no-restore` test runs may use their generated isolated schemas. Storage tests create/drop their own schemas/databases, not the supplied PostgreSQL database.

### Validate the actual migration chain

The stock `postgres:16` image lacks pgvector, which historical migrations already require. For this disposable test container only:

```powershell
docker exec --user root movevn-v3-integration-postgres-1 bash -lc 'apt-get update -qq && apt-get install -y -qq postgresql-16-pgvector'
dotnet ef migrations script --idempotent --project src/MoveVN.Infrastructure/MoveVN.Infrastructure.csproj --startup-project src/MoveVN.Infrastructure/MoveVN.Infrastructure.csproj --context AppDbContext --output "$env:TEMP/movevn-v3-migration-full.sql" -- --offline
```

`--offline` selects a dummy unreachable connection before any dotenv/config loading. Generating this script does not apply it. Do not use API startup as a migration-scaffolding shortcut.

Fresh-database historical prerequisites are distinct from V3:

1. Apply the historical script through `20260714125147_AddDisputeSettlementMethod` to a newly named local validation database.
2. Seed an isolated test Admin user/role assignment before `20260714131429_ReconcileDisputePlatformFeeAndEarlyEarning`; that historical migration refuses to run without one. No working password, production account or real money is required.
3. Apply the five existing manual SQL files in filename order: `20260725090000_AddPromotionsTables.sql`, `20260725100000_AddPromotionColumnsToBooking.sql`, `20260725110000_AddApprovalStatusToPromotions.sql`, `20260725120000_AddCreatedByRoleToPromotions.sql`, `20260726010000_AddVoucherClaims.sql`.
4. Apply the full generated idempotent EF script, then apply it again to verify replay. For local validation use `docker cp` followed by `psql -X -q -v ON_ERROR_STOP=1 -f ...` against the explicitly named test database. Do not repoint test environment variables to production to work around a prerequisite.

For example, stage an explicitly new disposable database as follows. If this name already exists, choose another test name rather than dropping it. The fixture identity below is test-only and has no working password.

```powershell
docker exec movevn-v3-integration-postgres-1 psql -U postgres -d assistant_tests -v ON_ERROR_STOP=1 -c 'CREATE DATABASE movevn_v3_migration_validation'
dotnet ef migrations script 0 20260714125147_AddDisputeSettlementMethod --idempotent --project src/MoveVN.Infrastructure/MoveVN.Infrastructure.csproj --startup-project src/MoveVN.Infrastructure/MoveVN.Infrastructure.csproj --context AppDbContext --output "$env:TEMP/movevn-v3-migration-early.sql" -- --offline
docker cp "$env:TEMP/movevn-v3-migration-early.sql" 'movevn-v3-integration-postgres-1:/tmp/movevn-v3-migration-early.sql'
docker exec movevn-v3-integration-postgres-1 psql -X -q -U postgres -d movevn_v3_migration_validation -v ON_ERROR_STOP=1 -f /tmp/movevn-v3-migration-early.sql
$taskSeedSql = @'
INSERT INTO "Roles"(id,name) VALUES(910001,'Admin') ON CONFLICT DO NOTHING;
INSERT INTO "Users"(id,email,full_name,status,is_email_verified,is_online,created_at,updated_at)
VALUES(910001,'migration-v3@example.invalid','Migration test admin','Active',true,false,now(),now()) ON CONFLICT DO NOTHING;
INSERT INTO "UserRoles"(user_id,role_id,assigned_at) SELECT 910001,id,now() FROM "Roles" WHERE name='Admin' LIMIT 1;
'@
$taskSeedPath = Join-Path $env:TEMP 'movevn-v3-migration-seed.sql'
Set-Content -LiteralPath $taskSeedPath -Value $taskSeedSql
docker cp $taskSeedPath 'movevn-v3-integration-postgres-1:/tmp/movevn-v3-migration-seed.sql'
docker exec movevn-v3-integration-postgres-1 psql -X -q -U postgres -d movevn_v3_migration_validation -v ON_ERROR_STOP=1 -f /tmp/movevn-v3-migration-seed.sql
$taskSqlFiles = Get-ChildItem -LiteralPath src/MoveVN.Infrastructure/Persistence/Migrations -Filter '*.sql' | Sort-Object Name
foreach ($taskSqlFile in $taskSqlFiles) {
    docker cp $taskSqlFile.FullName 'movevn-v3-integration-postgres-1:/tmp/movevn-v3-prerequisite.sql'
    if ($LASTEXITCODE -ne 0) { throw 'Prerequisite copy failed' }
    docker exec movevn-v3-integration-postgres-1 psql -X -q -U postgres -d movevn_v3_migration_validation -v ON_ERROR_STOP=1 -f /tmp/movevn-v3-prerequisite.sql
    if ($LASTEXITCODE -ne 0) { throw 'Prerequisite SQL failed' }
}
docker cp "$env:TEMP/movevn-v3-migration-full.sql" 'movevn-v3-integration-postgres-1:/tmp/movevn-v3-migration-full.sql'
docker exec movevn-v3-integration-postgres-1 psql -X -q -U postgres -d movevn_v3_migration_validation -v ON_ERROR_STOP=1 -f /tmp/movevn-v3-migration-full.sql
# Repeat the previous psql command to verify idempotency.
```

Stop immediately if any stage fails; do not continue a partially initialized fixture. This staged bootstrap is for testing the existing history, not a procedure for adding an Admin account to a deployed application.

The V3 migration is `20261027052603_AssistantV3DurabilityAndPolicyRevisions`. It adds receipt coordination, policy metadata/revisions, token payload hashes and the scheduling guard. It requires `btree_gist`, a bounded maintenance window and a table lock while validating existing commitments. Exclusion constraints cannot be installed as `NOT VALID`.

Before a production migration, review these read-only checks on the intended database. Run the date check first; invalid ranges must be remediated before constructing ranges.

```sql
SELECT id, vehicle_id, status, start_date, end_date
FROM "Bookings"
WHERE status IN ('DepositPaid','Confirmed','InProgress','Returning')
  AND (end_date <= start_date OR NOT isfinite(start_date) OR NOT isfinite(end_date));

SELECT a.id AS first_booking, b.id AS second_booking, a.vehicle_id
FROM "Bookings" a
JOIN "Bookings" b ON a.vehicle_id=b.vehicle_id AND a.id<b.id
WHERE a.status IN ('DepositPaid','Confirmed','InProgress','Returning')
  AND b.status IN ('DepositPaid','Confirmed','InProgress','Returning')
  AND tstzrange(a.start_date,a.end_date+interval '60 minutes','[)')
      && tstzrange(b.start_date,b.end_date+interval '60 minutes','[)');
```

Both must return no rows before installing the guard. The migration independently fails closed if conflicts remain. Do not automatically cancel paid rows, alter actual return facts or rewrite prices to make it pass. Resolve each conflict through the existing authorized business process and retain its audit trail.

## Readers-first deployment, rollout and rollback

1. Review migration SQL/backup restoration and persistent/shared Data Protection keys. Pause assistant writes/workers with maintenance while replacing readers across the fleet. Apply the reviewed schema; application code queries new receipt tables even with V3 disabled.
2. Deploy the compatible V2 bridge on every replica before allowing protected-payload writers. It reads legacy plaintext-array and protected outbox formats, retains unknown V3 BSON fields and marks unsupported legacy filter changes unconfirmed while invalidating unsafe draft confirmation state. New writes are protected automatically; a mixed fleet containing pre-bridge readers is unsafe.
3. Resume maintenance with V3 disabled/0%. Validate `/health/assistant`, receipt/outbox progress, idempotent replay, storage recovery and V2 behavior. A backlog older than five minutes degrades health. Retained payloads older than 24 hours quarantine replay instead of being silently deleted.
4. Complete the approved evaluation gates. Keep `Assistant:V3:OfflineValidated=false` until the release owner has the required evidence. Mock tests and corpus coverage do not establish real-model quality, cost or latency.
5. Use Admin `GET/PUT /api/assistant/admin/rollout`, `GET .../metrics?windowMinutes=60` and `GET .../promotion-readiness`. First activation is at most 5%; increase through 5 → 25 → 50 → 100. No automatic promotion exists.

Promotion requires at least 24 hours since the current stage's flag update, at least 20 distinct conversations, both normal and complex per-class samples, p95 normal ≤15 seconds, p95 complex ≤30 seconds, terminal failure rate ≤2%, and stage admission rejection rate ≤5%. Required samples per class are 60 before 25%, 100 before 50%, and 200 before 100%. These are accepted-to-terminal measurements including queue/projection time; admission rejection counts are separate. A small-sample p95 is null, not zero. A changed rollout save restarts stage evidence time, so avoid unnecessary flag edits.

Token promotion evidence is also mandatory: at least 30 V2 control records with measured token usage in each of the normal and complex classes, nonempty V3 treatment usage, and known usage for every considered completed/failed record in both arms. The maximum of the two per-class mean V3/V2 token ratios must be ≤1.5. Missing/unknown usage holds promotion as `token_samples_missing`; excess ratio holds it as `token_budget`. Zero tokens marked unmeasured must not masquerade as a free request. This compares measured tokens, not currency cost; current model prices and billing remain outside this gate.

Automatic rollback evaluates two completed UTC hour windows. In both windows it requires either ≥100 V3 samples with technical failure rate >10%, or ≥100 V3 and control samples with V3 >5% and ≥2 percentage points worse. Latency rollback requires ≥50 per-class samples in both arms, V3 p95 >1.5× control and >30 seconds normal or >45 seconds complex, in both windows. Insufficient samples hold the cohort; they do not prove success. Window boundaries are UTC; display them as UTC+7 when communicating with the Vietnam team.

Emergency rollback uses the Admin rollout endpoint with `killSwitch=true` (and/or disabled/0%). It selects the compatible V2 algorithm while preserving FIFO, protected readers, metadata, receipts and business confirmations. Keep projection workers running unless storage itself requires maintenance. Rollback does not undo committed bookings/payments and must not drop V3 columns or Mongo metadata. A downgrade to a pre-bridge binary requires a separate stopped-write recovery plan; the existing SQL storage-cutover marker intentionally rejects unsafe storage downgrades.

Example request bodies, using the normal authenticated Admin client:

```http
PUT /api/assistant/admin/rollout
Content-Type: application/json

{"enabled":true,"rolloutPercent":5,"killSwitch":false}
```

```http
PUT /api/assistant/admin/rollout
Content-Type: application/json

{"enabled":false,"rolloutPercent":0,"killSwitch":true}
```

## Recovery and data handling

For `Projecting`/`AI_STATE_SYNC_PENDING`, retain the existing request ID and inspect only safe metadata: conversation/message IDs, sequence, error code, outbox age/attempt count and key-ring availability. Restore Mongo connectivity/replica transactions or the required key ring. Normal replay is automatic and bounded. Never clear an outbox row, lower the watermark, reset an operation key or regenerate a payment to make a queue move.

After investigating an aged quarantined batch, an authenticated Admin can explicitly request:

```http
POST /api/assistant/admin/conversations/<conversation-id>/recover
Content-Type: application/json

{"confirmed":true}
```

This permits retrying the aged retained payload; it does not bypass decryption, corruption, ordering or projection verification. If committed payloads are missing or Mongo was restored behind durable receipt references, stop affected writes and restore/reconcile from coordinated backups. Do not fabricate completion or copy a guessed draft into place.

New outbox batches are bounded to 1 MiB of UTF-8 JSON before protection; individual BSON documents are bounded to 256 KiB before projection. Both bounds reject before committing an oversized batch. Successful batches are deleted after projection; aged failures remain quarantined for recovery. This is an operational quarantine policy, not a complete retention/erasure policy. Canonical history and immutable business receipts need the application's approved retention policy; this release does not introduce automatic history deletion.

Do not log prompts, raw chat/history, provider bodies, credentials, PII, addresses, confirmation tokens, payment capabilities or protected payload blobs. Use safe error codes and correlation IDs. Case backlog stores restricted references/hashes; tool traces redact values. Configure reverse-proxy/access logs to redact confirmation-token URL segments too; application body filtering cannot sanitize host access logs. Restrict SQL outbox/receipt and Mongo access and protect backups/key-ring exports.

## Verification record and outstanding gates

On 2026-10-27, the final backend suite ran **2,438 tests: 2,391 passed, 19 failed, 28 skipped**. All **205 Assistant/Python-client tests passed, zero skipped**, including real PostgreSQL/Mongo transaction, projection-fault, mutation-replay, booking-constraint and recovery tests. The report is `tests/MoveVN.Tests/TestResults/assistant-v3-final-full.trx`. The full historical EF chain plus existing prerequisites and an idempotent rerun also passed in a disposable validation database.

On 2026-10-28, the schema-readiness follow-up ran **228 Assistant tests: 228 passed, zero failed or skipped**, using isolated PostgreSQL/Mongo and separate build artifacts so the running development backend was unaffected. It verifies typed 503/no admission, worker and scheduled-job gating, missing/partial/repaired migration metadata, and readiness of the actual full-chain migrated test database. The report is `tests/MoveVN.Tests/TestResults/assistant-schema-full-integration.trx`; this follow-up is not a second full backend-suite run. The actual-schema readiness test requires an explicit `ASSISTANT_TEST_MIGRATED_DB` connection to the disposable full-chain validation database; without it that one test is skipped. The read-only preflight also passed against that isolated database.

The same-day acceptance-error follow-up passed **532 Mobile tests**, including **85 focused Assistant tests**, and **22 Web Assistant/Admin browser cases**, including ten new HTTP rejection/uncertain transport cases. Both client typechecks passed. Definitive input/access/not-found rejections preserve the draft without blind resend; uncertain transport retries preserve the client message UUID.

After explicit owner approval on 2026-10-28, `docs/sql/assistant-v3-upgrade.sql` was applied to the configured Supabase database. Read-only target preflight passed; the bounded migration transaction committed. Post-checks confirmed the migration history row, receipt and policy-revision tables, valid booking exclusion, enabled booking guard trigger and valid unique Assistant payment index. The development backend was rebuilt/restarted and `/health/assistant` returned **HTTP 200 Healthy**. A brief session-pool exhaustion during restart recovered during warmup; existing pool/worker limits were retained. Rollout flags were not changed by this repair. This verifies schema/service readiness, not an authenticated live-model chat benchmark.

All 19 failures were independently reproduced on untouched backend baseline `6ecdb08` with identical test names; final-result comparison found no new failing tests. Baseline evidence is `tests/MoveVN.Tests/TestResults/assistant-v3-baseline-comparison.trx`. Existing failures concern email/encryption and wallet-lock test fixtures, promotion exception assertions, review migration ordering, profile counts and an expired-deposit message assertion. The 28 skipped tests require unrelated integration settings; they are not reported as passed.

Python passed **222 tests**, with one known unrelated disabled-vision fixture test deselected. The synthetic corpus validates **200 dialogues / 50 long dialogues / 2,185 customer turns**. Mobile passed typecheck and **518 tests across 63 files** (including 71 focused Assistant tests). Web passed typecheck, production build and **26 desktop/mobile Assistant E2E tests**. Client E2E uses mocked API responses; it does not certify live-provider end-to-end behavior.

No live-model benchmark, real-customer canary, measured provider currency cost or production p95 is established by this record. Synthetic evaluation credentials were not available; coverage/invariant checks are not substitutes for that benchmark. Leave the offline-validation flag false until the required evaluation evidence is approved.
