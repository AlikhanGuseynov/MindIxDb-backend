# Step 16 — Tool result memory and step-output references

## Why structured step memory was added

The runtime previously relied mostly on ad-hoc `Metadata` keys for step results.

This step adds a formal, indexed step-output memory so later steps can reuse prior outputs in a consistent way.

## New step output models

Added:

- `AgentStepOutput`
- `AgentStepOutputReference`
- `AgentOutputKind` conventions

`AgentStepOutput` captures:

- step id/type/tool
- output kind
- serialized payload
- created time
- reusable flag

`AgentStepOutputReference` captures optional plan-declared dependencies on prior outputs.

## Metadata vs StepOutputs

Both now coexist:

- `Metadata` remains for backward compatibility and incremental migration
- `StepOutputs` is the new structured memory layer for reusable artifacts

No existing metadata-based behavior was removed in this step.

## AgentExecutionContext memory additions

`AgentExecutionContext` now has:

- `StepOutputs` ordered list
- `StepOutputIndex` keyed by step id
- `LastStepOutput`

and helper methods to:

- record outputs
- get output by step id
- get latest output by kind
- get latest reusable output

## Orchestrator behavior update

`AgentOrchestrator` now records structured `AgentStepOutput` after each successful step while preserving existing metadata writes.

Output kind mapping currently uses step type conventions:

- DetectIntent -> Intent
- FindSchemaContext -> SchemaContext
- GenerateSql -> GeneratedSql
- ValidateSql -> ValidatedSql
- ExecuteSql -> QueryResult
- SummarizeResult -> FinalResponse

## Step input references in plans

`AgentExecutionStep` now supports optional:

- `InputReferences: List<AgentStepOutputReference>`

Current planners are not required to populate references yet.

## Validator support for references

Plan validator now checks optional references when present:

- source step id must not be empty
- source step must exist in plan
- reference must point to an earlier step (no forward references)

Invalid references reject the plan.

## ChatAgent result exposure

`ChatAgentResult` now includes:

- `StepOutputs`
- `LastStepOutput`
- `ReusableOutputCount`

for debugging and future integration.

## What this unlocks next

This prepares runtime for future multi-tool flows where steps can explicitly consume prior artifacts (sql/result/schema/response) without relying on fragile metadata keys.

## What remains unused for now

- planners do not yet actively emit rich `InputReferences`
- orchestrator does not yet perform dynamic argument injection from references
- metadata path is still primary for some existing compatibility flows
