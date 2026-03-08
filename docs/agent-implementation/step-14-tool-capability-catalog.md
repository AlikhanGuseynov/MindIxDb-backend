# Step 14 — Tool capability catalog and planner-aware metadata

## Why this was introduced

The agent runtime now has a formal capability metadata layer for tools so the planner can reason over real registered tool capabilities instead of hardcoded lists only.

This prepares the runtime for future tool expansion while preserving current execution constraints.

## New capability components

Added:

- `AgentToolCategory` enum for normalized tool families
- `AgentToolDescriptor` model for planner/runtime-facing capability metadata
- `IAgentToolDescriptorProvider` contract
- `AgentToolDescriptorProvider` implementation based on `AgentToolRegistry`

## Tool metadata now exposed by IAgentTool

`IAgentTool` now exposes structured metadata fields in addition to `Name` and `Description`:

- `Category`
- `Tags`
- `AllowedStepTypes`
- `InputDescription`
- `OutputDescription`
- `InputSchemaJson`
- `IsEnabled`

Existing tools remain backward compatible and now declare metadata explicitly.

## Current categorized tool catalog

Current tool categories:

- **ProjectContext**
  - `detect_intent`
  - `find_schema_context`
- **Sql**
  - `generate_sql`
  - `validate_sql`
  - `execute_sql`
- **Response**
  - `summarize_result`

Each tool now also provides tags and allowed step types for planner visibility.

## AgentToolRegistry and descriptor catalog

`AgentToolRegistry` now supports building descriptor catalogs and filtering by:

- enabled state
- category

`AgentToolDescriptorProvider` uses this registry output and logs count/categories for planner-facing consumption.

## Planner prompt changes

`AgentPlanningPromptBuilder` now includes real runtime tool metadata in the prompt:

- name
- category
- allowed step types
- tags
- description

The prompt still keeps a constrained planning schema and explicitly instructs the LLM not to invent steps/tools.

## Reserved future tool families (not implemented yet)

The metadata system now reserves categories for future expansion:

- `PythonData`
- `Ml`
- `Visualization`
- `Export`
- `Automation`

No concrete tools for these categories are implemented in this step.

## What remains intentionally constrained

Still constrained after this step:

- allowed runtime step types remain unchanged
- planner JSON parser still strictly validates step types/tool names
- orchestrator execution semantics are unchanged
- no dynamic arbitrary tool execution is enabled

This step only adds structured capability modeling and planner metadata awareness.
