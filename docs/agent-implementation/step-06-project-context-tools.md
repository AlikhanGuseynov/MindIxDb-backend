# Step 06 — Project Context Tools (Database-Backed)

## What was added

This step upgrades the parallel agent runtime with real project/chat/database context loading.

Added components:

- `IAgentProjectContextService`
- `AgentProjectContextService`
- runtime context models:
  - `AgentProjectContextResult`
  - `AgentTableInfo`
  - `AgentColumnInfo`

## How FindSchemaContextTool now works

`FindSchemaContextTool` now performs database-backed context loading using `IAgentProjectContextService`.

Flow:

1. Reads `ChatId` from `AgentExecutionContext`.
2. Loads chat + project + database + table/column snapshot from application DB.
3. Populates runtime context fields:
   - `ProjectId`
   - `DatabaseId`
   - `ChatName`
   - `DatabaseType`
   - `AvailableTables`
   - `AvailableColumns`
4. Applies keyword relevance selection (`orders`, `customers`) to produce:
   - `RelevantTables`
   - `RelevantColumns`
5. Writes metadata:
   - `schema_resolution_mode = "database-backed"`
   - `available_table_count`
   - `available_column_count`
   - `relevant_table_count`

## Data loaded from app database

`AgentProjectContextService` uses `AppDbContext` and loads:

- `Chat` (by `ChatId`)
- chat-linked `ProjectId`
- optional chat-linked `DatabaseId`
- `Chat.Name`
- `Database.Type`
- persisted schema snapshot entities:
  - `Database.Tables`
  - `Table.Columns`

## What remains stubbed

Only project-context loading was upgraded in this step.

The following runtime pieces still run in stub mode:

- `GenerateSqlTool`
- `ValidateSqlTool` (basic checks only)
- `ExecuteSqlTool` (no real DB execution)
- `SummarizeResultTool`

The production chat runtime (`ChatMessageProcessor` + existing handlers) remains unchanged.
