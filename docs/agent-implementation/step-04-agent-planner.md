# Step 04 — Agent Planner

## Purpose of planner

`AgentPlanner` converts a user request and execution context into an `AgentExecutionPlan`.

It is responsible for creating an ordered list of abstract execution steps before orchestration begins.

## Planner vs orchestrator

- Planner: decides *what* steps should run.
- Orchestrator: executes those steps and manages runtime execution state.

The planner does not execute tools directly.

## Initial rule-based planning strategy

The first planner implementation uses a simple keyword strategy.

If the user message contains keywords such as:

- show
- list
- table
- orders
- customers

The planner builds a SQL-oriented plan with these steps:

1. DetectIntent
2. FindSchemaContext
3. GenerateSql
4. ValidateSql
5. ExecuteSql
6. SummarizeResult

All generated steps start with `Pending` status.

## Future replacement path

The current production chat pipeline still relies on LLM JSON planning in `ChatMessageProcessor`.

This planner runs in parallel and introduces explicit planning contracts that can later replace direct JSON step planning when integrated into the new agent runtime flow.
