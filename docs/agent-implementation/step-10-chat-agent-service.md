# Step 10 — ChatAgent Top-Level Runtime Service

## What was introduced

This step adds a real top-level runtime coordinator for the parallel agent stack:

- `ChatAgent` (`IChatAgent`) as the runtime entrypoint
- `ChatAgentAppService` (`IChatAgentAppService`) as a lightweight internal application service wrapper
- `ChatAgentResult` for structured runtime output
- `AgentRunStatus` to represent run outcome (`Succeeded`, `Failed`, `Partial`)

## ChatAgent responsibilities

`ChatAgent` is responsible for end-to-end runtime execution:

1. Create `AgentExecutionContext` from `chatId`, `userMessage`, and optional `userId`
2. Build an execution plan via `IAgentPlanner`
3. Execute the plan via `IAgentOrchestrator`
4. Return `ChatAgentResult` containing:
   - plan and context
   - final answer
   - generated/validated SQL
   - query execution summary
   - errors and run status

`ChatAgent` does not replace production chat processing and does not persist message parts/steps.

## ChatAgent vs planner/orchestrator/tools

- Planner: builds the step list.
- Orchestrator: executes steps and updates context.
- Tools/services: do step-specific work (intent/schema/sql/validation/execution/response).
- `ChatAgent`: coordinates the whole run and returns one consolidated result object.

## ChatAgentAppService purpose

`ChatAgentAppService` is the internal application-facing entrypoint for the new runtime.

It gives future integration points (controllers/hubs/background workers) one simple method to call:

- `RunAsync(chatId, userMessage, userId, cancellationToken)`

This keeps direct runtime internals (planner/orchestrator wiring) hidden behind a service boundary.

## Probe update

`AgentRuntimeProbe` now calls `IChatAgentAppService` instead of manually calling planner + orchestrator.

This means probe execution now validates the same top-level runtime entrypoint that future integrations will use.

## Production flow status

Still **not** connected to production flow:

- `ChatMessageProcessor`
- existing `IActionHandler` orchestration
- SignalR runtime response flow
- REST controller chat processing path

These remain unchanged in this step.
