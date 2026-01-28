# Langfuse tracing fix (rooted ai.session + naming + safe payloads)

## Before (current behavior)
- `ai.session` was created as a child of any ambient activity, which could be a long-lived SignalR connection span, so multiple user messages shared a single trace.
- Traces could appear as “Unnamed” because no explicit trace naming metadata was set.
- Payload logging was all-or-nothing (hashing when disabled, raw text when enabled) without redaction.

## After (expected behavior)
- Each user message starts a **new root trace** with `ai.session` as the root span.
- `llm.call` spans remain children of `ai.session`, preserving the step hierarchy.
- Traces are named using `langfuse.trace.name` (also mirrored to `trace.name`) for better discoverability.
- Payloads are redacted when `LogPayloads=true` and fully hashed when `LogPayloads=false`.

## How the root trace is forced
- A new helper `StartRootSessionActivity(...)` starts `ai.session` with **no parent context**, ensuring a new trace ID even if an ambient activity exists.
- Tags are applied immediately (`session.id`, `chat.id`, `user.id`, `message.id`, `session.type`), and naming tags are set at creation time.

## Naming tags used
- **Canonical tag:** `langfuse.trace.name`
- Also set for compatibility: `trace.name`
- `langfuse.session.name` is set to `chat:{chatId}` for grouping by chat.

## LogPayloads and redaction rules
- `LogPayloads=false` (default in production): prompt/output values are **hashed** and never stored as plaintext.
- `LogPayloads=true` (development): prompt/output values are logged **after redaction**:
  - Connection string values (Host/Database/Username/Password/Pwd) are redacted.
  - API keys and bearer tokens are redacted.
  - Long quoted SQL literals are replaced with `[REDACTED]`.

## How to verify in Langfuse UI (5 steps)
1. Run the API with Langfuse keys enabled and send two separate chat messages.
2. In Langfuse → **Traces**, confirm **two distinct trace IDs** appear.
3. Open a trace and verify the root span is `ai.session` and includes `chat.id`, `user.id`, `message.id`.
4. Confirm `langfuse.trace.name` displays a meaningful name (e.g., `chat:{id} msg:{id}`).
5. Check that `llm.call` spans are children of `ai.session` and `llm.step` increments per call.
