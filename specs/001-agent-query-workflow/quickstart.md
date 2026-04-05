# Quickstart: Agent Query Workflow

## Goal

Validate the new agent-based runtime end to end while preserving the current chat API and SignalR behavior.

## 1. Configure the runtime

Add the new settings in `MindIxDb/appsettings.json` or an environment-specific override:

```json
{
  "AgentRuntime": {
    "UseAgent": true,
    "MaxIterations": 6,
    "MaxRecoverableFailures": 2,
    "MinConfidenceToFinish": 0.8
  }
}
```

Keep `UseAgent` set to `false` to compare behavior against the legacy orchestration path.

## 2. Implement the Application-layer agent services

Add the following interfaces and implementations under `MindIxDb/src/Application`:

- `IAgentOrchestrator`
- `IAgentPlanner`
- `IAgentObserver`
- `ISqlGenerationTool`
- `ISqlExecutionTool`
- `IResultInterpreter`
- runtime models for `AgentExecutionContext`, `AgentExecutionPlan`, `AgentExecutionStep`, and `AgentRunState`

Register them in `ServiceCollectionExtensions` and inject the orchestrator into `ChatMessageProcessor`.

## 3. Wire the feature flag

Update `ChatMessageProcessor` so that:

1. user and bot messages are still created exactly as today
2. the legacy path remains available
3. the bot execution path is selected by `AgentRuntime:UseAgent`
4. both paths keep using the current `MessageStep`, `MessagePart`, `TableResult`, and SignalR events

## 4. Preserve the execution trace

Ensure agent-enabled runs persist:

- initial high-level plan
- each low-level action attempt
- each observation outcome
- retries or replans
- final answer or terminal failure reason

Represent these through existing persistence primitives first before adding schema changes.

## 5. Validate behavior

Run the test suite:

```powershell
dotnet test .\MindIxDb.sln
```

Then validate manually with `UseAgent=false` and `UseAgent=true`:

1. Ask a simple project-scoped question that should require one SQL query.
2. Ask a question that should require more than one analytical step.
3. Force an empty or invalid intermediate result and confirm the agent retries or replans.
4. Confirm the frontend still receives `newMessage`, step events, message parts, and final `updateMessage`.

## 6. Review rollout readiness

Before rollout, confirm:

- SQL safety still flows through `SqlGuard`
- user/project/database scope is explicit in the agent context
- failure thresholds stop looping deterministically
- final answers are grounded in current-run observations
- logs and persisted steps provide enough traceability to debug failures
