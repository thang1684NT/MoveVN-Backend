# Live assistant latency probe

This localhost-only harness runs the production `AssistantService`,
`AssistantProcessor`, NLU client, `AgentOrchestrator`, tool registry, public
vehicle service, pricing, Python search, and configured AI providers.

Conversation documents, receipts, traces, notifications and the synthetic user
stay in memory. Catalog, policy snapshots and AI configuration are read from the
configured PostgreSQL database with `default_transaction_read_only=on`. It starts
no application workers, migrations, seeding, email or push delivery.

From the backend root:

```powershell
dotnet run --project tools/AssistantLatencyProbe --no-launch-profile
```

From the Python root, in separate terminals:

```powershell
.\.venv\Scripts\python.exe -m uvicorn app.main:app --host 127.0.0.1 --port 8001
.\.venv\Scripts\python.exe -X utf8 scripts/check_chatbot_live_latency.py --repeat 2
```

The probe binds `127.0.0.1:5171`; Python and backend `.env` files must agree on
internal keys and service URLs. Never print the runtime-config response: it
contains provider credentials. The runtime-config route requires the internal
API key. This harness is for local measurement and must not be deployed.

`totalMs` measures sending and synchronously processing one turn, including
final backend validation and in-memory conversation persistence. `httpSeconds`
also includes scenario setup (DI, policy snapshot read and conversation creation).
Both exclude the production worker queue, Mongo/Redis storage, client network,
SignalR and rendering. They are not phone-to-screen production latency.

Each record retains status, error/reason, reply, filters, model calls and Python
HTTP stage durations. A fast error or partial reply is not a successful response.
The Python runner saves artifacts after every scenario; interrupted runs remain
inspectable. `--baseline` only restores the first planner call, not a historical
checkout, and should not be interpreted as a controlled comparison under varying
provider quotas. Live runs consume provider quota.

For a broader dialogue benchmark, run from the Python root:

```powershell
.\.venv\Scripts\python.exe -X utf8 scripts/benchmark_chatbot_diverse.py --pace 10 --output artifacts/chatbot-diverse-live.json
```

This runs 26 synthetic scenarios / 32 turns: Vietnamese/English, unaccented and
colloquial input, explicit and ambiguous dates, preferences, policies, mixed
topics and six follow-up dialogues. JSON and Markdown artifacts are saved after
each scenario. `--cases` selects scenario IDs; `--repeat` repeats without silently
retrying failed turns. Pacing changes quota pressure and must be disclosed when
comparing runs.

Quality gates check actual filters, reply locale, citations, required lookups,
hard constraints on cards, explicit clearing and missing turns. They are not a
human semantic accuracy score. Fast failures and partial replies never pass the
quality/speed gate. Social turns are excluded from substantive latency, and HTTP
stage summaries explicitly include failures. Nearest-rank p95 on small samples
is descriptive only. Inspect the full reply and outcome in JSON for each failure.

Run the robustness suite from the Python root with the same two services:

```powershell
.\.venv\Scripts\python.exe -X utf8 scripts/benchmark_chatbot_resilience.py --pace 15
```

The suite covers invalid/hidden characters, Unicode/emoji, ambiguous references,
invalid dates and numbers, corrections across turns, policy questions, off-topic
messages and synthetic prompt/tool impersonation. The probe records expected
validation rejections and continues in the same conversation so the following
message can demonstrate recovery. Unexpected exceptions remain failed turns.
Both service health endpoints are checked after every scenario. Reply completion,
expected rejection, follow-up completion and quality gates are reported separately;
an alive service or a safe partial answer does not prove the question was answered.
Use `--cases` and a separate `--output` for explicit rechecks; preserve the first
run, including quota failures. The suite consumes live provider quota. Pacing is
not a guarantee against daily/token limits. Automated malformed-provider and
concurrent-request tests in `tests/test_chatbot_resilience.py` use mocked AI.
