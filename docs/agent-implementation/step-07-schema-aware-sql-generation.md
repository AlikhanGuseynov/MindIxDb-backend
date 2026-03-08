# Step 07 — Schema-Aware SQL Generation

## What changed

The parallel agent runtime SQL generation path was upgraded from a pure stub keyword mapper to deterministic schema-aware generation.

Added components:

- `IAgentSqlGenerationService`
- `AgentSqlGenerationService`
- `AgentSqlGenerationResult`

`GenerateSqlTool` now delegates SQL creation to `IAgentSqlGenerationService`.

## How real schema context is used

The SQL generation service consumes `AgentExecutionContext` fields loaded earlier by `FindSchemaContextTool`:

- `AvailableTables`
- `AvailableColumns`
- `RelevantTables`
- `RelevantColumns`
- `DatabaseType`
- user message + detected intent context

Generation rules:

1. Prefer `RelevantTables` when present.
2. Otherwise conservatively fallback to available tables.
3. If no usable table exists, fallback to `select 1;`.
4. Always produce read-only SQL and include `limit 10` for table queries.

## Deterministic vs still stubbed

### Deterministic and database-context-based now

- table selection from loaded schema context
- deterministic SQL output
- metadata describing generation mode and used schema elements

### Still stubbed

- SQL validation remains basic
- SQL execution remains stub-only (`ExecuteSqlTool` does not call real DB)
- summarization remains stub
- no joins, aggregations, or advanced analytics generation
- no LLM-based SQL generation yet

## Not supported yet

- multi-table join planning
- advanced column projection optimization
- dialect-specific SQL strategy beyond simple table select
- LLM-assisted reasoning in new runtime SQL generation
