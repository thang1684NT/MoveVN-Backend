START TRANSACTION;

ALTER TABLE "Payments" ADD contract_version text;

ALTER TABLE "Payments" ADD revision integer NOT NULL DEFAULT 0;

ALTER TABLE "Contracts" ADD revision integer NOT NULL DEFAULT 0;

ALTER TABLE "Bookings" ADD revision integer NOT NULL DEFAULT 0;

UPDATE "Payments" p
SET contract_version = c.version
FROM "Contracts" c
WHERE p.booking_id = c.booking_id
  AND p.type = 'BookingDepositTopUp'
  AND p.contract_version IS NULL
  AND (p.idempotency_key = 'ext_topup_wallet_' || p.booking_id::text || '_' || c.version
       OR p.note LIKE '%(v' || c.version || ')%');

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261006094445_HardenMoneyFlowConcurrency', '8.0.8');

COMMIT;

