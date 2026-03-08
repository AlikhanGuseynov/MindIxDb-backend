# Step 02 — Agent Core Abstractions

## What was introduced

This step introduces foundational abstractions for a new ChatAgent architecture without changing the current chat execution pipeline.

Created architecture scaffolding includes:

- `AgentExecutionContext` runtime state container.
- `IAgentStep` execution-step contract.
- `IAgentTool` tool-agnostic contract.
- `AgentToolRegistry` for tool registration and resolution.
- `IAgentPlanner` planning contract.
- `AgentExecutionPlan` plan model.
- `AgentExecutionStep` plan-step model.
- `IAgentOrchestrator` orchestration contract.
- `IChatAgent` high-level chat-agent contract.

## Why these abstractions exist

These abstractions establish explicit contracts for planning, orchestration, tool usage, and shared execution state. They are intended to separate responsibilities that are currently concentrated in the existing chat processing flow.

## Future replacement path

The current `ChatMessageProcessor` remains unchanged in this step.

In future steps, the new abstractions are intended to gradually assume responsibilities currently inside `ChatMessageProcessor`, including:

1. request analysis and plan construction,
2. ordered step execution,
3. tool invocation,
4. context mutation and error tracking,
5. final response assembly.

This step is architecture scaffolding only; no runtime behavior was modified.
