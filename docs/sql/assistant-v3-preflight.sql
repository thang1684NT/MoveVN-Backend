-- Read-only preflight for 20261027052603_AssistantV3DurabilityAndPolicyRevisions.
-- Run on the explicitly reviewed target; stop on every error (psql -v ON_ERROR_STOP=1).
-- This file neither applies migrations nor changes bookings, payments or CMS data.
-- A successful preflight does not reserve availability: pause competing writers before upgrade.
BEGIN READ ONLY;
SET LOCAL statement_timeout = '30s';
SET LOCAL lock_timeout = '5s';

DO $$
BEGIN
    IF to_regclass('"__EFMigrationsHistory"') IS NULL THEN
        RAISE EXCEPTION 'Missing EF migration history; reconcile the existing schema before V3';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM "__EFMigrationsHistory"
        WHERE "MigrationId" = '20261025160143_AddVehicleAvailabilityAlerts') THEN
        RAISE EXCEPTION 'Required predecessor migration 20261025160143_AddVehicleAvailabilityAlerts is missing';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_available_extensions WHERE name='btree_gist') THEN
        RAISE EXCEPTION 'btree_gist is unavailable on this PostgreSQL server';
    END IF;
    IF EXISTS (SELECT 1 FROM "Bookings"
        WHERE status IN ('DepositPaid','Confirmed','InProgress','Returning')
          AND (end_date <= start_date OR NOT isfinite(start_date) OR NOT isfinite(end_date))) THEN
        RAISE EXCEPTION 'Invalid committed booking dates: review them before installing the guard';
    END IF;
    IF EXISTS (SELECT 1 FROM "Bookings" a JOIN "Bookings" b ON a.vehicle_id=b.vehicle_id AND a.id<b.id
        WHERE a.status IN ('DepositPaid','Confirmed','InProgress','Returning')
          AND b.status IN ('DepositPaid','Confirmed','InProgress','Returning')
          AND tstzrange(a.start_date,a.end_date+interval '60 minutes','[)')
           && tstzrange(b.start_date,b.end_date+interval '60 minutes','[)')) THEN
        RAISE EXCEPTION 'Conflicting committed booking schedules: manual business remediation is required; do not cancel paid bookings automatically';
    END IF;
    IF EXISTS (SELECT 1 FROM "Payments" WHERE idempotency_key LIKE 'assistant:%'
        GROUP BY idempotency_key HAVING count(*)>1) THEN
        RAISE EXCEPTION 'Duplicate assistant payment operation keys: reconcile before adding the unique index';
    END IF;
END $$;

SELECT "MigrationId" AS latest_applied_migration FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;
SELECT EXISTS (SELECT 1 FROM "__EFMigrationsHistory"
    WHERE "MigrationId"='20261027052603_AssistantV3DurabilityAndPolicyRevisions') AS v3_already_applied;
SELECT count(*) AS committed_bookings FROM "Bookings"
    WHERE status IN ('DepositPaid','Confirmed','InProgress','Returning');
SELECT e.name, e.installed_version IS NOT NULL AS installed, e.default_version
    FROM pg_available_extensions e WHERE e.name='btree_gist';
SELECT count(*) AS active_booking_relation_locks FROM pg_locks
    WHERE relation=to_regclass('"Bookings"') AND granted AND pid<>pg_backend_pid();
COMMIT;

-- Before applying the separately reviewed upgrade:
-- 1. Take a verified database backup and preserve the shared Data Protection key ring.
-- 2. Enable assistant storage maintenance; pause all booking/payment/CMS writers and drain workers.
-- 3. Re-run this preflight. Its successful result is a point-in-time observation, not a lock.
-- 4. Apply assistant-v3-upgrade.sql with ON_ERROR_STOP=1 and a bounded lock_timeout.
--    The migration takes ACCESS EXCLUSIVE on Bookings and repeats its conflict check in-transaction.
-- 5. Verify migration history, guard constraints/triggers, /health/assistant and a controlled smoke test.
-- 6. Keep V3 rollout disabled until all offline and promotion gates in ASSISTANT_V3.md pass.
