# Step 20 — Production runtime finalization (ChatAgent primary)

## What changed in this step

ChatAgent is now the **default primary runtime** for production chat processing.

Legacy orchestration remains in the codebase, but only as a controlled fallback/escape hatch.

## Default runtime switch

`AgentRuntime:UseChatAgent` default is now `true` in:

- `appsettings.json`
- `appsettings.Development.json`

The feature flag is intentionally retained for one final rollback phase.

## ChatMessageProcessor final role

`ChatMessageProcessor` now clearly performs:

1. user message persistence
2. bot placeholder creation + `newMessage`
3. ChatAgent primary runtime invocation
4. compatibility artifact persistence (`MessageStep`, `MessagePart`, `TableResult`)
5. SignalR update flow (`updateStatus`, `messagePartAdded`, `updateMessage`)
6. legacy fallback execution only when needed

## Legacy runtime status

Legacy runtime is fallback-only and used when:

- feature flag explicitly disables ChatAgent
- ChatAgent result is unusable
- ChatAgent throws a catastrophic runtime exception

Fallback path is isolated behind `RunLegacyRuntimeFallbackAsync(...)`.

## Migration diagnostics metadata

Runtime diagnostics are now emitted additively via status/log/activity tags:

- `runtime.primary = chat_agent`
- `runtime.final = chat_agent|legacy`
- `runtime.fallback_used = true|false`
- `runtime.legacy_reason = ...` (when fallback occurs)

ChatAgent primary result payload (`Message.AiAnswer`) also includes:

- `runtime_primary`
- `runtime_final`
- `runtime_fallback_used`
- `runtime_legacy_reason`

## Production behavior covered by ChatAgent

Primary ChatAgent path now covers:

- bot message mapping (`Answer`, `AiAnswer`, `Query`, `Status`, `ErrorMessage`)
- compatibility step persistence
- compatibility message part persistence (Text/Error/Table)
- table artifact persistence (`TableResult`)
- SignalR emissions via existing helper flow

## Remaining non-blocking parity gaps

- Legacy `BuildChart` parity in ChatAgent compatibility payloads is still intentionally limited.
- Legacy runtime still exists for final rollback window and can be removed later when operational confidence is complete.

## Rollout / rollback strategy

- **Rollout**: keep `AgentRuntime:UseChatAgent=true` (default), monitor runtime/fallback diagnostics.
- **Rollback**: set `AgentRuntime:UseChatAgent=false` to force legacy runtime.
- **Future cleanup**: remove fallback code only after sustained stability and no rollback need.
