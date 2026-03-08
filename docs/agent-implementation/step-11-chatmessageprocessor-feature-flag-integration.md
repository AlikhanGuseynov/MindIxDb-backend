# Step 11 — ChatMessageProcessor integration behind feature flag

## Feature flag

A new configuration flag controls runtime selection:

- `AgentRuntime:UseChatAgent`

Default in appsettings:

```json
"AgentRuntime": {
  "UseChatAgent": false
}
```

When `false`, ChatMessageProcessor uses the existing legacy orchestration flow.
When `true`, ChatMessageProcessor routes execution to `IChatAgentAppService`.

## Runtime selection in ChatMessageProcessor

`ChatMessageProcessor.GenerateBotReplyAsync` now keeps existing initial behavior unchanged:

1. persist user message
2. emit `newMessage`
3. create bot placeholder (`Answering`)
4. emit `newMessage`

After that, it selects runtime:

- `UseChatAgent == false` → `GenerateBotReplyLegacyAsync(...)`
- `UseChatAgent == true` → call `IChatAgentAppService.RunAsync(...)`

If ChatAgent runtime throws, or result is considered unusable, it falls back to legacy flow.

## ChatAgentResult -> Message mapping

In ChatAgent-enabled path, mapping is intentionally minimal and backward-compatible:

- `Message.Answer` <- `ChatAgentResult.FinalAnswer` (fallback to `"Готово."`)
- `Message.AiAnswer` <- serialized debug payload with runtime/status/plan/sql/result/errors
- `Message.Query` <- `ValidatedSql ?? GeneratedSql`
- `Message.Status` <- `Failed` when run status is `Failed`, otherwise `Success`
- `Message.ErrorMessage` <- joined `Errors` when failed, otherwise null

`updateMessage` is still emitted through existing pipeline methods.

## Compatibility and fallback behavior

- Legacy orchestration logic remains in place (`GenerateBotReplyLegacyAsync`).
- No existing handler/runtime code was removed.
- SignalR compatibility is preserved with at least:
  - `newMessage` events (unchanged)
  - `updateMessage` event (unchanged)
  - `updateStatus` for ChatAgent runtime start/completion/fallback

## Still legacy-only after this step

The following are still not migrated to the new runtime path:

- legacy `MessageStep` persistence parity
- legacy `MessagePart` parity for all step types
- chart integration parity
- full step-by-step SignalR parity (`stepStarted`, `stepCompleted`, all parts)

This step provides a safe first production entrypoint behind a feature flag with fallback.
