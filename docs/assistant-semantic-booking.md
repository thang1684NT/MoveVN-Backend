# Conversational rental dates

Baseline: `backup/assistant-before-semantic-booking-20261210` in BE, Python, web and mobile. Implementation: `feat/assistant-semantic-booking`.

Natural booking replies now reach the existing planner (V2) or understanding call (V3). The early booking regex no longer intercepts them. Python proposes a sparse `rentalUpdate`, with separate date/time slots and exact quotes from the latest customer message. BE validates the structured proposal and preserves unchanged slots. Search defaults never count as customer-provided booking clocks.

The active vehicle and editable trip survive unrelated questions. Date-only corrections retain explicitly supplied clocks. A valid semantic update clears obsolete date questions. Web/mobile consume `rentalPeriodIsSnapshot` so removed fields cannot return from older cards. An existing draft also loses any cleared/invalid instant; its quote/version must be refreshed.

For a complete self-pickup booking request, the legacy pipeline can prepare a review using the existing `BookingDraftService`. Delivery still uses the address picker to obtain coordinates. The service retains customer authorization, eligibility, date validation, live availability/pricing, version/expiry and idempotency checks. A model cannot confirm a booking: the customer must press the confirmation button, which revalidates the quote.

## Deployment and verification

1. Deploy Python before BE, because the new BE consumes `rentalUpdate`. Deploy the corresponding web/mobile protocol changes as well. No database migration or new environment variable is required.
2. Run the Assistant test group and the Python/TypeScript protocol tests. Database-specific tests require isolated PostgreSQL and MongoDB fixtures.
3. With BE runtime-config available, run Python's `scripts/evaluate_assistant_semantic_booking.py --allow-live` for a small real-model check. It sends only synthetic/public transcript questions, never creates bookings and prints no keys. Unit tests mock model responses and do not establish real-model answer quality.
4. Manually test a new and an existing conversation: choose a vehicle, give Vietnamese dates/times, ask a licence question, change only return time, clear a time, then review availability/price. Confirm only a deliberately selected test booking. Existing confirmations must become stale after a vehicle/date change.

Rollback all affected repositories to their backup branches together if necessary. Do not treat model confidence as booking authorization.
