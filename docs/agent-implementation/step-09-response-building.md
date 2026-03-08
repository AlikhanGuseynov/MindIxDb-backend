# Step 09 — Response Building

## What changed in response generation

The parallel agent runtime now has a dedicated deterministic response-building layer:

- `IAgentResponseBuilder`
- `AgentResponseBuilder`
- `AgentResponseResult`

`SummarizeResultTool` was upgraded to use `IAgentResponseBuilder` instead of writing a simple stub summary string.

## How final answers are now built

`AgentResponseBuilder` composes the final answer from real runtime context fields, including:

- user message and intent context
- chat/database context
- relevant/generated tables and columns
- generated and validated SQL
- execution result counts and truncation flags
- query result payload (for compact preview extraction)
- runtime errors

The response builder outputs deterministic text in success or error mode.

## What data is included in the response

`AgentResponseResult` includes:

- `FinalAnswer`
- `SummaryText`
- `IncludedSql`
- `IncludedTables`
- `IncludedColumns`
- `ResultPreview`
- `ResponseMode`
- `Errors`

`SummarizeResultTool` writes `context.FinalAnswer` and response metadata such as:

- `response_mode`
- `response_included_sql`
- `response_row_count`
- `response_table_count`

## Deterministic vs not yet LLM-based

Response generation in this step is fully deterministic and context-driven.

No LLM summarization is used yet in the new runtime.

## What is still not integrated into production flow

The upgraded response path remains inside the parallel runtime only.

It is still not connected to:

- `ChatMessageProcessor`
- SignalR production response flow
- REST controllers production chat flow
