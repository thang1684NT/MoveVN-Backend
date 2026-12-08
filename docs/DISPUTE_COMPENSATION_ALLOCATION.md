# Dispute compensation allocation

A decision may now include the total disputed cost and the responsibility of each party. The server calculates the transfer amount from these fields and returns the allocation in list/detail responses. Legacy amount-only requests retain their existing behavior.

Apply `20261207000100_AddDisputeCompensationAllocation` before deploying this backend. The migration adds three nullable columns to `Disputes`; it does not backfill or change existing decisions. Apply it directly with Entity Framework; no separate SQL file is maintained.

Applied directly on 2026-12-07 to the database configured by the backend `.env`, as requested. A read-only schema check confirmed the migration history entry and all three nullable columns with their expected precision/scale. The application database has no pending migrations.

```json
{
  "resolution": "The customer bears 70% of the repair cost and the owner bears 30%.",
  "compensationDirection": "CustomerPaysOwner",
  "settlementMethod": "ExternalOnly",
  "compensationTotalAmount": 1000001,
  "customerResponsibilityPercent": 70,
  "ownerResponsibilityPercent": 30,
  "compensationAmount": 700001,
  "updatedAt": "2026-12-07T03:00:00Z"
}
```

When any allocation field is present, all three are required. The total must be whole VND between 0 and 1,000,000,000,000; each percentage must be between 0 and 100 with at most two decimal places, and the percentages must add to 100. `NoCompensation` accepts no allocation fields.

The customer's share is rounded to whole VND with midpoint rounding away from zero. The owner bears the exact remainder. For `CustomerPaysOwner`, the external amount equals the customer's share; for `OwnerRefundsCustomer`, it equals the owner's share. The server recalculates `compensationAmount` even if the client sends a different value. New allocations are stored on the dispute and included in the decision audit.

Staff and Admin must explicitly receive a case before submitting a decision or requesting evidence. Traffic fine verification, rejection and proof review apply the same rule; Admin closure also requires reception. Admin reception is recorded by the existing `DisputeInvestigating` audit for that actor, so escalation or the `AdminManaged` flag alone does not unlock handling. Reception preserves the original assigned staff, active evidence requests and decisions awaiting party confirmation. Repeated reception by the same Admin does not write another audit or send duplicate notifications. Existing assigned staff investigations retain their workflow.

Dispute inspection responses now include `photoCategory`, so the web interface can compare the same recorded angle at pickup and return. Legacy unclassified photos remain available.

Validation: **234 passed, 1 skipped** in the dispute/traffic-fine subset. Tests cover whole-VND rounding, boundary percentages, invalid totals, legacy requests, persistence through the repository, Staff/Admin reception, actor-specific Admin audits, preserved evidence requests, idempotent reception, traffic fine verification/rejection/proof review, photo categories and offline PostgreSQL migration SQL. The skipped test requires an isolated PostgreSQL concurrency setup. Unit tests use isolated fixtures; the application migration was applied separately with Entity Framework.
