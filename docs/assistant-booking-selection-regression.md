# Budget browse → named vehicle → date selection regression

Reproduction (reference day 2026-11-03, Vietnam):

1. “tôi có 4 triệu muốn thuê xe trong 2 ngày thì có xe gì”
2. Vehicle list includes VinFast VF 9 (public vehicle ID 3).
3. “tôi muốn đặt vf9 ngày 4/11 đến 6/11”

## Verified defect

Before the fix, real public API calls returned ID 3 for `keyword=VF 9`, but zero results for `keyword=vf9`. The repository compared literal catalog text. The new regression test failed for `vf9`, `VF-9`, and `VinFast vf9`, while spaced `VF 9` and the negative case `vf8` behaved correctly.

## Change

- Normalize separators when matching model / brand+model names; preserve publication, location, availability and price restrictions.
- Planner selects the ID from server-provided resource references for a booking request concerning an already displayed car. It keeps date-only metadata separately and does not invent clocks.
- Backend renders a verified selected-car response asking for missing pickup/return times, retains its vehicle card and prefill, and makes no booking mutation or availability/price promise.
- Detail history references retain brand/model names alongside the ID for later turns.

## Verification and limits

- Backend targeted suite: 71 passed, including the previously failing catalog cases, availability consistency and selected-car/date response regression.
- Python planner boundary suite: 73 passed.
- Playwright desktop/mobile: selecting VF9, preserving both date-only days, filling clocks and reaching the confirmation quote with vehicle ID 3. API responses are mocked; no real booking/payment was created.
- Real configured primary model, loaded through the application planner: the first request returned `dailyPriceTo=2000000`; the second returned `vehicles.detail {id:3}`, `intent=CREATE_BOOKING`, and dates `2026-11-04` / `2026-11-06`. Observed generation durations were approximately 1.4–1.6 seconds per call in this small sample. This is not a latency SLO measurement.
- Additional live wording variants stopped on a provider rate limit; they are not counted as successful model evaluations. No provider or admin configuration was changed.
- The API was no longer listening during verification. The active primary model configuration was read using a read-only database transaction; no background server was started. API was built successfully but remains stopped. Restart existing Backend/Python processes to load the updated source. Actual vehicle availability for a specific timed interval remains unverified.
