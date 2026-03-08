# Step 18 — Runtime safety policy and execution guardrails for ChatAgent

## Why centralized runtime safety policy was added

Tool-local checks (for example SQL guard validation) are necessary but not sufficient for runtime safety.

This step adds a centralized `IAgentRuntimeSafetyPolicy` layer so ChatAgent execution decisions are made with explicit runtime policy before and during orchestration.

## New safety components

Added:

- `IAgentRuntimeSafetyPolicy`
- `AgentRuntimeSafetyPolicy`
- `AgentRuntimeSafetyPolicyResult`

The policy provides reusable checks for:

- plan-level admission
- step/tool-level execution
- SQL execution admission and effective limits

## Configuration keys and defaults

`AgentRuntime:Safety` keys:

- `MaxStepCount` (default `10`)
- `MaxResultRows` (default `200`)
- `DefaultTimeoutSeconds` (default `30`)
- `AllowedToolCategories` (default `ProjectContext`, `Sql`, `Response`)
- `AllowedTools` (default current ChatAgent tool set)

## Plan-level enforcement

Before orchestration starts, ChatAgent applies safety policy to the normalized plan and blocks execution when:

- step count exceeds `MaxStepCount`
- plan uses tools not in `AllowedTools`
- plan uses tools from categories not in `AllowedToolCategories`

If blocked, run result is failed with explicit safety errors.

## Step/tool-level enforcement (defense in depth)

`AgentOrchestrator` evaluates safety policy again for each resolved step/tool right before execution.

If a tool/category is blocked at runtime, step execution fails safely and the run is marked as blocked by safety policy.

## SQL row/timeout guardrails

`ExecuteSqlTool` applies SQL safety policy per execution:

- computes effective row limit and timeout from policy
- re-validates SQL with the effective row limit
- passes limit/timeout intent to SQL execution service
- records effective limits in metadata and logs

`AgentSqlExecutionService` now:

- logs policy timeout as execution intent (executor currently has no native timeout parameter)
- caps returned rows to policy max and marks result truncated when cap is applied

## Allowed vs blocked categories

Currently allowed by default:

- `ProjectContext`
- `Sql`
- `Response`

Reserved categories remain blocked by default until explicitly enabled:

- `PythonData`
- `Ml`
- `Visualization`
- `Export`
- `Automation`

## Safety diagnostics and metadata

Additive runtime diagnostics were added to context/result:

- `SafetyPolicyApplied`
- `EffectiveRowLimit`
- `EffectiveTimeoutSeconds`
- `BlockedBySafetyPolicy`
- `SafetyWarnings`
- `SafetyErrors`

Additive metadata keys include:

- `safety_max_step_count`
- `safety_max_result_rows`
- `safety_timeout_seconds`
- `safety_allowed_tool_count`
- `safety_policy_blocked`

## Risk reduced by this step

This reduces architectural risk of accidental runtime capability expansion (new tools/categories executing without approval) and helps prevent excessive/unbounded execution in ChatAgent flows via explicit global runtime guardrails.
