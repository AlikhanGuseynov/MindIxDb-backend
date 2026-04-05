# Contract: Chat Agent Runtime Compatibility

## Scope

This contract documents the backend-visible behavior for the new agent runtime while preserving the existing chat API and SignalR contract.

## Transport Compatibility

The following events remain the compatibility surface and must continue to be emitted for agent-enabled runs:

- `newMessage`
- `updateStatus`
- `stepStarted`
- `stepCompleted`
- `messagePartAdded`
- `updateMessage`

No existing event name is removed or renamed in the first implementation increment.

## Runtime Selection

- Configuration key: `AgentRuntime:UseAgent`
- Behavior:
  - `false`: existing orchestration path remains active.
  - `true`: `ChatMessageProcessor` delegates bot-answer generation to `IAgentOrchestrator`.

## Step Persistence Contract

Each concrete agent action still persists through `MessageStep`.

Required invariants:

- `MessageStep.StepId` remains stable within a run.
- `MessageStep.Type` identifies the logical action category.
- `MessageStep.Status` remains one of `Pending | Running | Success | Failed`.
- `ArgsJson` contains the structured request for the step.
- `OutputJson` contains the structured result or observation for the step.

Allowed agent-era `Type` values include existing step types plus agent-specific trace types such as:

- `Plan`
- `ExecuteSql`
- `InterpretResult`
- `Observe`
- `Summarize`
- `Answer`

Clients must continue to treat `Type` as descriptive metadata, not as a closed enum.

## Message Part Contract

User-visible artifacts continue to be emitted through `MessagePart`:

- `Text`
- `Table`
- `Chart`
- `Error`

Compatibility rules:

- Existing `Table` payload shape stays valid.
- Existing `Chart` payload shape stays valid.
- Existing `Text` payload shape stays valid.
- Existing `Error` payload shape stays valid.
- Additional metadata may be embedded inside `PayloadJson`, but existing keys must remain intact.

## Final Answer Contract

- `Message.Answer` must contain either:
  - a direct grounded answer, or
  - an explicit explanation that a reliable answer could not be produced.
- The final answer must be based only on data retrieved and validated during the current run.

## Failure Contract

When the run cannot complete successfully:

- the bot `Message.Status` becomes `Failed`
- the relevant failed `MessageStep` rows remain persisted
- an `Error` message part is emitted for user-visible failure context
- `updateMessage` includes the final message state and accumulated parts

## Traceability Contract

The persisted execution trail for an agent-enabled run must make the following inspectable without requiring log access:

- the current or final high-level plan
- each executed step
- each observation outcome
- retries or replans
- the final stop reason

This trace may be represented through structured `ArgsJson`, `OutputJson`, and `PayloadJson` content rather than new external APIs.
