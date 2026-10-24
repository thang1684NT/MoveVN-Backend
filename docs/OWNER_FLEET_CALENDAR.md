# Owner fleet calendar API

`GET /api/owner/calendar` is an authenticated, Owner-only, read-only timeline. It derives tenant identity from the current user and requires ownership of both the vehicle and any returned booking. No migration is required.

Parameters: inclusive `fromDate`/`toDate` (2000–2100, maximum 62 days), `keyword` (name/license plate, maximum 100 characters), `vehicleType` (`Car` or `Motorbike`), `state` (Available/Rented/Reserved/Pending/Preparing/Blocked/Unavailable/Overdue), `page` (1–100000), `pageSize` (1–50).

Summary reflects the current time of the response, within name/type filters, independent of displayed dates, state filtering and paging. Upcoming pickup/return counters count applicable bookings in `[now,now+24h)`. Overdue handovers are a separate state and are not included in the Rented or future-return counters.

Timeline days use Vietnam time; intervals are half-open. Blocked date end is inclusive. Active and finished bookings are shown separately. Earlier actual check-in and actual checkout timestamps are used where available. Finished records without actual checkout time disclose that their planned return is an estimate. Outstanding handovers that exceed the scheduled return are operational warnings, not automatic penalties or violations. Post-return preparation is only a plan while the booking is still active.

Only compact owned vehicle/booking timing records are projected; no customer PII, documents or financial details are returned. Reads run in a consistent relational snapshot. The interface never modifies rental availability, booking state, money or blocked dates.

Test with isolated SQLite and TestServer without interrupting a running API:

```powershell
dotnet test tests/MoveVN.Tests/MoveVN.Tests.csproj --artifacts-path "$env:TEMP\movevn-owner-calendar-build" --filter "FullyQualifiedName~OwnerCalendarTests|FullyQualifiedName~OwnerAnalyticsTests"
```

Restart the backend to load the new controller/service when manually testing with the matching web feature branch.
