# Step 19 — Extensible tool runtime layer (multi-tool architecture)

## Why tool execution abstraction was added

Before this step, `AgentOrchestrator` resolved tools and executed them directly.

That tightly coupled orchestration logic with tool invocation details and made future execution backends (Python/ML/external) harder to add without changing core runtime classes.

This step introduces a dedicated tool execution adapter:

- `IAgentToolExecutor`
- `AgentToolExecutor`

So the runtime flow is now:

`Orchestrator -> ToolExecutor -> Tool implementation`

## Separation of concerns

### Orchestrator

Now focuses on:

- step lifecycle/status management
- request creation for tool execution
- recording structured step outputs
- handling step-level failures

### ToolExecutor

Now owns:

- resolving tool from registry
- checking tool enabled state
- applying safety policy at execution point
- invoking tool and measuring duration
- emitting tool observability traces
- returning normalized execution result (`AgentToolExecutionResult`)

## New execution models

Added:

- `AgentToolExecutionRequest`
- `AgentToolExecutionResult`

These decouple runtime execution contract from direct `IAgentTool` calls.

## Category-based executor routing

`AgentToolExecutor` now routes execution through category switch points.

Current behavior:

- all categories execute via local path

Future behavior (without changing orchestrator/validator contracts):

- `ProjectContext` -> local runtime
- `Sql` -> SQL runtime path
- `PythonData` -> python runtime adapter
- `Ml` -> ML service adapter
- `Visualization` -> visualization adapter
- `Export` -> export adapter
- `Automation` -> automation adapter

## Safety and observability integration

Tool execution now centralizes:

- safety checks (`IAgentRuntimeSafetyPolicy`)
- tool start/end/failure tracing (`IAgentObservabilityService`)
- tool duration metrics

Orchestrator keeps a lightweight safety gate as additional defense-in-depth.

## Backward compatibility

- Existing tool interfaces remain unchanged (`IAgentTool`).
- Existing SQL and response tools remain in place.
- No new tool families are enabled in this step.
- Planner/orchestrator/validator external contracts stay compatible while internal execution becomes extensible.
