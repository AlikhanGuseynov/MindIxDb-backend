# Chat memory implementation

## New persistence model
- **Entity/Table**: `ChatSummary` stored in `chat_summaries`.
- **Fields**:
  - `ChatId` (PK, FK → `Chats.Id`)
  - `SummaryText` (required)
  - `UpToMessageCreatedAtUtc` (nullable cursor for last summarized message)
  - `UpdatedAtUtc`

## Summary update flow
1. `ChatMessageProcessor` calls `IChatSummaryService.EnsureUpToDateAsync` before building the orchestration plan prompt.
2. `ChatSummaryService`:
   - Creates an empty `ChatSummary` row if none exists.
   - Loads new chat messages since `UpToMessageCreatedAtUtc` (user `Question` + bot `Answer`, `Status == Success`, chronological order).
   - Uses the last `Chat:SummaryRecentWindow` messages to update the summary (single LLM call, model `Gpt41Mini`).
   - Persists `SummaryText`, `UpToMessageCreatedAtUtc`, and `UpdatedAtUtc`.

## Prompt usage (plan vs handlers)
- **Plan generation** (orchestration prompt): includes summary block when available.
- **Step handlers** (`Explain`, `Summarize`): **do not receive** the chat summary.
- **Answer handler**: unchanged.

## Table token-safety rules for AI handlers
When handlers serialize step results for AI:
- Table payloads are compacted to **columns + preview rows + rowCount + truncated**.
- Preview defaults to 10 rows, each cell is truncated to `maxCharsPerCell` (default 120).
- Large non-table strings are truncated to ~4000 chars with an ellipsis.

## Configuration
`appsettings.json`:
```json
{
  "Chat": {
    "SummaryEnabled": true,
    "SummaryRecentWindow": 12,
    "SummaryMaxChars": 900
  }
}
```
