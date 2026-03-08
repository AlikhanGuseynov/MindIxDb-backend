# Step 12 — MessageStep/MessagePart compatibility for ChatAgent runtime

## What was added

When `AgentRuntime:UseChatAgent` is enabled and ChatAgent path is selected in `ChatMessageProcessor`, the processor now also persists frontend-compatible artifacts:

- `MessageStep` rows from `ChatAgentResult.Plan`
- `MessagePart` rows for final text/error and table output
- `TableResult` rows for tabular query output

This is implemented as a compatibility bridge and does not remove legacy behavior.

## MessageStep mapping from AgentExecutionStep

`ChatMessageProcessor` now maps each `AgentExecutionStep` to existing `MessageStep` fields:

- `StepId` <- `AgentExecutionStep.StepId`
- `Type` <- `AgentExecutionStep.StepType.ToString()`
- `ArgsJson` <- `AgentExecutionStep.ArgumentsJson` (fallback `{}`)
- `OutputJson` <- serialized metadata step result when present, otherwise minimal fallback payload
- `Status` <- mapped from `AgentStepStatus`:
  - `Completed -> Success`
  - `Failed -> Failed`
  - `Running -> Running`
  - `Pending -> Pending`
- `StartedAt` <- `AgentExecutionStep.StartedAt` (fallback bot message created time)
- `FinishedAt` <- `AgentExecutionStep.FinishedAt`
- `Error` <- `AgentExecutionStep.Error`

If plan/steps are missing, persistence is skipped safely with logs.

## MessagePart mapping for ChatAgent path

The ChatAgent path now creates compatibility parts:

1. **Text** part (or Error part fallback)
   - Text payload from `ChatAgentResult.FinalAnswer`
   - If final answer is missing and there are errors, creates an `Error` part with joined errors

2. **Table** part
   - Created when query result + columns are available
   - Uses compatibility payload shape aligned with legacy frontend expectation:
     - `stepId`
     - `title`
     - `columns`
     - `tableRef { resultId, preview, previewLimit, rowCount, truncated }`

## TableResult persistence in ChatAgent path

For tabular query output from ChatAgent runtime, `TableResult` is now persisted with existing schema style:

- `MessageId`, `ChatId`
- `ProjectId`, `DatabaseId`
- `StepId`
- `ColumnsJson`, `RowsJson`
- `RowCount`, `Truncated`
- `CreatedAt`, `ExpiresAt`

A compact preview is then used inside `MessagePart` table payload.

## SignalR compatibility achieved

For ChatAgent runtime path, compatibility now includes:

- `messagePartAdded` for created Text/Error/Table parts (existing add-and-emit path)
- `updateMessage` after message update
- `updateStatus` for runtime start/completion/fallback (from previous step)

## Remaining parity gaps vs legacy runtime

Still not fully matched in this step:

- full per-step `stepStarted`/`stepCompleted` parity for ChatAgent-generated steps
- full parity for all nuanced legacy `OutputJson`/tool-specific payload semantics
- chart part parity for ChatAgent path
- complete one-to-one legacy event timeline

This step intentionally focuses on persisted artifact compatibility with minimal-risk integration.
