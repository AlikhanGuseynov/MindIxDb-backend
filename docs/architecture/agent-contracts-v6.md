# Agent Contracts v6 (FinalCheck completion layer)

## What v6 Adds (vs v5)
- A deterministic **FinalCheck** layer that evaluates DoneCriteria and produces a completion status.
- Evidence-based finalization without using LLM.
- Final answer generation tied to FinalCheck status (COMPLETE / PARTIAL / BLOCKED).

## FinalCheck Contract
```json
{
  "status": "COMPLETE | PARTIAL | BLOCKED",
  "completedCriteria": ["string"],
  "incompleteCriteria": ["string"],
  "blockers": ["optional string"],
  "evidence": ["optional short bullets"],
  "generatedAtUtc": "2024-06-01T10:10:00Z"
}
```

## Status Rules
**COMPLETE** if:
- all DoneCriteria are completed,
- no blockers,
- execution reaches the logical end of the plan.

**PARTIAL** if:
- some DoneCriteria are completed,
- execution ended intentionally (STOP / limits),
- results still have value.

**BLOCKED** if:
- missing data or errors prevent completion,
- execution stopped due to errors or access limitations.

## DoneCriteria Evaluation
Deterministic evaluation uses:
- `StepResultV2.llmPayload.keyFindings`
- metrics and schema evidence
- rowCount presence

Each criterion is marked as completed or incomplete with a reason.

## Evidence-Based Confirmation
FinalCheck evidence contains 3–6 short facts with step references, e.g.:
- Rows present in step s2 (rowCount=120)
- Top value EMEA in step s3

This avoids raw data while keeping results auditable.

## End-to-End Example
**Goal**
```json
{ "text": "Explain Q1 revenue drivers." }
```

**Plan (+ replans)**
```json
{ "steps": [{ "stepId": "s1", "type": "ExecuteSql" }, { "stepId": "s2", "type": "Summarize" }] }
```

**ASK_USER**
```json
{ "decision": "ASK_USER", "reason": "ambiguous", "triggerStepId": "s1" }
```

**StepResults**
```json
[
  { "stepId": "s1", "rowCount": 120, "qualityFlags": [] },
  { "stepId": "s2", "rowCount": 0, "qualityFlags": [] }
]
```

**FinalCheck**
```json
{
  "status": "PARTIAL",
  "completedCriteria": ["Identify top drivers"],
  "incompleteCriteria": ["Explain limitations"],
  "evidence": ["Rows present in step s1 (rowCount=120)"],
  "generatedAtUtc": "2024-06-01T10:10:00Z"
}
```

**Final Answer**
```
Задача выполнена частично. Некоторые критерии не подтверждены.
```

## Versioning & Compatibility
- **v1:** intent + plan contracts.
- **v2:** StepResult v2 (LLM-safe + large-data policy).
- **v3:** Controller decision layer.
- **v4:** REPLAN mechanics (diff-based plan mutation).
- **v5:** ASK_USER interactive clarification.
- **v6:** FinalCheck completion layer.

**Status:** v6 is **current**. v1–v5 remain valid but incomplete in isolation.
