# Conversational rental and booking

Current booking-flow baseline: `backup/assistant-before-chat-booking-20261210` in BE, Python, web and mobile. Implementation: `feat/assistant-chat-booking-flow`. The earlier date-understanding baseline remains at `backup/assistant-before-semantic-booking-20261210`.

Natural booking replies now reach the existing planner (V2) or understanding call (V3). The early booking regex no longer intercepts them. Python proposes a sparse `rentalUpdate`, with separate date/time slots and exact quotes from the latest customer message. BE validates the structured proposal and preserves unchanged slots. Search defaults never count as customer-provided booking clocks.

The active vehicle and editable trip survive unrelated questions. Date-only corrections retain explicitly supplied clocks. A valid semantic update clears obsolete date questions. Web/mobile consume `rentalPeriodIsSnapshot` so removed fields cannot return from older cards. An existing draft also loses any cleared/invalid instant; its quote/version must be refreshed.

V2 and V3 share `AssistantBookingFlowService` to connect a complete booking request to the existing `BookingDraftService`. For delivery, the model proposes address text only. An `addressCard` searches Goong using that text; the customer selects a suggestion and confirms its position. Web shows the existing map; mobile offers a map link. The existing versioned draft PATCH saves the selected coordinates and the chat continues to a live quote. Changing address clears its coordinates; changing dates invalidates the quote while retaining the confirmed location.

The service retains customer authorization, eligibility, date validation, live availability/pricing, version/expiry and idempotency checks. A model cannot confirm a booking: the customer must press the confirmation button, which revalidates the quote. Address selection or quote preparation alone never creates an order. Existing Quick booking remains available.

The conversation's active booking ID is loaded from its actual draft. Status/next-step questions read the customer's owned booking. The next steps are owner approval, deposit, both contract signatures, then handover. Payment, signing and report confirmation stay in their existing booking screens and business APIs. A chat statement cannot mark them complete. The draft confirmation result's compatibility value `PaymentPending` does not mean the real booking has already been approved.

New conversational fields are stored in existing state/draft JSON. No tables, collections, migrations or environment variables are added.

## Deployment and verification

1. Deploy Python before BE, because the new BE consumes `rentalUpdate`. Deploy the corresponding web/mobile protocol changes as well. No database migration or new environment variable is required.
2. Run the Assistant test group and the Python/TypeScript protocol tests. Database-specific tests require isolated PostgreSQL and MongoDB fixtures.
3. With BE runtime-config available, run Python's `scripts/evaluate_assistant_semantic_booking.py --allow-live` for V2 or add `--nlu` for V3 understanding. It sends only synthetic/public transcript questions, never creates bookings and prints no keys. Unit tests mock model responses and do not establish real-model answer quality.
4. Manually test a new and an existing conversation: choose a vehicle, give Vietnamese dates/times, ask a licence question, supply a delivery address, select its location, change only return time, then review availability/price. A changed address must require location selection again; an older action card must not overwrite the newer draft. Confirm only a deliberately selected test booking.
5. Follow the test booking through actual owner approval, deposit, contract signing and handover. Ask for the next step at each status. A statement such as 'I paid' must trigger a lookup rather than change the order. These manual business actions require test accounts and intentionally selected test bookings.

Rollback all affected repositories to their backup branches together if necessary. Do not treat model confidence as booking authorization.
