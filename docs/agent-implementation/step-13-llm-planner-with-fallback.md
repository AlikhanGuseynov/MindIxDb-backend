# Step 13 — LLM planner with safe fallback

## Planner modes

`AgentRuntime` now supports planner mode configuration:

```json
"AgentRuntime": {
  "UseChatAgent": false,
  "PlannerMode": "RuleBased"
}
```

Supported values:

- `RuleBased`
- `Llm`

Default remains `RuleBased`.

## Planner selection flow

`IAgentPlanner` is now implemented by a selector (`AgentPlanner`) that:

1. Reads `AgentRuntime:PlannerMode`
2. If mode is `Llm`, attempts planning via `ILlmAgentPlanner`
3. If LLM planning fails or returns unusable output, falls back to `RuleBasedAgentPlanner`
4. If mode is `RuleBased`, directly uses `RuleBasedAgentPlanner`

This preserves deterministic safety while enabling smarter planning mode.

## Rule-based planner remains deterministic fallback

The previous deterministic planner behavior was preserved in `RuleBasedAgentPlanner`.

It still produces the fixed SQL-oriented plan:

- DetectIntent
- FindSchemaContext
- GenerateSql
- ValidateSql
- ExecuteSql
- SummarizeResult

## LLM planner prompt contract

`AgentPlanningPromptBuilder` builds a planning prompt that includes:

- user message
- database type
- compact available tables
- compact available columns
- known relevant tables
- allowed step types
- allowed tool names
- strict JSON-only output requirement

Allowed step types:

- DetectIntent
- FindSchemaContext
- GenerateSql
- ValidateSql
- ExecuteSql
- SummarizeResult

Allowed tool names:

- detect_intent
- find_schema_context
- generate_sql
- validate_sql
- execute_sql
- summarize_result

## LLM JSON validation/parsing rules

`LlmAgentPlanner` enforces:

- response must be valid JSON
- `steps` must exist and be an array
- each step must have a known step `type`
- each step must have an allowed `toolName`
- missing/empty step id is auto-generated (`s{index}`)
- step status is always normalized to `Pending`
- malformed/invalid responses throw and trigger fallback

## Fallback behavior

Fallback to `RuleBasedAgentPlanner` happens when:

- planner mode is not `Llm`
- LLM call fails
- LLM returns invalid JSON
- LLM returns unknown step type or tool name
- LLM returns an empty/unusable plan

## Current constraints

LLM planning is intentionally constrained to existing runtime contracts.

This step does not add:

- new step types
- chart planning steps
- execution contract changes

The runtime keeps deterministic fallback behavior as the safety baseline.
