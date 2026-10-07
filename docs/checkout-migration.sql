START TRANSACTION;

ALTER TABLE "InspectionReports" ADD actual_return_at timestamp with time zone;

UPDATE "Bookings" AS b
SET returned_at = COALESCE(
    (SELECT MAX(h.created_at) FROM "BookingStatusHistory" h
     WHERE h.booking_id = b.id AND h.to_status = 'Returned'), b.updated_at),
    revision = revision + 1
WHERE b.status = 'Returned' AND b.completed_at IS NULL;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261007003925_HardenCheckoutReturnTime', '8.0.8');

COMMIT;

