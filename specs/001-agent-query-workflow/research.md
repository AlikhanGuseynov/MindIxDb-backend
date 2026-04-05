# Research: Agent Query Workflow

## Decision 1: Keep `ChatMessageProcessor` as the entrypoint and add a feature-flagged runtime switch

- Decision: Preserve `ChatMessageProcessor` as the SignalR-facing entrypoint, but delegate bot-answer generation to either the legacy orchestration path or a new `IAgentOrchestrator` based on `AgentRuntime:UseAgent`.
- Rationale: This keeps `ChatHub`, REST endpoints, message creation, and SignalR event emission stable while allowing the new agent runtime to be rolled out incrementally.
- Alternatives considered:
  - Replace `ChatMessageProcessor` entirely: rejected because it creates unnecessary API/socket risk and duplicates message lifecycle logic.
  - Branch inside controllers or hubs: rejected because orchestration belongs in the Application layer, not transport code.

## Decision 2: Model planning in two layers

- Decision: Split the agent into a high-level SPEC planner and a low-level execution planner. The high-level plan defines ordered analytical goals; each loop iteration then generates or refines the concrete tool action for the active step.
- Rationale: The feature requires both strategic decomposition and iterative correction. Two-level planning fits the current architecture because the existing handlers already operate at a lower execution granularity than the user goal.
- Alternatives considered:
  - Single monolithic plan only: rejected because it reproduces the current one-shot orchestration and does not support meaningful observation-driven refinement.
  - Fully autonomous tool selection without a persistent SPEC: rejected because it weakens traceability and conflicts with the transparency requirement.

## Decision 3: Reuse the current SQL and result stack behind agent tools

- Decision: Wrap the existing AI SQL generation capability, `ISqlExecutor`, and interpretation behavior in agent-tool interfaces: `ISqlGenerationTool`, `ISqlExecutionTool`, and `IResultInterpreter`.
- Rationale: This reuses proven guardrails and minimizes disruption. The agent loop coordinates tools, but the current SQL safety and database-engine handling remain unchanged.
- Alternatives considered:
  - Build a new tool execution stack from scratch: rejected because it duplicates mature logic and increases risk.
  - Let the planner emit executable SQL directly: rejected because planning and dangerous execution should stay separated by validation boundaries.

## Decision 4: Persist plans and observations through existing message artifacts first

- Decision: Reuse `MessageStep`, `MessagePart`, and `TableResult` as the primary execution trace store. Persist plan snapshots, action attempts, and observations as structured JSON in `ArgsJson`/`OutputJson`, using additional step types or metadata conventions instead of introducing new tables immediately.
- Rationale: The feature explicitly prefers backward compatibility and minimal schema churn. Existing UI artifacts already understand ordered steps and parts, so this path preserves observability without a data-model rewrite.
- Alternatives considered:
  - Add a dedicated agent-run persistence schema immediately: rejected for the first increment because it is a larger migration with uncertain client impact.
  - Store trace only in logs: rejected because the feature requires inspectable persisted execution records.

## Decision 5: Use an explicit observer for bounded refinement

- Decision: Introduce `IAgentObserver` to evaluate each tool result and choose one of: continue current plan, refine/replan, finish with answer, or fail terminally.
- Rationale: Observation logic should be isolated from both planning and execution. This keeps stop conditions testable and makes retries/replanning explicit.
- Alternatives considered:
  - Let the orchestrator decide everything inline: rejected because it concentrates too many concerns in one class and becomes difficult to test.
  - Let the planner implicitly decide refinement on every iteration: rejected because it blurs the boundary between strategic planning and result evaluation.

## Decision 6: Bound the loop with deterministic controls

- Decision: Add configuration-driven loop guards such as max iterations, max recoverable failures, and finish conditions tied to confidence/completeness.
- Rationale: The constitution requires controlled failure and deterministic fallback behavior. Bounded loops also protect latency goals and external cost.
- Alternatives considered:
  - Open-ended iterative loop: rejected because it risks runaway behavior and unpredictable cost/latency.
  - Immediate failure on first bad step: rejected because it does not satisfy the recovery/refinement requirements.

## Decision 7: Preserve SignalR compatibility and extend payloads minimally

- Decision: Keep `newMessage`, `updateStatus`, `stepStarted`, `stepCompleted`, `messagePartAdded`, and `updateMessage` unchanged. Any extra agent metadata should live inside existing JSON payload fields or step payloads.
- Rationale: Existing clients already render the current stream of message and step events. Minimal payload extension avoids a coordinated frontend rollout for the first backend iteration.
- Alternatives considered:
  - Introduce new socket event types for agent plans/observations: rejected for the first increment because the trace can be represented within the current step/message model.
  - Hide agent internals entirely from clients: rejected because the feature requires inspectable traceability.

## Decision 8: Test at three layers

- Decision: Add unit tests for planner/orchestrator/observer behavior, tool-wrapper tests for SQL generation/execution flow, and integration tests for end-to-end chat processing with the feature flag enabled.
- Rationale: The new logic is coordination-heavy. It needs focused tests around retries and stop conditions, plus end-to-end verification that the old contract still holds.
- Alternatives considered:
  - Integration tests only: rejected because loop decisions and observation logic are easier to validate deterministically in unit tests.
  - Unit tests only: rejected because backward compatibility with persistence and SignalR artifacts must be validated end to end.
