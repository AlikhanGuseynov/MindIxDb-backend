# Agent Contracts v4 (REPLAN mechanics)

## What v4 Adds (vs v3)
- Real **REPLAN mechanics**: ControllerDecision(REPLAN) now mutates the Plan.
- PlanHistory is used as a **diff-log** of immutable PlanOp operations (no snapshots).
- Execution continues on the updated plan with guardrails (max 2 replans).

## REPLAN Flow
**Goal → Plan → Step → StepResult v2 → Controller → ReplanStrategy → PlanMutator → PlanHistory → Plan**

1. Controller returns **REPLAN**.
2. ReplanStrategyV1 generates 1–3 PlanOps.
3. PlanMutator applies each op to a cloned plan.
4. PlanHistory appends ops (audit log).
5. Execution continues on the updated plan.

## PlanOp Types (diff-based)
All operations are immutable and append-only in PlanHistory.

### addStep
```json
{
  "opId": "uuid",
  "type": "addStep",
  "triggerStepId": "s2",
  "reason": "weakSignal",
  "payload": {
    "afterStepId": "s2",
    "step": {
      "stepId": "drill1",
      "type": "ExecuteSql",
      "title": "Drill-down by dimension",
      "intent": "Fetch more detailed data",
      "expectedOutput": "table",
      "status": "pending",
      "dependsOn": ["s2"]
    }
  },
  "timestampUtc": "2024-06-01T10:00:00Z"
}
```

### replaceStep
```json
{
  "opId": "uuid",
  "type": "replaceStep",
  "triggerStepId": "s3",
  "reason": "clarify",
  "payload": {
    "targetStepId": "s3",
    "step": {
      "stepId": "s3",
      "type": "Explain",
      "title": "Clarify results",
      "intent": "Explain the output",
      "expectedOutput": "text",
      "status": "pending"
    }
  },
  "timestampUtc": "2024-06-01T10:02:00Z"
}
```

### skipStep
```json
{
  "opId": "uuid",
  "type": "skipStep",
  "triggerStepId": "s4",
  "reason": "redundant",
  "payload": {
    "targetStepId": "s4"
  },
  "timestampUtc": "2024-06-01T10:03:00Z"
}
```

### updateExpectedOutput
```json
{
  "opId": "uuid",
  "type": "updateExpectedOutput",
  "triggerStepId": "s1",
  "reason": "large_without_summary",
  "payload": {
    "targetStepId": "s1",
    "expectedOutput": "summary"
  },
  "timestampUtc": "2024-06-01T10:04:00Z"
}
```

## PlanHistory as Diff Log
- PlanHistory stores **only ops**, not full snapshots.
- This keeps audit trails compact and allows replay to reconstruct plan changes.

## Safety & Guards
- **Max replans per message: 2**.
- If exceeded → ControllerDecision = STOP with reason `replanning_limit`.
- Replan errors emit `MessagePart(Error)` and stop further execution.
- UI/SignalR payloads are unchanged.
- **No LLM** and **no SQL generation** during replanning (new SQL steps are placeholders).

## Example Scenario
### Initial Plan
```json
{
  "steps": [
    { "stepId": "s1", "type": "ExecuteSql", "expectedOutput": "table", "status": "pending" },
    { "stepId": "s2", "type": "Summarize", "expectedOutput": "text", "status": "pending" }
  ]
}
```

### StepResult v2 (weak signal)
```json
{ "rowCount": 3, "schema": [], "qualityFlags": ["weakSignal"], "dataVolume": "small" }
```

### ControllerDecision
```json
{ "decision": "REPLAN", "reason": "weakSignal", "triggerStepId": "s1" }
```

### PlanHistory Ops
```json
[
  {
    "opId": "uuid",
    "type": "addStep",
    "triggerStepId": "s1",
    "reason": "weakSignal",
    "payload": {
      "afterStepId": "s1",
      "step": {
        "stepId": "drill1",
        "type": "ExecuteSql",
        "title": "Drill-down by dimension",
        "intent": "Fetch more detailed data",
        "expectedOutput": "table",
        "status": "pending"
      }
    },
    "timestampUtc": "2024-06-01T10:00:00Z"
  }
]
```

### Updated Plan
```json
{
  "steps": [
    { "stepId": "s1", "type": "ExecuteSql", "expectedOutput": "table", "status": "pending" },
    { "stepId": "drill1", "type": "ExecuteSql", "expectedOutput": "table", "status": "pending" },
    { "stepId": "s2", "type": "Summarize", "expectedOutput": "text", "status": "pending" }
  ]
}
```

## Versioning & Compatibility
- **v1:** intent + plan contracts.
- **v2:** StepResult v2 (LLM-safe + large-data policy).
- **v3:** Controller decision layer.
- **v4:** REPLAN mechanics (diff-based plan mutation).

**Status:** v4 is **current**. v1–v3 remain valid but incomplete in isolation.
