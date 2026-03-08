# Step 05 — Agent Tools (Stub Runtime)

## Tools added

This step introduces the first concrete `IAgentTool` implementations for the parallel agent runtime:

- `DetectIntentTool`
- `FindSchemaContextTool`
- `GenerateSqlTool`
- `ValidateSqlTool`
- `ExecuteSqlTool`
- `SummarizeResultTool`

## Current behavior of each tool

### DetectIntentTool

- reads `AgentExecutionContext.UserMessage`
- assigns `AgentExecutionContext.DetectedIntent`
- stores metadata:
  - `detected_intent`
  - `intent_source = "stub-keyword-detection"`

### FindSchemaContextTool

- does not perform real schema resolution yet
- stores stub metadata:
  - `relevant_tables = []`
  - `relevant_columns = []`
  - `schema_resolution_mode = "stub"`

### GenerateSqlTool

- generates stub SQL from keywords:
  - `orders` -> `select * from orders limit 10;`
  - `customers` -> `select * from customers limit 10;`
  - fallback -> `select 1;`
- writes SQL to `AgentExecutionContext.GeneratedSql`
- sets `generated_sql_source = "stub"`

### ValidateSqlTool

- applies basic validation:
  - SQL must not be empty
  - SQL must start with `select` or `with`
- throws exception when invalid
- on success sets `sql_validation = "passed"`

### ExecuteSqlTool

- runs in stub mode only (no real database call)
- writes:
  - `AgentExecutionContext.QueryResult`
  - `execution_mode = "stub"`
  - `query_result_preview`

### SummarizeResultTool

- creates a final text summary from context
- writes summary to `AgentExecutionContext.FinalAnswer`

## Why stub mode first

Stub mode enables end-to-end execution of planner + orchestrator + tools without changing production chat runtime paths or introducing database coupling in this phase.

## Runtime composition now

The new parallel runtime now executes as:

1. `AgentPlanner` builds `AgentExecutionPlan`
2. `AgentOrchestrator` iterates steps
3. `AgentToolRegistry` resolves concrete `IAgentTool` by `ToolName`
4. tools mutate `AgentExecutionContext`
5. final context contains summary, SQL, and metadata

`AgentRuntimeProbe` is added as an internal verification entry point to run this flow end-to-end from a plain message.
