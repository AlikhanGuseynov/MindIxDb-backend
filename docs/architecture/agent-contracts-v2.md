# Agent Contracts v2 (StepResult v2)

## 1) Purpose
StepResult v2 introduces an LLM-safe, compact payload that captures result shape, preview data, and quality signals without changing the existing chat pipeline or UI payloads. It is intended for storage in `MessageStep.OutputJson` while keeping v1 contracts intact.

> **Note:** Agent Contracts v1 remain valid, but v1 does not include StepResult v2.

## 2) StepResult v2 Schema
```json
{
  "rowCount": 123,
  "schema": [{ "name": "col1", "type": "text" }],
  "summaryTables": [
    {
      "name": "count",
      "columns": ["rowCount"],
      "rows": [[123]]
    }
  ],
  "previewRows": [["a", 1], ["b", 2]],
  "qualityFlags": ["weakSignal"],
  "dataVolume": "small",
  "llmPayload": {
    "keyFindings": ["..."],
    "metrics": [{ "name": "total", "value": 123 }],
    "notes": ["..."]
  }
}
```

### Field Semantics
- `rowCount`: total rows in the SQL result.
- `schema`: columns with name + type.
- `summaryTables`: optional structured summaries (count, numeric summary, top values).
- `previewRows`: up to 120 rows, sampled for LLM context.
- `qualityFlags`: `empty | weakSignal | ambiguous | error`.
- `dataVolume`: `small | medium | large`.
- `llmPayload`: optional LLM-friendly bullets and metrics (3–7 key findings if present).

## 3) Large Data Policy
**Threshold:** `rowCount > 1000`

If `rowCount > 1000`:
- Full data remains in `TableResult`.
- StepResult v2 includes:
  - `rowCount`
  - `schema`
  - `previewRows` (≤120 rows; head + tail + random sample)
  - `summaryTables`:
    - `count`
    - `numericSummary` (min/max/avg for numeric columns)
    - `topValues` (top values for up to 3–6 categorical columns)
  - `dataVolume = "large"`

If `rowCount ≤ 1000`:
- `dataVolume = "small"` or `"medium"`
- `previewRows` still capped at 120
- `summaryTables` optional

## 4) v1 vs v2
| Aspect | v1 | v2 |
| --- | --- | --- |
| Storage target | `MessageStep.OutputJson` (StepResult v1) | `MessageStep.OutputJson` (StepResult v2) |
| LLM-safe payload | ❌ | ✅ |
| Schema + rowCount | Partial | ✅ |
| Preview rows cap | ❌ | ✅ (≤120) |
| Quality flags | ❌ | ✅ |
| Large data policy | ❌ | ✅ |

## 5) Examples

### Small Dataset
```json
{
  "rowCount": 12,
  "schema": [
    { "name": "month", "type": "text" },
    { "name": "revenue", "type": "numeric" }
  ],
  "previewRows": [
    ["2024-01", 12000],
    ["2024-02", 13500]
  ],
  "qualityFlags": [],
  "dataVolume": "small"
}
```

### Large Dataset (summary-focused)
```json
{
  "rowCount": 15420,
  "schema": [
    { "name": "region", "type": "text" },
    { "name": "amount", "type": "numeric" }
  ],
  "summaryTables": [
    {
      "name": "count",
      "columns": ["rowCount"],
      "rows": [[15420]]
    },
    {
      "name": "numericSummary",
      "columns": ["column", "min", "max", "avg"],
      "rows": [["amount", 1.2, 9800.5, 230.1]]
    },
    {
      "name": "topValues",
      "columns": ["column", "value", "count"],
      "rows": [["region", "EMEA", 5200], ["region", "APAC", 4300]]
    }
  ],
  "previewRows": [
    ["EMEA", 9800.5],
    ["APAC", 8700.1]
  ],
  "qualityFlags": ["weakSignal"],
  "dataVolume": "large"
}
```
