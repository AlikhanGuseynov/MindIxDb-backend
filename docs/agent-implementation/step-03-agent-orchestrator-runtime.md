# Step 03 — Agent Orchestrator Runtime

## Purpose

This step introduces the first runnable execution runtime for the new agent architecture.

`AgentOrchestrator` executes an `AgentExecutionPlan` against an `AgentExecutionContext` as a parallel system to the current chat pipeline.

## How execution plans are run

`AgentOrchestrator` receives a plan and context, then executes steps sequentially.

For each step:

1. Mark step as `Running` and set `StartedAt`.
2. Resolve the tool from `AgentToolRegistry` using `ToolName`.
3. Execute the tool with `ArgumentsJson` and the shared context.
4. Store step result into context metadata.
5. Mark step as `Completed` and set `FinishedAt`.

## Relationship between steps and tools

`AgentExecutionStep` defines what to run (`StepType`) and which tool to invoke (`ToolName`).

`AgentToolRegistry` provides dynamic tool lookup by name and returns registered `IAgentTool` implementations.

This keeps plan execution generic and tool-agnostic.

## Error handling strategy

If a step fails:

- step is marked `Failed`,
- `Error` is stored on the step,
- error is appended to `AgentExecutionContext.Errors`,
- failure metadata is written to context,
- plan execution stops immediately.

The orchestrator also emits structured logs for plan start, step start, step success, and step failure.
