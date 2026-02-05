# Agent Contracts v7 (LLM-based Controller v2)

## Overview
Version v7 adds an LLM-driven **Controller v2** that makes higher-quality decisions (CONTINUE / REPLAN / ASK_USER / STOP) while preserving the deterministic v1–v6 pipeline. The LLM is used **only** for decision-making and is guarded by strict validation and a fallback to Controller v1.

**What stays the same:**
- UI and SignalR payloads are unchanged.
- Step execution, REPLAN mechanics, ASK_USER lifecycle, and FinalCheck remain deterministic and non-LLM.

## Controller v2 role
Controller v2 receives a compact context and returns a strictly validated JSON decision. If the response is invalid or the LLM fails/times out, the system falls back to Controller v1.

### Flow
```
ControllerInput
  → ControllerPromptBuilderV2
  → LLM (AiProvider)
  → ControllerResponseValidator
  → ControllerDecision
  → (fallback to ControllerV1 if any error)
```

## Controller v1 vs v2
| Aspect | Controller v1 | Controller v2 |
|---|---|---|
| Decision logic | Rule-based heuristics | LLM-based reasoning with guardrails |
| Determinism | Fully deterministic | Deterministic fallback on failure |
| REPLAN ops | Heuristic generation | LLM-provided ops (strictly validated) |
| ASK_USER | Generic clarification | More targeted question (validated) |

## LLM prompt constraints
ControllerPromptBuilderV2 builds a short prompt that:
- Defines the role as **decision engine**.
- Forbids SQL, reasoning, or any text outside a single JSON object.
- Includes only: Goal, DoneCriteria, current Plan, last 3 PlanHistory ops, and last StepResult v2.

## LLM response contract (strict)
The LLM must return **exactly one JSON object**:
```json
{
  "decision": "CONTINUE | REPLAN | ASK_USER | STOP",
  "reason": "short explanation",
  "replanOps": [
    {
      "type": "addStep | replaceStep | skipStep | updateExpectedOutput",
      "triggerStepId": "s2",
      "reason": "why",
      "payload": {}
    }
  ],
  "askUser": {
    "text": "one concrete question",
    "reason": "ambiguous | missing_data | clarification",
    "relatedStepId": "s2",
    "options": ["optional"]
  },
  "stop": {
    "status": "COMPLETE | PARTIAL | BLOCKED",
    "why": "short reason"
  }
}
```

**Rules:**
- `replanOps` only when decision = `REPLAN`.
- `askUser` only when decision = `ASK_USER`.
- `stop` only when decision = `STOP`.
- No additional fields.

## Safety & fallback guarantees
ControllerResponseValidator enforces:
- JSON validity + strict schema matching
- Enum correctness
- Max 3 replan ops
- No forbidden tokens (SELECT, SQL, JOIN, etc.) in any string field

On any failure (timeout, exception, invalid response), the system **falls back to Controller v1**.

## Example
### ControllerInput (excerpt)
```json
{
  "goal": "Explain the revenue drop",
  "doneCriteria": ["Answer the question", "Mention key metrics"],
  "plan": [{"stepId":"s1","type":"ExecuteSql","intent":"Fetch","expectedOutput":"table"}],
  "planHistory": [],
  "lastStepResult": {
    "stepId": "s1",
    "rowCount": 120,
    "schema": [{"name":"region","type":"text"},{"name":"revenue","type":"numeric"}],
    "qualityFlags": ["ambiguous"],
    "dataVolume": "small"
  }
}
```

### LLM response
```json
{
  "decision": "ASK_USER",
  "reason": "Need clarification on which region to focus",
  "askUser": {
    "text": "Which region should I focus on for the revenue drop?",
    "reason": "clarification",
    "relatedStepId": "s1",
    "options": ["EMEA", "APAC", "NA"]
  }
}
```

### Validated ControllerDecision (stored)
```json
{
  "decision": "AskUser",
  "reason": "Need clarification on which region to focus",
  "askUser": {
    "questionId": "...",
    "text": "Which region should I focus on for the revenue drop?",
    "reason": "clarification",
    "relatedStepId": "s1",
    "options": ["EMEA", "APAC", "NA"],
    "createdAtUtc": "2025-01-01T12:00:00Z"
  }
}
```

## Versioning & compatibility
- **v7 is the current version** (adds LLM-based decision layer with strict validation and fallback).
- v1–v6 remain valid but do not include LLM-driven decision-making.

