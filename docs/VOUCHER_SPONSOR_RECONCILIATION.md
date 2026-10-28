# Voucher / sponsor reconciliation (dry run)

Read-only checks for the voucher-quota and platform-sponsorship ledger. Run them
against a **staging copy / read replica** first. Nothing here changes data.

Scope:

- `PromotionUsages` + `Promotions.usage_count` — voucher quota consumption.
- `voucher_claims` — claimed vouchers in the customer wallet.
- `sponsor_obligations` — what the platform owes the owner for a sponsored voucher.
- `sponsor_budget_reservations` / `sponsor_budget_counters` — period budget accounting.

Schema prerequisite: migration `20261027155619_AddPromotionUsageRelease` adds
`is_released`, `released_at`, `release_reason` to `PromotionUsages`. It is
**additive** and is **not** applied by this change. Run these queries *after*
the migration is deployed, otherwise the release queries fail on the missing
column.

Definitions used below:

- **Live usage** = `PromotionUsages.is_released = false`.
- **Dead booking** = `Bookings.status IN ('Cancelled', 'Rejected')`.
- Budget counter `committed` is expected to equal the sum of reservation amounts
  whose status is `Held` or `Committed` (a `Released` reservation frees its amount).

---

## 1. Quota counter vs live usage rows

```sql
SELECT
    p.id,
    p.code,
    p.usage_count,
    COUNT(u.id) FILTER (WHERE u.is_released = false) AS live_usages,
    p.usage_count - COUNT(u.id) FILTER (WHERE u.is_released = false) AS drift
FROM "Promotions" p
LEFT JOIN "PromotionUsages" u ON u.promotion_id = p.id
GROUP BY p.id, p.code, p.usage_count
HAVING p.usage_count <> COUNT(u.id) FILTER (WHERE u.is_released = false)
ORDER BY ABS(p.usage_count - COUNT(u.id) FILTER (WHERE u.is_released = false)) DESC;
```

Interpretation:

- **Before this release** cancelled bookings *deleted* their usage row, so a
  positive `drift` on old promotions is expected history, not corruption. Treat
  as actionable only when `live_usages - usage_count > 0` (over-consumption), or
  when the drift involves usages created after the deploy date.
- After deploy, the counter must always equal `live_usages`.

## 2. Cancelled/rejected bookings that still hold a live voucher usage

These are the bookings that used to leak a quota slot (owner no-show, overlap
cancellation, background jobs).

```sql
SELECT
    b.id            AS booking_id,
    b.booking_code,
    b.status,
    b.cancelled_at,
    u.id            AS usage_id,
    u.promotion_id,
    u.discount_amount,
    u.system_paid_amount
FROM "PromotionUsages" u
JOIN "Bookings" b ON b.id = u.booking_id
WHERE u.is_released = false
  AND b.status IN ('Cancelled', 'Rejected')
ORDER BY b.cancelled_at DESC NULLS LAST;
```

## 3. Released usage whose promotion counter looks wrong

Useful when a release ran but the counter was manually adjusted or restored.

```sql
SELECT
    u.promotion_id,
    COUNT(*)                                     AS released_rows,
    MIN(u.released_at)                           AS first_release,
    MAX(u.released_at)                           AS last_release,
    COUNT(*) FILTER (WHERE u.release_reason IS NULL) AS missing_reason
FROM "PromotionUsages" u
WHERE u.is_released = true
GROUP BY u.promotion_id
HAVING COUNT(*) FILTER (WHERE u.release_reason IS NULL) > 0
ORDER BY released_rows DESC;
```

## 4. Wallet claims still marked used on a dead booking

Customers cannot re-use a voucher while this row stays "used". Expected result
after deploy: zero rows.

```sql
SELECT
    c.id,
    c.customer_id,
    c.promotion_id,
    c.booking_id,
    c.used_at,
    b.status AS booking_status
FROM voucher_claims c
JOIN "Bookings" b ON b.id = c.booking_id
WHERE c.used_at IS NOT NULL
  AND b.status IN ('Cancelled', 'Rejected')
ORDER BY c.used_at DESC;
```

## 5. Claims marked used without a booking reference

```sql
SELECT id, customer_id, promotion_id, used_at
FROM voucher_claims
WHERE used_at IS NOT NULL
  AND booking_id IS NULL;
```

## 6. Sponsor obligations still open for a dead booking

Platform money is reserved but the booking no longer exists. Expected result
after deploy: zero rows (the cancellation finalizer reverses them).

```sql
SELECT
    o.id,
    o.booking_id,
    o.promotion_id,
    o.sponsor_type,
    o.obligated_amount,
    o.status,
    b.status AS booking_status
FROM sponsor_obligations o
JOIN "Bookings" b ON b.id = o.booking_id
WHERE o.status IN ('Pending', 'Eligible', 'OnHold')
  AND b.status IN ('Cancelled', 'Rejected')
ORDER BY o.obligated_amount DESC;
```

`Paid` / `RecoveryPending` rows are intentionally excluded: money already left
the platform and must be handled by the manual recovery flow, not by a bulk
script.

## 7. Budget reservations still Held for a dead booking

```sql
SELECT
    r.id,
    r.period_key,
    r.booking_id,
    r.amount,
    r.status
FROM sponsor_budget_reservations r
JOIN "Bookings" b ON b.id = r.booking_id
WHERE r.status = 'Held'
  AND b.status IN ('Cancelled', 'Rejected')
ORDER BY r.period_key, r.amount DESC;
```

## 8. Period counter vs reservation ledger

```sql
SELECT
    c.period_key,
    c.budget_total,
    c.committed,
    COALESCE(SUM(r.amount) FILTER (WHERE r.status IN ('Held', 'Committed')), 0) AS ledger_amount,
    c.committed - COALESCE(SUM(r.amount) FILTER (WHERE r.status IN ('Held', 'Committed')), 0) AS drift
FROM sponsor_budget_counters c
LEFT JOIN sponsor_budget_reservations r ON r.period_key = c.period_key
GROUP BY c.period_key, c.budget_total, c.committed
HAVING c.committed <> COALESCE(SUM(r.amount) FILTER (WHERE r.status IN ('Held', 'Committed')), 0)
ORDER BY ABS(c.committed - COALESCE(SUM(r.amount) FILTER (WHERE r.status IN ('Held', 'Committed')), 0)) DESC;
```

## 9. Recent attribution sanity check

Totals per promotion, split by bearer, live rows only:

```sql
SELECT
    p.code,
    COUNT(u.id)                     AS live_usages,
    SUM(u.discount_amount)          AS discount_total,
    SUM(u.system_paid_amount)       AS system_share,
    SUM(u.owner_paid_amount)        AS owner_share
FROM "PromotionUsages" u
JOIN "Promotions" p ON p.id = u.promotion_id
WHERE u.is_released = false
GROUP BY p.code
ORDER BY discount_total DESC;
```

`system_paid_amount` is an **attribution annotation**, not proof of a transfer.
Actual cash movement is in `sponsor_obligations` / wallet transactions.

---

## Repairing a finding (manual, no automation)

No repair script is shipped on purpose: the correct action depends on whether
money already moved. General rules:

1. **Live usage on a dead booking** — call the cancellation finalizer for that
   booking (API-level repair job), do not hand-edit `usage_count`.
2. **Counter drift with equal live rows** — the counter is derivable, but confirm
   the cause first (`SELECT ... FOR UPDATE` on the promotion row) before a single
   `UPDATE "Promotions" SET usage_count = <live_usages>`.
3. **Used claim on a dead booking** — clear `used_at`/`booking_id` only if the
   promotion counter was also returned; otherwise the customer gains an extra use.
4. **Open obligation for a dead booking** — reverse through
   `SponsorReversalService` so the channel (cancel vs recovery) is audited.
5. **Held reservation for a dead booking** — release by `idempotency_key`
   through `SponsorBudgetRepository.ReleaseAsync`.

Every manual fix must be recorded in the audit log with the booking id and the
query/result that justified it.
