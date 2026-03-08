# Step 17 — ChatAgent runtime observability and tracing

## What was added

This step introduces runtime-level observability for the ChatAgent path via a dedicated abstraction:

- `IAgentObservabilityService`
- `AgentObservabilityService`

The service standardizes how the runtime records run/plan/step/tool signals while preserving existing logs and behavior.

## New trace models

Added lightweight models under `Agents/Core/Models`:

- `AgentRunTrace`
- `AgentStepTrace`
- `AgentToolTrace`

These models carry run id, timing, status, and minimal metadata for debugging.

## Reused infrastructure

The implementation reuses existing infrastructure patterns:

- `ILogger` for structured logs
- `System.Diagnostics.ActivitySource` (`MindIxDb.AI`) so events flow into existing OpenTelemetry/Langfuse tracing pipelines

No global observability redesign was introduced.

## Runtime hooks added

Instrumentation hooks were added for:

- ChatAgent run start/end
- planner mode selection and fallback
- plan built and validation
- orchestrator start/end
- step start/end/failure
- tool start/end/failure
- final runtime status and summary

Plan validator now emits richer signals for ordering issues, reference issues, and tool/type mismatches.

## RunId propagation

`AgentExecutionContext` now includes additive runtime identifiers:

- `RunId`
- `PlannerMode`
- `RuntimeMode`

The same `RunId` is propagated through:

- context metadata (`agent_run_id`)
- run/step/tool traces
- ChatAgent result payload
- logs emitted from planner/validator/orchestrator

## ChatAgentResult observability additions

`ChatAgentResult` now exposes lightweight observability fields:

- `RunId`
- `PlannerModeUsed`
- `FallbackUsed`
- `ExecutedStepCount`
- `TraceSummary`
- `StepTraces`
- `ToolTraces`

This keeps runtime introspection debugging-friendly without changing legacy behavior.

## Metadata additions

Additive metadata keys now include:

- `agent_run_id`
- `planner_mode_used`
- `planner_fallback_used`
- `validated_step_count`
- `executed_step_count`
- `last_tool_name`
- `last_tool_category`
- `final_runtime_status`

## Backward compatibility

- Existing logging/tracing and legacy orchestration behavior were not removed.
- This step only adds instrumentation and traceability for the new ChatAgent runtime.
