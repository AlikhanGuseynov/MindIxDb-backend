# Agent Contracts v5 (ASK_USER flow)

## What v5 Adds (vs v4)
- Interactive **ASK_USER** lifecycle with explicit AgentState.
- AskUserQuestion contract and deterministic answer resolution (no LLM).
- Plan updates via PlanHistory diff-ops and resumption of execution.

## ASK_USER Lifecycle
**RUNNING → WAITING_FOR_USER → RESUMED → COMPLETED**

1. Controller returns **ASK_USER**.
2. Agent emits a single Text MessagePart with the question.
3. AgentState becomes `WAITING_FOR_USER`.
4. User replies in the same chat; the reply is treated as an answer to the active question.
5. Plan is updated via diff ops and execution resumes.

## AskUserQuestion Contract
```json
{
  "questionId": "uuid",
  "text": "string",
  "reason": "ambiguous | missing_data | clarification",
  "relatedStepId": "s2",
  "options": ["optional"],
  "createdAtUtc": "2024-06-01T10:00:00Z"
}
```

## AskUserAnswer → PlanOp Mapping (heuristics)
- **dimension/filter** → `addStep` with ExecuteSql placeholder and clarified intent.
- **format** → `updateExpectedOutput`.
- **"не важно" / skip** → `skipStep`.
- **unclear answer** → repeat ASK_USER (max 2 cycles).

All changes are appended to PlanHistory as diff ops and applied via PlanMutator.

## Safety Guards
- Max ASK_USER cycles per message = **2**.
- Exceeding the limit results in STOP with reason `ask_user_limit`.
- UI/SignalR payloads are unchanged.
- No LLM and no SQL generation during ASK_USER.

## Example Scenario
### StepResult v2 (ambiguous)
```json
{ "rowCount": 0, "schema": [], "qualityFlags": ["ambiguous"], "dataVolume": "small" }
```

### ControllerDecision = ASK_USER
```json
{ "decision": "ASK_USER", "reason": "ambiguous", "triggerStepId": "s1" }
```

### AskUserQuestion
```json
{
  "questionId": "q1",
  "text": "Уточните параметр для шага s1 (одно значение).",
  "reason": "ambiguous",
  "relatedStepId": "s1",
  "createdAtUtc": "2024-06-01T10:00:00Z"
}
```

### User Answer
```
"region = EMEA"
```

### PlanHistory Ops
```json
[
  {
    "opId": "uuid",
    "type": "addStep",
    "triggerStepId": "s1",
    "reason": "ask_user_clarification",
    "payload": {
      "afterStepId": "s1",
      "step": {
        "stepId": "ask1",
        "type": "ExecuteSql",
        "title": "Clarify with filter/dimension",
        "intent": "Apply clarification: region = EMEA",
        "expectedOutput": "table",
        "status": "pending"
      }
    },
    "timestampUtc": "2024-06-01T10:01:00Z"
  }
]
```

### Updated Plan + Continued Execution
Execution resumes from `relatedStepId` or the next valid step using the updated plan.

## Versioning & Compatibility
- **v1:** intent + plan contracts.
- **v2:** StepResult v2 (LLM-safe + large-data policy).
- **v3:** Controller decision layer.
- **v4:** REPLAN mechanics (diff-based plan mutation).
- **v5:** ASK_USER interactive clarification.

**Status:** v5 is **current**. v1–v4 remain valid but incomplete in isolation.
