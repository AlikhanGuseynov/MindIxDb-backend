# Step 08 — Real SQL Validation and Execution

## What validation became real

SQL validation in the parallel agent runtime now uses a dedicated runtime service:

- `IAgentSqlValidationService`
- `AgentSqlValidationService`

The validation service reuses existing SQL safety infrastructure via `SqlGuard.EnsureSelectWithLimit`.

This means validation now enforces:

- non-empty SQL,
- read-only `SELECT` / `WITH` shape,
- no forbidden DML/DDL operators,
- single statement safety,
- LIMIT normalization when missing.

`ValidateSqlTool` now calls this service and writes normalized SQL back to context as `ValidatedSql`.

## What execution became real

SQL execution in the parallel agent runtime now uses:

- `IAgentSqlExecutionService`
- `AgentSqlExecutionService`

The execution service reuses existing runtime infrastructure through `ISqlExecutor`.

`ExecuteSqlTool` now executes validated SQL against the real target external database selected by runtime context (`DatabaseId`) and writes result data back into context.

## Existing infrastructure reused

The new runtime wraps and reuses existing components instead of duplicating low-level SQL logic:

- `SqlGuard` for SQL safety/normalization
- `ISqlExecutor` for database execution

## End-to-end SQL path in new runtime

Current parallel runtime SQL path:

1. `GenerateSqlTool` creates deterministic schema-aware SQL.
2. `ValidateSqlTool` validates and normalizes SQL using guard logic.
3. `ExecuteSqlTool` runs SQL through existing executor infrastructure.
4. runtime context is populated with result columns/rows metadata and counts.

## What is still not integrated into production flow

This remains a parallel runtime only.

Not integrated into production chat flow yet:

- `ChatMessageProcessor`
- existing SignalR chat orchestration path
- controllers and hub pipeline

Also still out of scope in this step:

- chart generation in new runtime
- LLM-based planner or SQL generator in new runtime
