# Assistant VI/EN rollout

This release adds English advice, search and support alongside Vietnamese. It does not change identity verification, accepted foreign documents, licence eligibility, payment authorization or booking confirmation rules. The assistant must cite current policy or offer staff assistance when foreign-document eligibility is unclear.

## Deploy and validate

1. Deploy **MoveVN-Python first**. Its strict HTTP schemas must accept C# metadata, `replyLocale`, optional state and repair feedback before newer backend requests reach it. `/assistant/verify` must be available and authenticated with the existing internal API key.
2. Deploy **MoveVN-Backend next**. New language, context and trace fields are additive Mongo document fields; no relational migration is introduced. Old requests containing only `clientMessageId` and `content` remain valid.
3. Deploy **web and mobile clients last**. They send optional `uiLocale` and typed vehicle context. Page context must never authorize a booking or override an explicit conversation reference. Persisted message locale controls its reply even if a later queued turn switches language.
4. Exercise an English and Vietnamese search; a changed seat requirement that preserves dates/budget; a named/ordinal car reference; a return to an older topic; an English policy question; a verifier/provider outage; and the staff handoff flow. Weekend-only dates, ambiguous numeric dates in either language and foreign currency must ask for clarification while preserving existing filters. Booking/payment/cancellation actions still require their existing explicit confirmations.

Run the backend checks from this repository:

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --no-restore --filter "FullyQualifiedName~Assistant"
```

`AssistantBilingualTests.Real_clients_emit_python_contract_fixture` writes actual sanitized outgoing request bodies to `artifacts/assistant-wire-contract.json`. Python's HTTP contract tests consume the corresponding captured snapshot. The contract limits are 21 history items for plan, understand and complete, and 7 for an agent step; important slot evidence and pending questions travel in state/memory rather than an enlarged history array.

In MoveVN-Python, run its assistant HTTP, bilingual, NLU, retrieval, evaluation and agent tests using the installed project environment. Validate the paired VI/EN evaluation fixture and run the live-output harness against the configured provider using synthetic fixtures; record measured scores and costs before rollout. Offline schema acceptance, fixtures and deterministic tests do **not** establish a measured live model pass rate. PostgreSQL/Mongo integration tests require the existing isolated `ASSISTANT_TEST_DB` and `ASSISTANT_TEST_MONGO` settings; skipped tests are not deployment evidence.

## Reproduce the full isolated backend checks

The self-test infrastructure uses only loopback ports 55438, 55439, 27028 and 18079, disposable Docker databases, and the literal test-only password/token `assistant_test`. It does not use the application's configured production databases or its existing local PostgreSQL on port 5432. From the backend repository after installing the .NET dependencies and starting Docker:

```powershell
docker compose -f artifacts/selftest/compose.yml up -d --wait
docker exec codex-assistant-selftest-mongo-1 mongosh --quiet --eval "try { rs.status().ok } catch (e) { rs.initiate().ok }"
dotnet run --project artifacts/selftest-migrations/MigrationRunner.csproj
& ./artifacts/selftest/RunBackendIsolated.ps1 -Report backend-full-final-verified.trx
```

The script sets process-local test settings; it never edits `.env`. The migration runner is hard-coded to the disposable database on 55439 and must report zero pending migrations. The report is written to `artifacts/selftest/backend-full-final-verified.trx`. Once all checks and optional model probes finish, remove only this infrastructure with `docker compose -f artifacts/selftest/compose.yml down -v`.

Previously dormant integration fixtures required test-only corrections: unique customer IDs instead of an existing owner ID; durable approved vehicles before the real booking admission guard; preserved Npgsql credentials for independent worker connections; `public` in the pgvector test search path; current public-catalog DTOs in mocks; and a charset-free JSON content header for the local Redis REST proxy. Product booking/payment rules were not changed to satisfy these fixtures. The Redis test exercises real SET NX and Lua concurrency against isolated Redis through the REST proxy.

`artifacts/selftest-orchestration/OrchestrationSmoke.csproj` is a separate opt-in actual-HTTP harness: it calls Python planning through `HttpAssistantClient`, while all users, documents and vehicle results are synthetic and stored in memory. It checks VI search dates/budget, an English seven-seat refinement, then explicit transmission rejection and a corrected return date. It waits 30 seconds between turns, never starts the full API or jobs, and enables no booking/payment/cancellation/support mutation tools. Run it against the isolated Python server on 8002 using the matched existing internal key when provider quota permits:

```powershell
dotnet run --project artifacts/selftest-orchestration/OrchestrationSmoke.csproj
```

On this validation run its build passed, but live execution was blocked before any extra calls because all four configured Admin provider keys reached their daily token ceiling. `artifacts/selftest/backend-python-orchestration-smoke.json` records that limitation; the Python quota artifact contains numeric proof without keys. The earlier real C# HTTP probes succeeded for understand (4747 ms under the 6-second cap), pure-policy complete (2532 ms under 10 seconds), and source verification under its unchanged 3-second cap. These probes establish connectivity and bounded behavior, not a completed three-turn or 90% live-quality result.

## Observe each language

Each committed turn writes an `assistant_traces` document with `Tool: "turn.completed"`, `ReplyLocale`, `Outcome`, `ReasonCode`, `ContextLimited`, `LatencyMs`, `Tokens`, and `CreatedAt`. It contains no raw prompt, response or private input. The accepted message separately freezes its UI locale and reply locale. Existing SQL receipt `ResultJson` also includes `replyLocale`, `outcome`, `reasonCode` and `contextLimited` alongside token usage, without adding SQL columns.

Inspect rates and latency separately for `vi` and `en`. Example read-only Mongo aggregation (set the start time for the current deployment stage):

```javascript
db.assistant_traces.aggregate([
  {$match: {Tool: "turn.completed", CreatedAt: {$gte: ISODate("2026-11-11T00:00:00Z")}}},
  {$group: {
    _id: {locale: "$ReplyLocale", status: "$Status", outcome: "$Outcome", reason: "$ReasonCode", contextLimited: "$ContextLimited"},
    turns: {$sum: 1}, meanLatencyMs: {$avg: "$LatencyMs"}, maxLatencyMs: {$max: "$LatencyMs"}, meanTokens: {$avg: "$Tokens"}
  }}
]);
```

Use `LatencyMs` samples per locale to compute p95 in the existing monitoring system; the aggregation's mean/max do not substitute for p95. Monitor `CLARIFY_DATE`, `CLARIFY_WEEKEND`, `CLARIFY_CURRENCY`, `POLICY_UNVERIFIED`, `UNGROUNDED_OUTPUT`, `LOOKUP_UNAVAILABLE`, `AVAILABILITY_UNVERIFIED`, `PAYMENT_UNCONFIRMED`, `BOOKING_UNCONFIRMED`, `CANCELLATION_UNCONFIRMED`, and `SPECIFICATION_UNVERIFIED`, as well as provider error codes. `ContextLimited` is a separate flag, so truncation can be correlated with failures without recording conversation text. Earlier traces lacking `ReplyLocale` belong to an unknown legacy cohort; do not count them as Vietnamese.

## Promotion and rollback

Keep the existing assistant rollout gates and stages **5% → 25% → 50% → 100%**, the offline-validation requirement, minimum stage duration/sample requirements, latency/failure/admission/token-budget gates, and kill switch. This release does not turn the feature on or bypass those checks. Check both language cohorts before increasing a stage; aggregate healthy traffic can hide an English regression. Establish real model-quality results from the paired live-output evaluation before claiming a quality threshold.

If English fallback/error rates rise, a locale stops being honored, or a safety guard regresses, stop increasing traffic and use the existing kill switch/rollback mechanism. Keep Python's additive schema compatibility while rolling back backend or clients. Never relax evidence checks or confirmation requirements to reduce fallback rates.
