-- Read-only diagnostics AFTER HardenMoneyFlowConcurrency has been applied.
-- Rows are investigation candidates; do not auto-correct financial history.
BEGIN TRANSACTION READ ONLY;

-- Negative balances and duplicate wallets require manual ledger reconciliation.
SELECT id, user_id, balance FROM "Wallets" WHERE balance < 0;
SELECT user_id, COUNT(*) FROM "Wallets" GROUP BY user_id HAVING COUNT(*) > 1;

-- Active reservations must have a matching debit and wallet owner.
SELECT w.id, w.user_id, w.amount, w.status, w.wallet_transaction_id,
       t.amount AS reserved_amount, t.status AS transaction_status
FROM "WithdrawalRequests" w
LEFT JOIN "WalletTransactions" t ON t.id = w.wallet_transaction_id
LEFT JOIN "Wallets" v ON v.id = t.wallet_id
WHERE w.status IN ('Pending', 'Approved', 'NeedsManualReview')
  AND (t.id IS NULL OR v.id IS NULL OR v.user_id <> w.user_id
       OR t.amount <> -w.amount OR t.status <> 'Pending'
       OR t.type NOT IN ('Withdrawal', 'AutoPayout')
       OR v.total_spent < w.amount OR w.amount <= 0);

SELECT user_id, COUNT(*) FROM "WithdrawalRequests"
WHERE status IN ('Pending', 'Approved', 'NeedsManualReview')
GROUP BY user_id HAVING COUNT(*) > 1;

-- Unknown payout outcomes must be compared to PayOS using WD{id}.
SELECT id, user_id, amount, status, external_transaction_ref, processed_at
FROM "WithdrawalRequests"
WHERE status IN ('Approved', 'NeedsManualReview')
ORDER BY processed_at NULLS FIRST, id;

-- Historical automatic bank calls may not have a durable withdrawal.
SELECT t.id, t.reference_id, t.amount, t.status, t.external_reference
FROM "WalletTransactions" t
LEFT JOIN "WithdrawalRequests" w ON w.wallet_transaction_id = t.id
WHERE (t.type = 'AutoPayout' OR t.idempotency_key LIKE 'auto_payout_booking_%')
  AND w.id IS NULL;

-- Unassigned legacy extension payments cannot safely be refunded by version.
SELECT id, booking_id, amount, status, idempotency_key
FROM "Payments"
WHERE type = 'BookingDepositTopUp' AND contract_version IS NULL
  AND status IN ('Pending', 'Paid', 'PartiallyRefunded');

-- Invalid held balances, including closed bookings still carrying escrow.
SELECT id, booking_code, status, escrow_status, escrow_amount, escrow_settled_at
FROM "Bookings"
WHERE escrow_amount < 0
   OR (escrow_status = 'Held' AND (escrow_amount <= 0 OR escrow_settled_at IS NOT NULL
       OR status IN ('Cancelled', 'Rejected')));

-- Receipt/escrow disagreement requires checking refunds and legacy payments.
WITH receipts AS (
    SELECT booking_id, SUM(amount - COALESCE(refunded_amount, 0)) AS net_paid
    FROM "Payments"
    WHERE type IN ('BookingDeposit', 'BookingDepositTopUp')
      AND status IN ('Paid', 'PartiallyRefunded')
    GROUP BY booking_id
)
SELECT b.id, b.booking_code, b.escrow_amount, COALESCE(r.net_paid, 0) AS net_paid
FROM "Bookings" b LEFT JOIN receipts r ON r.booking_id = b.id
WHERE b.escrow_status = 'Held' AND b.escrow_settled_at IS NULL
  AND b.escrow_amount <> COALESCE(r.net_paid, 0);

ROLLBACK;
