# Step 15 — Execution plan validator for ChatAgent runtime

## Why validation was added

The runtime now validates `AgentExecutionPlan` before orchestration so malformed or unsafe plans are rejected early.

This reduces risk from invalid LLM planner output and prevents undefined orchestrator behavior.

## New validation components

Added:

- `IAgentExecutionPlanValidator`
- `AgentExecutionPlanValidator`
- `AgentExecutionPlanValidationResult`

The validator returns:

- `IsValid`
- `Errors`
- `Warnings`
- `NormalizedPlan`

## Validation rules enforced

Minimum structural checks:

- plan must not be null
- plan must contain at least one step
- each step must have unique non-empty `StepId` (after normalization)
- step `Status` must be `Pending` before execution
- step `ToolName` must be non-empty and resolve in `AgentToolRegistry`
- tool must be enabled
- step type must be allowed by that tool metadata (`AllowedStepTypes`)

Ordering checks (strict SQL baseline):

- `GenerateSql` must appear after `FindSchemaContext`
- `ValidateSql` must appear after `GenerateSql`
- `ExecuteSql` must appear after `ValidateSql`
- `SummarizeResult` must not be first and must follow at least one operational step
- repeated step types are rejected conservatively in current runtime

## Plan normalization behavior

Validator normalizes before validation/execution:

- missing step ids -> generated `s{index}`
- step status -> forced to `Pending`
- tool names -> trimmed
- empty/null arguments -> `{}`
- execution timestamps/errors cleared for pre-execution plan

No new steps are invented.

## ChatAgent integration

`ChatAgent` now executes this flow:

1. Build plan via planner
2. Validate via `IAgentExecutionPlanValidator`
3. If invalid:
   - store validation metadata/errors in context
   - return failed `ChatAgentResult`
   - do not call orchestrator
4. If valid:
   - execute normalized validated plan

## LLM planner fallback behavior after validator

`AgentPlanner` now validates LLM plans before accepting them.

If LLM plan fails validation:

- log rejection reasons
- record metadata
- fallback to rule-based planning

Rule-based plans are also validated; if they fail, planner throws a clear failure.

## Tool capability metadata usage

Validation uses tool capability metadata from registry-backed tools:

- tool existence
- tool enabled flag
- `AllowedStepTypes` compatibility

This ties planning safety to runtime tool capabilities.
